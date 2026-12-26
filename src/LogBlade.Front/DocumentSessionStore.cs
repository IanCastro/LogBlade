using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

internal sealed class DocumentSessionBatch
{
    public required string Id { get; init; }
    public required List<DocumentSessionEntry> Entries { get; init; }

    // Identifies the Close All operation that saved the entries. Null after a single close.
    public string? Group { get; set; }

    // Preserve metadata written by the batch producer, including its per-session decisions.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Metadata { get; set; }
}

internal sealed record DocumentSessionEntry(
    string Id, LastOpenedFileState File, int ClaimProcessId = 0, long ClaimProcessStart = 0)
{
    internal bool Matches(DocumentSessionEntry expected) =>
        Id == expected.Id && File.FilePath == expected.File.FilePath && File.SessionId == expected.File.SessionId &&
        ClaimProcessId == expected.ClaimProcessId && ClaimProcessStart == expected.ClaimProcessStart;

    internal bool IsClaimed => ClaimProcessId > 0 && ClaimProcessStart > 0 &&
        ProcessStart(ClaimProcessId) == ClaimProcessStart;

    internal DocumentSessionEntry Claim()
    {
        int pid = Environment.ProcessId;
        long start = ProcessStart(pid);
        if (start <= 0)
        {
            throw new IOException("Cannot identify this LogBlade process.");
        }

        return this with { ClaimProcessId = pid, ClaimProcessStart = start };
    }

    private static long ProcessStart(int pid)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return 0;
        }
    }
}

