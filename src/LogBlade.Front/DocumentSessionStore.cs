using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class DocumentSessionBatch
{
    public required string Id { get; init; }
    public required List<DocumentSessionEntry> Entries { get; init; }

    // Preserve metadata written by the batch producer, including its per-session decisions.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Metadata { get; set; }
}

internal sealed record DocumentSessionEntry(
    string Id, LastOpenedFileState File, int ClaimProcessId = 0, long ClaimProcessStart = 0)
{
    internal bool Matches(DocumentSessionEntry expected) =>
        Id == expected.Id && File.FilePath == expected.File.FilePath && File.SessionId == expected.File.SessionId;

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

    internal DocumentSessionEntry? TryClaim(string batchId, DocumentSessionEntry expected)
    {
        DocumentSessionEntry? claimed = null;
        Update(batch =>
        {
            int index = batch.Entries.FindIndex(entry => entry.Matches(expected));
            if (batch.Id != batchId || index < 0 || batch.Entries[index].IsClaimed)
            {
                return false;
            }

            claimed = batch.Entries[index].Claim();
            batch.Entries[index] = claimed;
            return true;
        });
        return claimed;
    }

    internal void DiscardMissing(string batchId, IReadOnlyCollection<DocumentSessionEntry> missing) =>
        Update(batch => batch.Id == batchId &&
            batch.Entries.RemoveAll(entry => missing.Any(entry.Matches) && !entry.IsClaimed) > 0);

    internal bool Consume(DocumentSessionEntry claim) =>
        Update(batch => batch.Entries.RemoveAll(entry => Owns(entry, claim)) > 0);

    internal bool SaveWindow(DocumentSessionEntry? claim, LastOpenedFileState snapshot) =>
        Update(batch =>
        {
            string id = claim?.Id ?? Guid.NewGuid().ToString("N");
            int index = batch.Entries.FindIndex(entry => entry.Id == id);
            if (index >= 0 && (claim is null || !Owns(batch.Entries[index], claim)))
            {
                return false;
            }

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
        entry.Matches(claim) && entry.ClaimProcessId == Environment.ProcessId &&
        entry.ClaimProcessId == claim.ClaimProcessId && entry.ClaimProcessStart == claim.ClaimProcessStart;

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
