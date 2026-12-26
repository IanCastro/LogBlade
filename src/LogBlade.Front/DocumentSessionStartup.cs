using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

internal sealed class DocumentSessionStartup
{
    internal const string SessionArgument = "--session";
    private const string ArgumentPrefix = "--restore-document=";
    internal DocumentSessionStore Store { get; }
    private readonly string _batchId;
    private readonly (DocumentSessionEntry Entry, Task<bool> Available)[] _checks;
    private bool _held;

    // Protects the entries while they are not held.
    private readonly IDisposable? _restoring;

    internal bool IsChild { get; }
    internal Task Ready { get; }

    private DocumentSessionStartup(DocumentSessionStore store, string batchId, bool child, bool held,
        IDisposable? restoring, IEnumerable<DocumentSessionEntry> entries, Func<string, bool> canRestore)
    {
        Store = store;
        _batchId = batchId;
        IsChild = child;
        _held = held;
        _restoring = restoring;
        _checks = entries.Select(entry => (entry, Task.Run(() => canRestore(entry.File.FilePath)))).ToArray();
        Ready = WaitForFirstFile();
    }

    internal static bool IsChildRequest(string[] args) =>
        args.Length == 1 && args[0].StartsWith(ArgumentPrefix, StringComparison.Ordinal) &&
        args[0][ArgumentPrefix.Length..].Split(':', 3) is [var batchId, var entryId, _] &&
        Guid.TryParseExact(batchId, "N", out _) && Guid.TryParseExact(entryId, "N", out _);

    internal static LogContentSource OpenFiles(string[] args, Action<string> warn,
        Func<string, string[], FileWindowLaunchResult>? launch = null)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate LogBlade.");
        launch ??= FileWindowLauncher.Launch;
        for (int i = 2; i < args.Length; i++)
        {
            FileWindowLaunchResult result = launch(executable, [SessionArgument, args[i]]);
            if (!result.Success)
            {
                warn($"Could not open {args[i]}: {result.ErrorMessage}");
            }
        }

