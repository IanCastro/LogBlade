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

    internal bool IsChild { get; }
    internal Task Ready { get; }

    private DocumentSessionStartup(DocumentSessionStore store, string batchId, bool child,
        IEnumerable<DocumentSessionEntry> entries, Func<string, bool> canRestore)
    {
        Store = store;
        _batchId = batchId;
        IsChild = child;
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

        if (store.Read() is not { Entries.Count: > 0 } batch)
        {
            return null;
        }

        var entries = batch.Entries.Where(entry =>
            (!child || Argument(batch.Id, entry) == args[0]) && !entry.IsClaimed).ToArray();
        return entries.Length == 0 ? null :
            new DocumentSessionStartup(store, batch.Id, child, entries, canRestore ?? CanRestore);
    }

    private static string Argument(string batchId, DocumentSessionEntry entry) =>
        $"{ArgumentPrefix}{batchId}:{entry.Id}:{entry.File.SessionId}";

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

        foreach (var entry in siblings)
        {
            string argument = Argument(_batchId, entry);
            FileWindowLaunchResult result = launch is null
                ? FileWindowLauncher.Launch(Environment.ProcessPath ?? string.Empty, argument)
                : launch(argument);
            if (!result.Success)
            {
                warn($"Could not open {entry.File.FilePath}: {result.ErrorMessage}");
            }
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