internal sealed class DocumentSessionStore(string path)
{
    internal static string InstallationId => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant())));

    internal static string StorePath => Path.Combine(Path.GetDirectoryName(WindowStateStore.StorePath)!,
        "document-session-" + InstallationId + ".json");

    internal DocumentSessionBatch? Read()
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var batch = JsonSerializer.Deserialize(stream, LogBladeJsonSerializerContext.Default.DocumentSessionBatch);
            var ids = new HashSet<Guid>();
            if (batch is null || !Guid.TryParseExact(batch.Id, "N", out _) || batch.Entries is null ||
                batch.Entries.Any(entry => entry is null || !Guid.TryParseExact(entry.Id, "N", out Guid id) ||
                    !ids.Add(id) || string.IsNullOrWhiteSpace(entry.File.FilePath)))
            {
                throw new JsonException("Invalid LogBlade document session.");
            }

            return batch;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private string RestoringName => WindowStateStore.KernelObjectName("Global\\LogBlade.Restoring.", path);

    // Tells other processes that this one is restoring entries that it may not have claimed.
    // Only the existence of the mutex matters: nobody waits for it. It does not depend on
    // the file, and Windows removes it if this process ends.
    internal IDisposable? SignalRestoring()
    {
        try
        {
            return new Mutex(initiallyOwned: false, RestoringName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The claims still protect the entries.
            AppLog.Instance.Error("document_session.signal", "failed", new LogField("reason", ex.Message));
            return null;
        }
    }

    private bool IsRestoring()
    {
        try
        {
            bool exists = Mutex.TryOpenExisting(RestoringName, out Mutex? signal);
            signal?.Dispose();
            return exists;
        }
        catch (UnauthorizedAccessException)
        {
            // It exists, but belongs to a process with other permissions.
            return true;
        }
    }

    internal DocumentSessionEntry? TryClaim(string batchId, DocumentSessionEntry expected) =>
        TryClaim(batchId, [expected]).SingleOrDefault();

    // Claims only entries that did not change since they were read, including their claim.
    // A child uses this to take over the entry that its parent holds.
    internal List<DocumentSessionEntry> TryClaim(string batchId, IReadOnlyCollection<DocumentSessionEntry> expected)
    {
        var claimed = new List<DocumentSessionEntry>();
        Update(batch =>
        {
            bool changed = false;
            for (int i = 0; batch.Id == batchId && i < batch.Entries.Count; i++)
            {
                DocumentSessionEntry entry = batch.Entries[i];
                if (expected.Any(entry.Matches))
                {
                    DocumentSessionEntry claim = entry.Claim();
                    changed |= !entry.Matches(claim);
                    batch.Entries[i] = claim;
                    claimed.Add(claim);
                }
            }

            return changed;
        });
        return claimed;
    }

    internal void Release(IReadOnlyCollection<DocumentSessionEntry> claims) => Update(batch => Release(batch, claims));

    private static bool Release(DocumentSessionBatch batch, IReadOnlyCollection<DocumentSessionEntry> claims)
    {
        bool changed = false;
        for (int i = 0; i < batch.Entries.Count; i++)
        {
            DocumentSessionEntry entry = batch.Entries[i];
            if (claims.Any(claim => Owns(entry, claim)))
            {
                batch.Entries[i] = entry with { ClaimProcessId = 0, ClaimProcessStart = 0 };
                changed = true;
            }
        }

        return changed;
    }

    internal void DiscardMissing(string batchId, IReadOnlyCollection<DocumentSessionEntry> missing) =>
        Update(batch => batch.Id == batchId && batch.Entries.RemoveAll(entry => missing.Any(entry.Matches)) > 0);

    internal bool Consume(DocumentSessionEntry claim) =>
        Update(batch => batch.Entries.RemoveAll(entry => Owns(entry, claim)) > 0);

    // Each close replaces what the next start restores. Windows closed by the same
    // Close All operation share a group: the first one replaces and the others join it.
    // Claimed entries belong to windows that are still opening, so they always stay. So do
    // all entries while a window that could not claim its own is still restoring them.
    private bool ReplacePending(DocumentSessionBatch batch, string? group, string? keepId = null)
    {
        if (group is not null && batch.Group == group)
        {
            return false;
        }

        bool changed = batch.Group != group;
        batch.Group = group;
        return !IsRestoring() && batch.Entries.RemoveAll(entry => entry.Id != keepId && !entry.IsClaimed) > 0 || changed;
    }

    internal bool DiscardPending() => Update(batch => ReplacePending(batch, group: null));

    // A window closed before choosing its entry adds everything it holds to the group.
    internal bool KeepPending(IReadOnlyCollection<DocumentSessionEntry> claims, string group) =>
        Update(batch =>
        {
            if (!batch.Entries.Any(entry => claims.Any(claim => Owns(entry, claim))))
            {
                return false;
            }

            ReplacePending(batch, group);
            return Release(batch, claims);
        });

    internal bool SaveWindow(DocumentSessionEntry? claim, LastOpenedFileState snapshot, string? group = null) =>
        Update(batch =>
        {
            string id = claim?.Id ?? Guid.NewGuid().ToString("N");
            int index = batch.Entries.FindIndex(entry => entry.Id == id);
            if (index >= 0 && (claim is null || !Owns(batch.Entries[index], claim)))
            {
                return false;
            }

            ReplacePending(batch, group, id);
            index = batch.Entries.FindIndex(entry => entry.Id == id);
            // Even an unchanged snapshot returned while opening is a new generation.
            var returned = new DocumentSessionEntry(id, snapshot with { SessionId = Guid.NewGuid().ToString("N") });
            if (index >= 0)
            {
                batch.Entries[index] = returned;
            }
            else
            {
                batch.Entries.Add(returned);
            }

            return true;
        });

    private static bool Owns(DocumentSessionEntry entry, DocumentSessionEntry claim) =>
        entry.Matches(claim) && entry.ClaimProcessId == Environment.ProcessId;

    private bool Update(Func<DocumentSessionBatch, bool> change) =>
        WindowStateStore.WithWriteLock(path, () =>
        {
            var batch = Read() ?? new DocumentSessionBatch { Id = Guid.NewGuid().ToString("N"), Entries = [] };
            if (!change(batch))
            {
                return false;
            }

            WindowStateStore.WriteJson(path, JsonSerializer.Serialize(batch, LogBladeJsonSerializerContext.Default.DocumentSessionBatch));
            return true;
        }, "Global\\LogBlade.Configuration.");
}