        return LogContentSource.FromFile(args[1]);
    }

    internal static DocumentSessionStartup? Begin(string[] args, DocumentSessionStore store,
        Func<string, bool>? canRestore = null)
    {
        bool child = IsChildRequest(args);
        if (args.Length != 0 && !child)
        {
            return null;
        }

        DocumentSessionStartup? startup = null;
        IDisposable? restoring = store.SignalRestoring();
        try
        {
            startup = Begin(child ? args[0] : null, store, restoring, canRestore ?? CanRestore);
            return startup;
        }
        finally
        {
            if (startup is not { _held: false })
            {
                restoring?.Dispose();
            }
        }
    }

    private static DocumentSessionStartup? Begin(string? childArgument, DocumentSessionStore store,
        IDisposable? restoring, Func<string, bool> canRestore)
    {
        if (store.Read() is not { Entries.Count: > 0 } batch)
        {
            return null;
        }

        IReadOnlyCollection<DocumentSessionEntry> entries = batch.Entries.Where(entry =>
            childArgument is not null ? Argument(batch.Id, entry) == childArgument : !entry.IsClaimed).ToArray();
        bool held = false;
        if (entries.Count != 0)
        {
            try
            {
                // Hold the entries, so that another window closing meanwhile does not replace them.
                entries = store.TryClaim(batch.Id, entries);
                held = true;
            }
            catch (Exception ex) when (IsSessionError(ex))
            {
                // Complete claims again before using an entry, and TryHold before closing all.
                // Until then, the signal keeps other windows from replacing them.
                AppLog.Instance.Error("document_session.hold", "failed", new LogField("reason", ex.Message));
            }
        }

        return entries.Count == 0 ? null :
            new DocumentSessionStartup(store, batch.Id, childArgument is not null, held, restoring, entries, canRestore);
    }

    // Repeats a claim that failed at startup. Use it only before Complete, which passes
    // entries on to other windows.
    internal bool TryHold()
    {
        try
        {
            Hold();
        }
        catch (Exception ex) when (IsSessionError(ex))
        {
            AppLog.Instance.Error("document_session.hold", "failed", new LogField("reason", ex.Message));
        }

        return _held;
    }

    private void Hold()
    {
        if (_held)
        {
            return;
        }

        // An entry that is not returned has already changed and belongs to another window.
        foreach (DocumentSessionEntry claim in Store.TryClaim(_batchId, Entries))
        {
            _checks[Array.FindIndex(_checks, check => check.Entry.Id == claim.Id)].Entry = claim;
        }

        _held = true;
        _restoring?.Dispose();
    }

    // The process holding the entry is part of the request, so only its child can take it over.
    private static string Argument(string batchId, DocumentSessionEntry entry) =>
        $"{ArgumentPrefix}{batchId}:{entry.Id}:{entry.File.SessionId}:{entry.ClaimProcessId}";

    private DocumentSessionEntry[] Entries => _checks.Select(item => item.Entry).ToArray();

    internal bool KeepPending(string group) => Store.KeepPending(Entries, group);

    // Entries that this process did not restore become available to the next start.
    internal void Release()
    {
        Release(Entries);
        _restoring?.Dispose();
    }

    private void Release(IReadOnlyCollection<DocumentSessionEntry> entries)
    {
        try
        {
            Store.Release(entries);
        }
        catch (Exception ex) when (IsSessionError(ex))
        {
            // The entries become available when this process ends.
            AppLog.Instance.Error("document_session.release", "failed", new LogField("reason", ex.Message));
        }
    }

    private async Task WaitForFirstFile()
    {
        var pending = _checks.Select(item => item.Available).ToList();
        while (pending.Count > 0)
        {
            Task<bool> completed = await Task.WhenAny(pending).ConfigureAwait(false);
            if (await completed.ConfigureAwait(false))
            {
                break;
            }

            pending.Remove(completed);
        }
    }

    // Run only after the host has been shown and is still waiting for this startup.
    // An abandoned probe must not change the batch or launch any other windows.
    internal DocumentSessionEntry? Complete(Action<string> warn, Func<string, FileWindowLaunchResult>? launch = null)
    {
        if (!Ready.IsCompletedSuccessfully)
        {
            throw new InvalidOperationException("Document discovery did not complete.");
        }

        // A launched window takes over its entry later, so this process must hold it until then.
        Hold();

        var missing = new List<DocumentSessionEntry>();
        var siblings = new List<DocumentSessionEntry>();
        DocumentSessionEntry? claim = null;
        foreach (var (entry, available) in _checks)
        {
            if (!available.IsCompletedSuccessfully)
            {
                // A slow path can finish independently in its own process.
                siblings.Add(entry);
            }
            else if (!available.Result)
            {
                missing.Add(entry);
            }
            else if (claim is null)
            {
                claim = Store.TryClaim(_batchId, entry);
            }
            else
            {
                siblings.Add(entry);
            }
        }

        if (missing.Count != 0)
        {
            try
            {
                Store.DiscardMissing(_batchId, missing);
            }
            catch (Exception ex) when (IsSessionError(ex))
            {
                warn("Could not remove missing files from the session: " + ex.Message);
            }
        }

        if (claim is null)
        {
            return null;
        }

        var failed = new List<DocumentSessionEntry>();
        foreach (var entry in siblings)
        {
            string argument = Argument(_batchId, entry);
            FileWindowLaunchResult result = launch is null
                ? FileWindowLauncher.Launch(Environment.ProcessPath ?? string.Empty, argument)
                : launch(argument);
            if (!result.Success)
            {
                warn($"Could not open {entry.File.FilePath}: {result.ErrorMessage}");
                failed.Add(entry);
            }
        }

        if (failed.Count != 0)
        {
            Release(failed);
        }

        return claim;
    }

    internal static bool IsSessionError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or NotSupportedException;

    internal static bool CanRestore(string path) => CanRestore(path, File.GetAttributes);

    internal static bool CanRestore(string path, Func<string, FileAttributes> attributes)
    {
        // Only an accessible ancestor distinguishes a deleted path from a disconnected drive.
        try
        {
            string? candidate = Path.GetFullPath(path);
            bool missing = false;
            while (candidate is not null)
            {
                try
                {
                    FileAttributes found = attributes(candidate);
                    return !missing && (found & FileAttributes.Directory) == 0;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    missing = true;
                    candidate = Path.GetDirectoryName(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Let the reader report access errors without losing the saved session.
        }

        return true;
    }
}
