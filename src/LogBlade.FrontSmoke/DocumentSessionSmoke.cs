using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private static void RunDocumentSessionTests(string tempRoot)
    {
        Run("document session store", () => RunDocumentSessionStore(tempRoot));
        Run("document session save dialog", () => Task.Factory.StartNew(
            () => RunChangesDialogTests(tempRoot), TaskCreationOptions.LongRunning).GetAwaiter().GetResult());
        Run("document session discovery", () => RunDocumentSessionDiscovery(tempRoot));
        Run("document session failed hold", () => RunDocumentSessionFailedHold(tempRoot));
        // Keep the minimize/restore activation messages out of the next viewer's input queue.
        Run("document session viewer", () => Task.Factory.StartNew(
            () => RunDocumentSessionViewer(tempRoot), TaskCreationOptions.LongRunning).GetAwaiter().GetResult());
    }

    private static DocumentSessionEntry SessionEntry(string file, string query, long offset, SavedFilterLevel? empty = null)
    {
        var session = new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            MainWindow = new SavedWindowPlacement { Left = -10000, Top = -10000, Width = 800, Height = 600 },
            MainView = new SavedViewportState { SourceOffset = offset },
            ManualFilters = [new SavedFilterLevel { Query = query }],
            EmptyFilter = empty,
            DetachedBranches = [new SavedDetachedBranch
            {
                Number = 1, ParentNumber = 0, ParentManualPrefixCount = 1,
                Filters = [new SavedFilterLevel { Query = "branch-" + query }]
            }.ToJson()]
        };
        var state = new LastOpenedFileState(file, "Parser", Guid.NewGuid().ToString("N"), session.ToJson(), Guid.NewGuid());
        return new DocumentSessionEntry(Guid.NewGuid().ToString("N"), state);
    }

    private static string WriteDocumentBatch(string path, params DocumentSessionEntry[] entries)
    {
        string id = Guid.NewGuid().ToString("N");
        // Exercise the previous producer's JSON layout, not a second round-trip through the store.
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            Id = id,
            Entries = entries.Select(entry => new
            {
                entry.Id, entry.File, entry.ClaimProcessId, entry.ClaimProcessStart
            }),
            CommittedOperations = new { Desktop = "old-decision" }
        }));
        return id;
    }

    private const string SharedClose = "shared-close";

    private static void RunDocumentSessionStore(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "document-batch.json");
        var store = new DocumentSessionStore(path);
        string file = WriteLog(tempRoot, "sessions.log", "first\r\nsecond");
        var a = SessionEntry(file, "first", 0);
        var b = SessionEntry(file, "second", 7);
        AssertEqual("no session file is normal", store.Read(), null);
        string batchId = WriteDocumentBatch(path, a, b);
        byte[] original = File.ReadAllBytes(path);
        AssertEqual("read both windows", store.Read()!.Entries.Count, 2);
        AssertEqual("read does not rewrite the batch", File.ReadAllBytes(path).SequenceEqual(original), true);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? error = null;
            try { store.TryClaim(batchId, a); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = ex; }
            AssertEqual("the blocked reservation reports a write error", error is not null, true);
            AssertEqual("a blocked write preserves the original bytes", File.ReadAllBytes(path).SequenceEqual(original), true);
        }

        var first = store.TryClaim(batchId, a)!;
        AssertEqual("a live claim cannot be duplicated", store.TryClaim(batchId, a), null);
        AssertEqual("a different process cannot acknowledge the claim",
            store.Consume(first with { ClaimProcessId = 0 }), false);
        AssertEqual("window consumes only its own entry", store.Consume(first), true);
        AssertEqual("second window still pending", store.Read()!.Entries.Single().Id, b.Id);
        AssertEqual("return captured session", store.SaveWindow(first, first.File), true);
        AssertEqual("closing one window replaces the pending ones", store.Read()!.Entries.Single().Id, a.Id);
        AssertEqual("a delayed child cannot claim a newer snapshot", store.TryClaim(batchId, a), null);
        AssertEqual("a stale window cannot overwrite the newer snapshot", store.SaveWindow(first, b.File), false);
        store.DiscardMissing(batchId, [a]);
        AssertEqual("a delayed missing-file check cannot remove a newer snapshot", store.Read()!.Entries.Count, 1);

        store.SaveWindow(null, a.File, "earlier");
        store.SaveWindow(b, b.File, SharedClose);
        AssertEqual("closing all replaces an earlier close", store.Read()!.Entries.Single().Id, b.Id);
        store.SaveWindow(a, a.File, SharedClose);
        DocumentSessionBatch current = store.Read()!;
        AssertEqual("windows closed together are saved together", current.Entries.Count, 2);
        AssertEqual("preserve batch identity", current.Id, batchId);
        AssertEqual("preserve producer metadata", current.Metadata!["CommittedOperations"].GetProperty("Desktop").GetString(), "old-decision");

        // The first process holds every entry until each child takes over its own.
        AssertEqual("hold both entries", store.TryClaim(batchId, current.Entries).Count, 2);
        Race(a.Id, a.Id, 1);
        Race(a.Id, b.Id, 2);
        var restored = store.Read()!.Entries.ToDictionary(entry => entry.Id);
        AssertEqual("both processes returned their own window", restored.Count, 2);
        foreach (DocumentSessionEntry expected in new[] { a, b })
        {
            var actual = restored[expected.Id];
            AssertEqual("return clears reservation", actual.ClaimProcessId, 0);
            AssertEqual("parser identity survives", actual.File.ParserRuleId, expected.File.ParserRuleId);
            AssertEqual("Filters, Detached and layout survive", actual.File.Session!.Value.GetRawText(),
                current.Entries.Single(entry => entry.Id == expected.Id).File.Session!.Value.GetRawText());
        }

        // Entries of windows that are still opening survive every kind of close.
        batchId = WriteDocumentBatch(path, a, b);
        var opening = store.TryClaim(batchId, b)!;
        store.SaveWindow(null, a.File);
        AssertEqual("a single close keeps the opening window",
            store.Read()!.Entries.Count == 2 && store.Read()!.Entries.Any(opening.Matches), true);
        store.DiscardPending();
        AssertEqual("only the opening window remains", store.Read()!.Entries.Single().Matches(opening), true);
        store.SaveWindow(null, a.File, SharedClose);
        AssertEqual("the opening window joins the group", store.KeepPending([opening], SharedClose), true);
        AssertEqual("both are available to the next start", store.Read()!.Entries.Count(entry => !entry.IsClaimed), 2);
        AssertEqual("a released entry cannot be kept again", store.KeepPending([opening], "later"), false);
        store.DiscardPending();
        AssertEqual("nothing is left to restore", store.Read()!.Entries.Count, 0);

        WriteDocumentBatch(path, a, a);
        AssertThrows<JsonException>("duplicate window IDs are rejected", () => store.Read());
        File.WriteAllText(path, "{");
        AssertThrows<JsonException>("a malformed batch is not overwritten", () => store.SaveWindow(first, b.File));
        AssertEqual("malformed batch is preserved", File.ReadAllText(path), "{");

        void Race(string left, string right, int expectedWinners)
        {
            using var peer1 = StartSessionPeer(path, left);
            using var peer2 = StartSessionPeer(path, right);
            peer1.StandardInput.WriteLine("restore");
            peer2.StandardInput.WriteLine("restore");
            int winners = 0;
            foreach (Process peer in new[] { peer1, peer2 })
            {
                AssertEqual("session peer finished", peer.WaitForExit(12000), true);
                AssertEqual("session peer succeeded", peer.ExitCode, 0);
                if (peer.StandardOutput.ReadToEnd().Trim() == "restored")
                {
                    winners++;
                }
            }

            AssertEqual("exactly one process restores each window", winners, expectedWinners);
        }
    }

    private static Process StartSessionPeer(string path, string id)
    {
        var info = new ProcessStartInfo(Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true,
            ArgumentList = { "--document-session-peer", path, id }
        };
        Process peer = Process.Start(info)!;
        AssertEqual("session peer loaded the original snapshot",
            peer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).Result, "ready");
        return peer;
    }

    // A window that could not claim its entries at startup still protects them while it restores.
    private static void RunDocumentSessionFailedHold(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "session-failed-hold.json");
        var store = new DocumentSessionStore(path);
        string file = WriteLog(tempRoot, "failed-hold.log", "ready");
        var first = SessionEntry(file, "A", 0);
        var second = SessionEntry(file, "B", 0);

        WriteDocumentBatch(path, first, second);
        DocumentSessionStartup startup = BeginBlocked();
        CloseElsewhere("discard");
        AssertEqual("another process closing keeps both entries", Restoring(), 2);
        CloseElsewhere("save");
        AssertEqual("a close that saves its own window keeps both entries", Restoring(), 2);
        AssertEqual("the window that closed is saved too", store.Read()!.Entries.Count, 3);

        AssertEqual("discovery after a failed hold", startup.Ready.Wait(5000), true);
        int launched = 0;
        var restored = startup.Complete(warning => throw new InvalidOperationException(warning), _ =>
        {
            launched++;
            return new FileWindowLaunchResult(true, 1, null, null);
        });
        AssertEqual("one window is restored here", restored is not null, true);
        AssertEqual("the other window is launched", launched, 1);
        CloseElsewhere("discard");
        AssertEqual("the launched window is protected until it takes over its entry", Restoring(), 2);
        AssertEqual("closing replaces the other entries again", store.Read()!.Entries.Count, 2);

        WriteDocumentBatch(path, first, second);
        startup = BeginBlocked();
        AssertEqual("discovery before a second failure", startup.Ready.Wait(5000), true);
        using (Block())
        {
            Exception? error = null;
            try { startup.Complete(_ => { }, _ => throw new InvalidOperationException("Unexpected child")); }
            catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex)) { error = ex; }
            AssertEqual("a second failure is reported", error is not null, true);
        }

        CloseElsewhere("discard");
        AssertEqual("a second failure keeps both entries", Restoring(), 2);
        startup.Release();
        CloseElsewhere("discard");
        AssertEqual("an abandoned restore no longer protects its entries", store.Read()!.Entries.Count, 0);

        int Restoring() => store.Read()!.Entries.Count(entry => entry.Id == first.Id || entry.Id == second.Id);

        // A reader that blocks replacing the file makes the claim fail.
        FileStream Block() => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);

        DocumentSessionStartup BeginBlocked()
        {
            using FileStream blocked = Block();
            DocumentSessionStartup started = DocumentSessionStartup.Begin([], store)!;
            AssertEqual("the claim failed", store.Read()!.Entries.Any(entry => entry.IsClaimed), false);
            return started;
        }

        void CloseElsewhere(string command)
        {
            using Process peer = StartSessionPeer(path, first.Id);
            peer.StandardInput.WriteLine(command);
            AssertEqual("closing peer finished", peer.WaitForExit(12000), true);
            AssertEqual("closing peer succeeded", peer.ExitCode, 0);
        }
    }

    private static void RunDocumentSessionDiscovery(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "session-discovery.json");
        var store = new DocumentSessionStore(path);
        string file = WriteLog(tempRoot, "available.log", "ready");
        var first = SessionEntry(file, "A", 0);
        var other = SessionEntry(file, "B", 0);
        var slow = SessionEntry(Path.Combine(tempRoot, "slow.log"), "slow", 0);
        var missing = SessionEntry(Path.Combine(tempRoot, "missing", "absent.log"), "gone", 0);
        WriteDocumentBatch(path, slow, first, other);
        AssertEqual("file argument bypasses batch", DocumentSessionStartup.Begin([file], store), null);
        AssertEqual("a file name sharing the launch prefix is still a regular file",
            DocumentSessionStartup.IsChildRequest(["--restore-document=example.log"]), false);
        AssertEqual("pasted text bypasses batch", DocumentSessionStartup.Begin(["--pasted-stdin"], store), null);
        using var release = new ManualResetEventSlim();
        using var finished = new ManualResetEventSlim();
        var siblings = new List<string>();
        try
        {
            var startup = DocumentSessionStartup.Begin([], store, candidate =>
            {
                if (candidate != slow.File.FilePath)
                {
                    return true;
                }

                release.Wait();
                finished.Set();
                return false;
            })!;
            AssertEqual("unrelated slow paths do not hold up a local window", startup.Ready.Wait(5000), true);
            var local = startup.Complete(UnexpectedWarning, CaptureLaunch)!;
            AssertEqual("a local entry is used for the first window", local.File.FilePath, file);
            AssertEqual("siblings have separate requests", siblings.Distinct().Count(), 2);
            AssertEqual("first window consumes its own entry", store.Consume(local), true);
            foreach (string argument in siblings)
            {
                AssertEqual("child argument does not expose a log path", argument.Contains(tempRoot), false);
                var child = DocumentSessionStartup.Begin([argument], store)!;
                var delayed = DocumentSessionStartup.Begin([argument], store)!;
                AssertEqual("child discovery finished", child.Ready.Wait(5000), true);
                if (child.Complete(UnexpectedWarning, UnexpectedLaunch) is { } sibling)
                {
                    AssertEqual("a sibling has a different identity", sibling.Id != local.Id, true);
                    AssertEqual("second window restores the same file", sibling.File.FilePath, file);
                    store.Consume(sibling);
                    store.SaveWindow(sibling, sibling.File);
                    AssertEqual("a delayed launch cannot reopen the returned entry", DocumentSessionStartup.Begin([argument], store), null);
                }

                AssertEqual("delayed discovery finished", delayed.Ready.Wait(5000), true);
                AssertEqual("an old request cannot claim a returned or removed session",
                    delayed.Complete(UnexpectedWarning, UnexpectedLaunch), null);
            }

            AssertEqual("deleted child is discarded and the other entry remains", store.Read()!.Entries.Count, 1);
        }
        finally
        {
            release.Set();
            AssertEqual("slow probe completed", finished.Wait(5000), true);
        }

        WriteDocumentBatch(path, missing);
        var empty = DocumentSessionStartup.Begin([], store)!;
        AssertEqual("missing file check completes", empty.Ready.Wait(5000), true);
        AssertEqual("nothing to open if every file is gone", empty.Complete(UnexpectedWarning, UnexpectedLaunch), null);
        AssertEqual("missing paths do not come back", store.Read()!.Entries.Count, 0);
        Directory.CreateDirectory(missing.File.FilePath);
        AssertEqual("a directory cannot replace a log", DocumentSessionStartup.CanRestore(missing.File.FilePath), false);
        AssertEqual("permission errors are not deletions",
            DocumentSessionStartup.CanRestore(file, _ => throw new UnauthorizedAccessException()), true);
        AssertEqual("disconnected drive is not a deletion",
            DocumentSessionStartup.CanRestore(file, _ => throw new DirectoryNotFoundException()), true);
        WriteDocumentBatch(path, first, other, SessionEntry(file, "C", 0));
        var partial = DocumentSessionStartup.Begin([], store)!;
        AssertEqual("discovery for partial launch", partial.Ready.Wait(5000), true);
        var warnings = new List<string>();
        int count = 0;
        string? failedId = null;
        // Files are checked in parallel, so the first child to launch is not always the same entry.
        var parent = partial.Complete(warnings.Add, argument =>
        {
            if (++count > 1)
            {
                return CaptureLaunch(argument);
            }

            failedId = argument.Split(':')[1];
            return new FileWindowLaunchResult(false, 0, "test", "launch failed");
        })!;
        AssertEqual("failed child reported once", warnings.Count, 1);
        AssertEqual("the remaining child is still launched", count, 2);
        store.Consume(parent);
        AssertEqual("only the failed child is available to another start",
            store.Read()!.Entries.Single(entry => !entry.IsClaimed).Id, failedId);

        FileWindowLaunchResult CaptureLaunch(string argument)
        {
            siblings.Add(argument);
            return new FileWindowLaunchResult(true, 1, null, null);
        }

        static FileWindowLaunchResult UnexpectedLaunch(string argument) => throw new InvalidOperationException("Unexpected child " + argument);
        static void UnexpectedWarning(string warning) => throw new InvalidOperationException(warning);
    }

    private enum SessionAction
    {
        Restore,
        CloseWhileLoading,
        CloseAllDuringDiscovery,
        CloseAllAfterFailedHold,
        ReplaceFile,
        OpenBeforeDiscovery,
        OpenWhileReading,
        OpenWhileChecking,
        ReplaceSameSize,
        RewriteSameSize,
        DeleteBeforeCheck,
        GrowDuringCheck,
        CancelPickerWhileReading,
        CancelCloseWhileReading,
        RetrySaveWhileReading,
        DiscardSaveWhileReading,
        ReplaceDeferredReader,
        CancelOpen,
        MissingChild,
        ReplaceMissingChild,
        MissingAll,
        ReadFailure,
        ReadFailureWhilePicking,
        ExplicitEdits,
        RestorePlacement,
        MoveDuringDiscovery,
        MinimizeDuringDiscovery,
        ResizeAndMinimize,
        MaximizeAndMinimize,
        MinimizeMaximizedSession
    }

    private static void RunDocumentSessionViewer(string tempRoot)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        string path = Path.Combine(tempRoot, "viewer-batch.json");
        string rules = Path.Combine(tempRoot, "viewer-session-parsers.json");
        var store = new DocumentSessionStore(path);
        var automatic = Parser("Auto", @".*\.log");
        var renamed = Parser("Renamed", "");
        DisplayParserRuleStore.Save(rules, [automatic, renamed]);
        string file = WriteLog(tempRoot, "viewer-session.log", "first\r\nsecond\r\n" + string.Concat(Enumerable.Repeat("next\r\n", 150)));
        string replacement = WriteLog(tempRoot, "replacement file.log", "replacement");
        var launched = new List<string[]>();
        var source = DocumentSessionStartup.OpenFiles(["--session", file, replacement, file],
            message => throw new InvalidOperationException(message), (exe, arguments) =>
            {
                launched.Add(FileWindowLauncher.CreateStartInfo(exe, arguments).ArgumentList.ToArray());
                return new FileWindowLaunchResult(true, 1, null, null);
            });
        AssertEqual("first argument opens in the current process", source.FilePath, file);
        AssertEqual("each sibling gets its own process", launched.Count, 2);
        AssertSequence("session path with spaces stays one argument", launched[0], "--session", replacement);
        AssertSequence("a repeated path opens a separate window", launched[1], "--session", file);
        AssertEqual("opening does not save until the window closes", store.Read(), null);
        CheckViewer(fresh: source, closeGroup: SharedClose);
        foreach (string[] arguments in launched)
        {
            CheckViewer(fresh: DocumentSessionStartup.OpenFiles(arguments, message => throw new InvalidOperationException(message)),
                closeGroup: SharedClose);
        }

        var created = store.Read()!.Entries;
        AssertEqual("three separate windows saved", created.Select(item => item.Id).Distinct().Count(), 3);
        AssertEqual("two different entries for the same file", created.Count(item => item.File.FilePath == file), 2);
        AssertEqual("a new session uses automatic parser selection", created.All(item => item.File.ParserRuleId == automatic.Id), true);
        CheckViewer(fresh: source);
        AssertEqual("closing a session window alone replaces the group", store.Read()!.Entries.Single().File.FilePath, file);

        var entry = SessionEntry(file, "second", 7);
        entry = entry with { File = entry.File with { ParserRuleId = renamed.Id } };
        WriteDocumentBatch(path, entry);

        CheckViewer(SessionAction.CloseWhileLoading);
        AssertEqual("closing before completion preserves the previous layout",
            ReadSession().ManualFilters![0].Query, "second");
        CheckViewer();
        AssertEqual("restored parser was saved by ID", store.Read()!.Entries.Single().File.ParserRuleId, renamed.Id);
        AssertEqual("returned session preserves reading offset", ReadSession().MainView?.SourceOffset, 7L);
        AssertEqual("returned session preserves nested controls",
            ReadSession().GetRestorableBranches(1).Single().Filters![0].Query, "branch-second");
        CheckViewer(SessionAction.ReplaceFile);
        AssertEqual("the replacement takes the same slot", store.Read()!.Entries.Single().Id, entry.Id);
        AssertEqual("successful replacement is returned instead", store.Read()!.Entries.Single().File.FilePath, replacement);
        CheckViewer(SessionAction.OpenBeforeDiscovery);
        AssertEqual("opening explicitly during discovery does not consume a session", store.Read()!.Entries.Single().File.FilePath, replacement);

        foreach (var action in new[] { SessionAction.CloseAllDuringDiscovery, SessionAction.CloseAllAfterFailedHold })
        {
            WriteDocumentBatch(path, entry);
            CheckViewer(action);
            AssertEqual($"{action}: closing all keeps the window that was still opening",
                string.Join("|", store.Read()!.Entries.Where(item => !item.IsClaimed).Select(item => item.File.FilePath).Order()),
                string.Join("|", new[] { file, replacement }.Order()));
        }

        WriteDocumentBatch(path, entry);
        CheckViewer(SessionAction.CancelOpen);
        foreach (var action in new[] { SessionAction.OpenWhileReading, SessionAction.OpenWhileChecking, SessionAction.ReplaceDeferredReader })
        {
            WriteDocumentBatch(path, entry);
            CheckViewer(action);
            AssertEqual($"{action}: explicit replacement wins over the old reader", store.Read()!.Entries.Single().File.FilePath, replacement);
        }

        foreach (var action in new[] { SessionAction.ReadFailure, SessionAction.ReadFailureWhilePicking })
        {
            WriteDocumentBatch(path, entry);
            CheckViewer(action);
            AssertEqual($"{action}: a failed read returns the original snapshot", ReadSession().ManualFilters![0].Query, "second");
        }

        foreach (var action in new[] { SessionAction.ReplaceSameSize, SessionAction.RewriteSameSize,
            SessionAction.DeleteBeforeCheck, SessionAction.GrowDuringCheck })
        {
            string changing = WriteLog(tempRoot, action + ".log", "first\r\nsecond");
            WriteDocumentBatch(path, entry with { File = entry.File with { FilePath = changing } });
            CheckViewer(action, expectedRow: action == SessionAction.GrowDuringCheck ? "Renamed:second" : "Renamed:edited");
            AssertEqual($"{action}: the original Filter survives", ReadSession().ManualFilters!.Single().Query, "second");
            AssertEqual($"{action}: the original Detached survives", ReadSession().GetRestorableBranches(1).Single().Filters![0].Query, "branch-second");
        }

        WriteDocumentBatch(path, entry);
        CheckViewer(SessionAction.ReplaceMissingChild);
        AssertEqual("replacing an unclaimed child leaves the batch alone", store.Read()!.Entries.Count, 1);
        CheckViewer(SessionAction.MissingChild);
        AssertEqual("the missing child is discarded", store.Read()!.Entries.Count, 0);
        WriteDocumentBatch(path, entry);
        CheckViewer(SessionAction.MissingAll);
        AssertEqual("no files left in the batch", store.Read()!.Entries.Count, 0);

        CheckViewer(SessionAction.ExplicitEdits, source);
        AssertEqual("explicit --session permits changing the parser during reading",
            store.Read()!.Entries.Single().File.ParserRuleId, renamed.Id);
        AssertEqual("explicit --session permits editing Filters during reading", ReadSession().ManualFilters!.Single().Query, "manual");

        string emptyFile = WriteLog(tempRoot, "empty-session.log", "");
        WriteDocumentBatch(path, entry with { File = new LastOpenedFileState(emptyFile, null) });
        CheckViewer(expectedRow: null);
        AssertEqual("empty file is restored without selecting by file name", store.Read()!.Entries.Single().File.Parser, default(ParserSelection));

        var lockedFilter = Parser("WithFilter", "");
        lockedFilter.Stages.Add(new() { Mode = DisplayParserMode.Filter, Rule = "second", UseRegex = true });
        DisplayParserRuleStore.Save(rules, [automatic, renamed, lockedFilter]);
        var tree = new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            MainView = new SavedViewportState { SourceOffset = 7 },
            ParserFilters = [new() { Query = "second", ShowInputPane = true }],
            ManualFilters = [new() { Query = "abc", IgnoreCase = true }],
            EmptyFilter = new() { InvertMatch = true },
            DetachedBranches = [Branch(1, 0, 0, "ERROR"), Branch(2, 1, 1, "nested"), Branch(3, 0, 1, "WARN")]
        };
        WriteDocumentBatch(path, entry with { File = entry.File with { ParserRuleId = lockedFilter.Id, Session = tree.ToJson() } });
        CheckViewer(expectedRow: "WithFilter:second");
        var restored = ReadSession();
        AssertEqual("the locked prefix keeps its saved visibility", restored.ParserFilters!.Single().ShowInputPane, true);
        AssertEqual("manual Filter options survive", restored.ManualFilters!.Single().IgnoreCase, true);
        AssertEqual("the empty Filter keeps its own options", (restored.EmptyFilter!.IgnoreCase, restored.EmptyFilter.InvertMatch), (false, true));
        AssertSequence("restored siblings and child keep their numbers and prefixes",
            restored.GetRestorableBranches(1).Select(b => $"{b.Number}:{b.ParentNumber}:{b.ParentManualPrefixCount}:{b.Filters!.Single().Query}").ToArray(),
            "1:0:0:ERROR", "3:0:1:WARN", "2:1:1:nested");

        var placement = SavedFileSession.FromJson(entry.File.Session)!;
        placement.MainWindow!.Left = 45;
        placement.MainWindow.Top = 45;
        foreach (var action in new[]
        {
            SessionAction.RestorePlacement, SessionAction.MoveDuringDiscovery, SessionAction.MinimizeDuringDiscovery,
            SessionAction.ResizeAndMinimize, SessionAction.MaximizeAndMinimize
        })
        {
            WriteDocumentBatch(path, entry with { File = entry.File with { Session = placement.ToJson() } });
            CheckViewer(action);
        }

        placement.MainWindow.WindowState = WindowStateStore.MaximizedState;
        placement.DetachedBranches![0] = new SavedDetachedBranch
        {
            Number = 1, ParentNumber = 0, ParentManualPrefixCount = 1,
            Filters = [new() { Query = "branch-second" }], Window = placement.MainWindow
        }.ToJson();
        foreach (var action in new[]
        {
            SessionAction.MinimizeMaximizedSession, SessionAction.CancelPickerWhileReading,
            SessionAction.CancelCloseWhileReading, SessionAction.RetrySaveWhileReading, SessionAction.DiscardSaveWhileReading
        })
        {
            string log = action is SessionAction.CancelPickerWhileReading or SessionAction.CancelCloseWhileReading
                ? WriteLog(tempRoot, action + ".log", "first\r\nsecond")
                : file;
            WriteDocumentBatch(path, entry with { File = entry.File with { Session = placement.ToJson(), FilePath = log } });
            CheckViewer(action, expectedRow: action == SessionAction.CancelCloseWhileReading ? "Renamed:end" : "Renamed:second");
        }

        renamed.Stages[0].Mode = (DisplayParserMode)42;
        DisplayParserRuleStore.Save(rules, [automatic, renamed]);
        WriteDocumentBatch(path, entry);
        CheckViewer(expectedRow: "second");

        SavedFileSession ReadSession() => SavedFileSession.FromJson(store.Read()!.Entries.Single().File.Session)!;

        static JsonElement Branch(int number, int parent, int prefix, string query) => new SavedDetachedBranch
        {
            Number = number, ParentNumber = parent, ParentManualPrefixCount = prefix,
            Filters = [new() { Query = query }]
        }.ToJson();

        void CheckViewer(SessionAction action = SessionAction.Restore, LogContentSource? fresh = null,
            string? expectedRow = "Renamed:second", string? closeGroup = null)
        {
            using var gate = new ManualResetEventSlim();
            var viewer = new ViewerWindow(fresh ?? LogContentSource.FromMemory("Untitled", []),
                ThemeSettingsStore.DefaultThemeName, parserRulesPath: rules, documentSessionStore: fresh is null ? null : store);
            // Saving the session also clears the individual file. Never touch the user's state.
            Field("_windowStatePath").SetValue(viewer, path + ".window");
            var host = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_OVERLAPPEDWINDOW,
                -10000, -10000, 900, 640, IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
            AssertEqual("session viewer host created", host != IntPtr.Zero, true);
            var handle = GCHandle.Alloc(viewer);
            try
            {
                NativeMethods.SetWindowLongPtrW(host, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
                if (fresh is not null)
                {
                    Invoke("OnCreate", host);
                    Invoke("BeginInitialOpen");
                    CheckControls(true);
                    if (action == SessionAction.ExplicitEdits)
                    {
                        NativeMethods.SendMessageW(Control("_parserCombo"), NativeMethods.CB_SETCURSEL, new IntPtr(2), IntPtr.Zero);
                        Invoke("OnParserSelectionChanged");
                        NativeMethods.SetWindowTextW(FilterControl("SearchEdit"), "manual");
                        Invoke("OnCommand", new IntPtr(NativeMethods.EN_CHANGE << 16), FilterControl("SearchEdit"));
                        CompleteOpen();
                        AssertEqual("the old parser was not published", Reader() is null, true);
                    }

                    CompleteOpen();
                    if (action == SessionAction.ExplicitEdits)
                    {
                        AssertEqual("explicit opens use the current parser", Reader()!.CurrentRows[0], "Renamed:first");
                    }

                    Field("_closeAllGroup").SetValue(viewer, closeGroup);
                    AssertEqual("new session window saves on normal close", Invoke("TrySaveDocumentSession"), true);
                    return;
                }

                var batch = store.Read()!;
                var pending = batch.Entries.Single();
                bool child = action is SessionAction.MissingChild or SessionAction.ReplaceMissingChild;
                string[] args = child ? [$"--restore-document={batch.Id}:{pending.Id}:{pending.File.SessionId}:{pending.ClaimProcessId}"] : [];
                // A reader that blocks replacing the file makes the first claim fail.
                using var blocked = action == SessionAction.CloseAllAfterFailedHold
                    ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)
                    : null;
                var startup = DocumentSessionStartup.Begin(args, store, _ =>
                {
                    gate.Wait();
                    return !child && action != SessionAction.MissingAll;
                })!;
                Field("_documentStartup").SetValue(viewer, startup);
                Invoke("OnCreate", host);
                Invoke("ShowInitialWindow", NativeMethods.SW_SHOWNOACTIVATE);
                AssertEqual("the host is usable before discovery finishes", startup.Ready.IsCompleted, false);
                CheckControls(false);
                if (blocked is not null)
                {
                    AssertEqual("the first claim failed", store.Read()!.Entries.Single().IsClaimed, false);
                    AssertEqual("closing all is refused while the entry is not held", Invoke("TryReserveWindows"), ReservationReply.Busy);
                    AssertEqual("a refusal leaves the window usable", NativeMethods.IsWindowEnabled(host), true);
                    blocked.Dispose();
                    AssertEqual("closing all holds the entry first", Invoke("TryReserveWindows"), ReservationReply.Accepted);
                    Invoke("ReleaseWindows", (object)null!);
                }

                AssertEqual("a second start cannot restore the same window", DocumentSessionStartup.Begin([], store), null);
                if (action is SessionAction.CloseAllDuringDiscovery or SessionAction.CloseAllAfterFailedHold)
                {
                    store.SaveWindow(null, new LastOpenedFileState(replacement, null), SharedClose);
                    Field("_closeAllGroup").SetValue(viewer, SharedClose);
                    AssertEqual("close all during discovery", Invoke("TrySaveDocumentSession"), true);
                    Field("_closing").SetValue(viewer, true);
                    return;
                }

                void ShowPicker() => Invoke("PauseDocumentRestore");
                void ClosePicker() => Invoke("EndRestorePause", false);

                void FinishDiscovery()
                {
                    gate.Set();
                    AssertEqual("file check finishes", startup.Ready.Wait(5000), true);
                    if (action == SessionAction.CancelOpen)
                    {
                        // The probe is done, but its window message has not been dispatched yet.
                        ClosePicker();
                        AssertEqual("closing a picker cannot present an undispatched session", Field("_restoredEntry").GetValue(viewer), null);
                        ShowPicker();
                    }
                    Invoke("BeginInitialOpen");
                }

                if (action is SessionAction.CancelOpen or SessionAction.ReplaceMissingChild or SessionAction.OpenBeforeDiscovery)
                {
                    ShowPicker();
                    FinishDiscovery();
                    AssertEqual("the picker defers discovery", Field("_restoredEntry").GetValue(viewer), null);
                    if (action != SessionAction.CancelOpen)
                    {
                        OpenExplicitly();
                        AssertEqual("another start can restore the replaced session", store.Read()!.Entries.Single().IsClaimed, false);
                    }

                    ClosePicker();
                    if (action != SessionAction.CancelOpen)
                    {
                        CompleteOpen();
                        AssertEqual("the explicit file wins", Reader()!.CurrentRows[0], "Auto:replacement");
                        return;
                    }
                }
                else if (action == SessionAction.MissingChild)
                {
                    bool closeRequested = false;
                    NativeMethods.SubclassProc cancelClose = (hwnd, msg, w, l, _, _) =>
                    {
                        if (msg != NativeMethods.WM_CLOSE)
                        {
                            return NativeMethods.DefSubclassProc(hwnd, msg, w, l);
                        }

                        closeRequested = true;
                        return IntPtr.Zero;
                    };
                    AssertEqual("install close cancellation", NativeMethods.SetWindowSubclass(host, cancelClose, 1, 0), true);
                    try { FinishDiscovery(); }
                    finally { NativeMethods.RemoveWindowSubclass(host, cancelClose, 1); }
                    AssertEqual("missing child requested close", closeRequested, true);
                    AssertEqual("a cancelled close still allows saving", Field("_windowStateSaved").GetValue(viewer), false);
                    CheckControls(true);
                    CompleteOpen();
                    OpenExplicitly();
                    CompleteOpen();
                    AssertEqual("a later file is eligible for normal saving", Field("_currentContentLoadedSuccessfully").GetValue(viewer), true);
                    return;
                }

                if (action is SessionAction.RestorePlacement or SessionAction.MoveDuringDiscovery
                    or SessionAction.MinimizeDuringDiscovery or SessionAction.ResizeAndMinimize
                    or SessionAction.MaximizeAndMinimize or SessionAction.MinimizeMaximizedSession)
                {
                    var saved = ReadSession().MainWindow!;
                    bool moved = action is SessionAction.MoveDuringDiscovery or SessionAction.ResizeAndMinimize;
                    bool maximized = action == SessionAction.MaximizeAndMinimize;
                    bool minimized = action is SessionAction.MinimizeDuringDiscovery or SessionAction.ResizeAndMinimize
                        or SessionAction.MaximizeAndMinimize or SessionAction.MinimizeMaximizedSession;
                    if (moved)
                    {
                        NativeMethods.SetWindowPos(host, IntPtr.Zero, 110, 125, 920, 680,
                            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    }
                    else if (maximized)
                    {
                        NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWMAXIMIZED);
                    }

                    var expectedPlacement = moved || maximized ? WindowStateStore.CapturePlacement(host)! : saved;
                    if (minimized)
                    {
                        NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWMINIMIZED);
                        // The STATIC test host does not forward WM_SIZE to the viewer.
                        Invoke("OnSize", NativeMethods.SIZE_MINIMIZED);
                        AssertEqual("the fixture minimized the session window", NativeMethods.IsIconic(host), true);
                    }

                    FinishDiscovery();
                    CheckControls(false);
                    CompleteOpen();
                    CompleteOpen();
                    CheckControls(true);
                    AssertEqual($"{action}: opening preserves minimization", NativeMethods.IsIconic(host), minimized);
                    IntPtr detached = DetachedWindows().Single();
                    AssertEqual($"{action}: Detached follows main visibility", NativeMethods.IsWindowVisible(detached), !minimized);
                    AssertEqual($"{action}: save before restoring the window", Invoke("TrySaveDocumentSession"), true);
                    CheckPosition("saved on close", ReadSession().MainWindow!);
                    if (action == SessionAction.MinimizeMaximizedSession)
                    {
                        AssertEqual("the hidden Detached retains its maximized state",
                            ReadSession().GetRestorableBranches(1).Single().Window!.WindowState, WindowStateStore.MaximizedState);
                    }
                    if (minimized)
                    {
                        const int Restore = 9;
                        NativeMethods.ShowWindow(host, Restore);
                        Invoke("OnSize", NativeMethods.SIZE_RESTORED);
                        AssertEqual($"{action}: the restored Detached is visible", NativeMethods.IsWindowVisible(detached), true);
                        if (action == SessionAction.MinimizeMaximizedSession)
                        {
                            AssertEqual("the Detached is shown maximized",
                                WindowStateStore.CapturePlacement(detached)!.WindowState, WindowStateStore.MaximizedState);
                        }
                    }

                    CheckPosition("shown after restore", WindowStateStore.CapturePlacement(host)!);
                    return;

                    void CheckPosition(string step, SavedWindowPlacement actual) =>
                        AssertEqual($"{action}: {step}",
                            (actual.Left, actual.Top, actual.Width, actual.Height, actual.WindowState),
                            (expectedPlacement.Left, expectedPlacement.Top, expectedPlacement.Width, expectedPlacement.Height, expectedPlacement.WindowState));
                }

                if (action is SessionAction.ReadFailure or SessionAction.ReadFailureWhilePicking)
                {
                    using var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                    FinishDiscovery();
                    CheckControls(false);
                    DismissSessionDialog(host, "open error", () =>
                    {
                        if (action == SessionAction.ReadFailureWhilePicking)
                        {
                            ShowPicker();
                            CompleteOpen();
                            CheckControls(false);
                            ClosePicker();
                        }
                        else
                        {
                            CompleteOpen();
                        }
                    });
                    CheckControls(true);
                    AssertEqual("a failed read has no reader", Reader() is null, true);
                    AssertEqual("failed session saves its last snapshot", Invoke("TrySaveDocumentSession"), true);
                    return;
                }

                if (!gate.IsSet)
                {
                    FinishDiscovery();
                }

                if (action == SessionAction.MissingAll)
                {
                    CheckControls(true);
                    CompleteOpen();
                    AssertEqual("missing batch starts an empty document", Reader()!.CurrentRows.Count, 0);
                    return;
                }

                AssertEqual("session consumed before processing the worker result", store.Read()!.Entries.Count, 0);
                AssertEqual("a second startup cannot duplicate this window", DocumentSessionStartup.Begin([], store), null);
                CheckControls(false);
                AssertEqual("no Detached before the reader is ready", DetachedWindows().Length, 0);
                if (action == SessionAction.CloseWhileLoading)
                {
                    AssertEqual("close while loading", Invoke("TrySaveDocumentSession"), true);
                    Field("_closing").SetValue(viewer, true);
                    CompleteOpen();
                    return;
                }

                string log = pending.File.FilePath;
                if (action == SessionAction.DeleteBeforeCheck)
                {
                    IntPtr read = WaitForReader();
                    File.Delete(log);
                    Invoke("OnOpenComplete", read);
                    DismissSessionDialog(host, "deleted file", CompleteOpen);
                    CheckControls(true);
                    AssertEqual("a deleted file cannot publish the stale reader", Reader() is null, true);
                    AssertEqual("a failed verification creates no Detached", DetachedWindows().Length, 0);
                    AssertEqual("a failed verification preserves the snapshot", Invoke("TrySaveDocumentSession"), true);
                    return;
                }

                if (action is SessionAction.OpenWhileReading or SessionAction.OpenWhileChecking or SessionAction.ReplaceDeferredReader)
                {
                    if (action == SessionAction.OpenWhileChecking)
                    {
                        CompleteOpen();
                    }
                    IntPtr old = WaitForReader();
                    long? oldChange = null;
                    if (action == SessionAction.OpenWhileChecking)
                    {
                        File.AppendAllText(log, "next\r\n");
                        oldChange = WaitForFileChange();
                    }
                    if (action == SessionAction.ReplaceDeferredReader)
                    {
                        ShowPicker();
                        Invoke("OnOpenComplete", old);
                        CheckControls(false);
                        AssertEqual("the picker holds the old reader", Reader() is null, true);
                        OpenExplicitly();
                        ClosePicker();
                    }
                    else
                    {
                        OpenExplicitly();
                        Invoke("OnOpenComplete", old);
                    }

                    AssertEqual("late completion does not restore the old layout", DetachedWindows().Length, 0);
                    AssertEqual("late completion cannot publish the old reader", Reader() is null, true);
                    CompleteOpen();
                    CheckControls(true);
                    AssertEqual("the replacement reader wins", Reader()!.CurrentRows[0], "Auto:replacement");
                    if (oldChange is long oldId)
                    {
                        long currentId = (long)Field("_latestOpenRequestId").GetValue(viewer)!;
                        Invoke("QueueFileChange", currentId);
                        Invoke("OnFileChanged", oldId);
                        AssertEqual("the previous log cannot consume the new log's notification",
                            Field("_pendingFileChangeRequestId").GetValue(viewer), currentId);
                    }
                }
                else
                {
                    if (action == SessionAction.CancelPickerWhileReading)
                    {
                        IntPtr pendingReader = WaitForReader();
                        DismissSessionDialog(host, "Open file", () => Invoke("OpenFileInCurrentWindow"), () =>
                        {
                            Invoke("OnOpenComplete", pendingReader);
                            AssertEqual("no Detached over the native picker", DetachedWindows().Length, 0);
                            AssertEqual("the reader waits for the picker", Reader() is null, true);
                            File.AppendAllText(log, string.Concat(Enumerable.Repeat("\r\nadded", 20)));
                        });
                        CompleteOpen();
                        AssertEqual("the picker resumes with appended rows", Reader()!.CurrentRows[1], "Renamed:added");
                        AssertEqual("cancelling the picker restores the maximized Detached",
                            WindowStateStore.CapturePlacement(DetachedWindows().Single())!.WindowState, WindowStateStore.MaximizedState);
                    }
                    else if (action is SessionAction.CancelCloseWhileReading or SessionAction.RetrySaveWhileReading or SessionAction.DiscardSaveWhileReading)
                    {
                        int choice = action switch
                        {
                            SessionAction.RetrySaveWhileReading => NativeMethods.IDYES,
                            SessionAction.DiscardSaveWhileReading => NativeMethods.IDNO,
                            _ => NativeMethods.IDCANCEL
                        };
                        IntPtr pendingReader = WaitForReader();
                        using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        bool close = false;
                        DismissSessionDialog(host, action.ToString(), () => close = (bool)Invoke("TrySaveDocumentSession")!, () =>
                        {
                            IntPtr dialog = GetLastActivePopup(host);
                            IntPtr focus = NativeMethods.GetFocus();
                            AssertEqual("the save prompt starts with focus", NativeMethods.IsChild(dialog, focus), true);
                            Invoke("OnOpenComplete", pendingReader);
                            AssertEqual("no Detached over the save prompt", DetachedWindows().Length, 0);
                            AssertEqual("the reader waits for the close decision", Reader() is null, true);
                            AssertEqual("the save prompt keeps focus", NativeMethods.GetFocus(), focus);
                            if (choice == NativeMethods.IDYES)
                            {
                                locked.Dispose();
                            }
                            else if (choice == NativeMethods.IDCANCEL)
                            {
                                File.WriteAllText(log, "end");
                            }
                        }, choice);

                        AssertEqual($"{action}: close decision", close, choice != NativeMethods.IDCANCEL);
                        if (close)
                        {
                            AssertEqual($"{action}: no Detached on close", DetachedWindows().Length, 0);
                            AssertEqual($"{action}: no reader on close", Reader() is null, true);
                            if (choice == NativeMethods.IDYES)
                            {
                                var saved = store.Read()!.Entries.Single();
                                AssertEqual("retry returns the same window", saved.Id, pending.Id);
                                AssertEqual("retry preserves the file, parser and snapshot",
                                    JsonSerializer.Serialize(saved.File with { SessionId = null }),
                                    JsonSerializer.Serialize(pending.File with { SessionId = null }));
                            }
                            else
                            {
                                AssertEqual("close without saving leaves the batch untouched", store.Read()!.Entries.Count, 0);
                            }
                            return;
                        }

                        CompleteOpen();
                        AssertEqual("cancelling close restores the maximized Detached",
                            WindowStateStore.CapturePlacement(DetachedWindows().Single())!.WindowState, WindowStateStore.MaximizedState);
                    }
                    else
                    {
                        IntPtr read = WaitForReader();
                        var initialReader = ((OpenWorkerResult)GCHandle.FromIntPtr(read).Target!).Reader;
                        if (action == SessionAction.ReplaceSameSize)
                        {
                            string rotated = WriteLog(tempRoot, "rotated.log", "first\r\nedited");
                            File.SetLastWriteTimeUtc(rotated, File.GetLastWriteTimeUtc(log));
                            File.Move(rotated, log, overwrite: true);
                        }
                        else if (action == SessionAction.RewriteSameSize)
                        {
                            DateTime written = File.GetLastWriteTimeUtc(log);
                            File.WriteAllText(log, "first\r\nedited");
                            File.SetLastWriteTimeUtc(log, written.AddSeconds(10));
                        }
                        else if (action == SessionAction.GrowDuringCheck)
                        {
                            File.AppendAllText(log, "\r\nthird");
                        }

                        Invoke("OnOpenComplete", read);
                        AssertEqual($"{action}: no reader before verification", Reader() is null, true);
                        IntPtr verified = WaitForReader();
                        if (action == SessionAction.GrowDuringCheck)
                        {
                            File.AppendAllText(log, "\r\nfourth");
                            Invoke("OnFileChanged", WaitForFileChange());
                        }

                        Invoke("OnOpenComplete", verified);
                        if (action == SessionAction.GrowDuringCheck)
                        {
                            const uint changed = NativeMethods.WM_APP_FILE_CHANGED;
                            AssertEqual("one re-read includes the first change", Reader()!.CurrentRows[1], "Renamed:third");
                            AssertEqual("later writes resume through the normal watcher", PeekMessageW(out _, host, changed, changed, 1), true);
                        }
                        else if (action == SessionAction.Restore)
                        {
                            AssertEqual("unchanged files keep the original reader", ((ProjectedViewport)Reader()!).Source == initialReader, true);
                        }
                    }

                    CheckControls(true);
                    AssertEqual($"{action} restores the expected parser and offset", Reader()!.CurrentRows.FirstOrDefault(), expectedRow);
                    var layout = SavedFileSession.FromJson(pending.File.Session);
                    if (layout is not null)
                    {
                        int parserCount = layout.ParserFilters?.Length ?? 0;
                        var text = new System.Text.StringBuilder(256);
                        NativeMethods.GetWindowTextW(FilterControl("SearchEdit", parserCount), text, text.Capacity);
                        AssertEqual("manual Filter text restored", text.ToString(), layout.ManualFilters!.Single().Query);
                        AssertEqual("manual Filter editable after reading", NativeMethods.IsWindowEnabled(FilterControl("SearchEdit", parserCount)), true);
                        AssertEqual("restored Detached count", DetachedWindows().Length, layout.DetachedBranches!.Length);
                        AssertEqual("the window unlocks before searches finish",
                            typeof(ViewerWindow).GetProperty("_searchInProgress", Instance)!.GetValue(viewer), true);
                    }

                    if (action == SessionAction.ReplaceFile)
                    {
                        OpenExplicitly();
                        CompleteOpen();
                        AssertEqual("explicit replacement uses the file-name rule", Reader()!.CurrentRows[0], "Auto:replacement");
                    }
                }

                AssertEqual("normal close returns the updated session", Invoke("TrySaveDocumentSession"), true);
            }
            finally
            {
                gate.Set();
                Invoke("DisposeResources");
                NativeMethods.DestroyWindow(host);
                AuxiliaryWindowRegistry.SetMainWindowMinimized(false);
                handle.Free();
            }

            FieldInfo Field(string name) => typeof(ViewerWindow).GetField(name, Instance)!;
            object? Invoke(string name, params object[] args) => typeof(ViewerWindow).GetMethod(name, Instance)!.Invoke(viewer, args);
            IViewportReader? Reader() => ((ViewportPaneWindow)Field("_mainPane").GetValue(viewer)!).Reader;
            IntPtr Control(string name) => (IntPtr)Field(name).GetValue(viewer)!;
            IntPtr FilterControl(string name, int index = 0)
            {
                object root = Field("_rootSearchBranch").GetValue(viewer)!;
                object level = ((System.Collections.IList)root.GetType().GetProperty("Levels")!.GetValue(root)!)[index]!;
                return (IntPtr)level.GetType().GetField(name)!.GetValue(level)!;
            }

            void OpenExplicitly()
            {
                AssertEqual("open another file", Invoke("TryOpenFileInCurrentWindow", replacement), null);
                CheckControls(true);
            }

            void CheckControls(bool enabled)
            {
                AssertEqual($"{action}: Open stays enabled", NativeMethods.IsWindowEnabled(Control("_openButton")), true);
                foreach (string name in new[] { "_pasteButton", "_parserCombo", "_highlightingButton", "_themeButton",
                    "_regexReferenceButton", "_guideButton" })
                {
                    AssertEqual($"{action}: {name} availability", NativeMethods.IsWindowEnabled(Control(name)), enabled);
                }

                bool editable = enabled && (int)Field("_parserFilterLevelCount").GetValue(viewer)! == 0;
                foreach (string name in new[] { "SearchEdit", "RegexCheckbox", "IgnoreCaseCheckbox", "InvertMatchCheckbox" })
                {
                    AssertEqual($"{action}: {name} availability", NativeMethods.IsWindowEnabled(FilterControl(name)), editable);
                }

                bool Shortcut(int key, bool control, bool shift, bool alt = false) =>
                    viewer.TryHandleViewerKeyDown(new NativeMethods.MSG
                    {
                        hwnd = host, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(key)
                    }, control, shift, alt);

                if (enabled)
                {
                    AssertEqual($"{action}: Ctrl+V is no longer intercepted", Shortcut(NativeMethods.VK_V, true, false), false);
                    return;
                }

                foreach (string name in new[] { "InputVisibilityButton", "MoveUpButton", "DetachButton" })
                {
                    AssertEqual($"{action}: {name} blocked", NativeMethods.IsWindowEnabled(FilterControl(name)), false);
                }

                foreach (bool shift in new[] { false, true })
                {
                    AssertEqual($"{action}: paste blocked (Shift={shift})", Shortcut(NativeMethods.VK_V, true, shift), true);
                    AssertEqual($"{action}: save blocked (Shift={shift})", Shortcut(NativeMethods.VK_S, true, shift), true);
                    AssertEqual($"{action}: V without Ctrl passes through (Shift={shift})", Shortcut(NativeMethods.VK_V, false, shift), false);
                    AssertEqual($"{action}: S without Ctrl passes through (Shift={shift})", Shortcut(NativeMethods.VK_S, false, shift), false);
                }

                // Hold the operation so that this check only covers the routing of the key.
                Field("_closeAllRunning").SetValue(viewer, 1);
                AssertEqual($"{action}: Ctrl+Shift+W is handled", Shortcut(NativeMethods.VK_W, true, true), true);
                Field("_closeAllRunning").SetValue(viewer, 0);
                AssertEqual($"{action}: Ctrl+Alt+W passes through", Shortcut(NativeMethods.VK_W, true, false, alt: true), false);
                AssertEqual($"{action}: Ctrl+W still works", Shortcut(NativeMethods.VK_W, true, false), true);
                AssertEqual($"{action}: Ctrl+W requests a close", PeekMessageW(out _, host, NativeMethods.WM_CLOSE, NativeMethods.WM_CLOSE, 1), true);
            }

            IntPtr WaitForReader()
            {
                const uint complete = NativeMethods.WM_APP_OPEN_COMPLETE;
                NativeMethods.MSG message = default;
                AssertEqual("session open worker completed", SpinWait.SpinUntil(
                    () => PeekMessageW(out message, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
                return message.lParam;
            }

            void CompleteOpen() => Invoke("OnOpenComplete", WaitForReader());

            long WaitForFileChange()
            {
                const uint changed = NativeMethods.WM_APP_FILE_CHANGED;
                NativeMethods.MSG message = default;
                AssertEqual($"{action}: the monitor is active before publishing the reader", SpinWait.SpinUntil(
                    () => PeekMessageW(out message, host, changed, changed, 1), TimeSpan.FromSeconds(5)), true);
                return message.wParam.ToInt64();
            }
        }

        static IntPtr[] DetachedWindows() => AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()
            .Where(hwnd => DetachedFilterWindow.FromHandle(hwnd) is not null).ToArray();

        static DisplayParserRule Parser(string name, string pattern) => new()
        {
            Name = name, FileNameRegex = pattern,
            Stages = [new DisplayParserStage { Mode = DisplayParserMode.Regex, Rule = "(.*)", Template = name + ":$1" }]
        };
    }

    private static void DismissSessionDialog(IntPtr host, string name, Action show, Action? whileOpen = null, int choice = 0)
    {
        const int Timer = 199;
        IntPtr dismissed = IntPtr.Zero;
        Exception? failure = null;
        NativeMethods.SubclassProc driver = (hwnd, msg, w, l, _, _) =>
        {
            if (msg == NativeMethods.WM_TIMER && w == new IntPtr(Timer))
            {
                IntPtr popup = GetLastActivePopup(host);
                if (popup != dismissed && popup != IntPtr.Zero && popup != host && NativeMethods.IsWindowVisible(popup))
                {
                    if (dismissed == IntPtr.Zero)
                    {
                        dismissed = popup;
                        try { whileOpen?.Invoke(); }
                        catch (Exception ex) { failure = ex; }
                    }
                    else
                    {
                        failure ??= new InvalidOperationException("Unexpected second dialog.");
                    }

                    if (choice != 0 && failure is null)
                    {
                        NativeMethods.PostMessageW(popup, NativeMethods.WM_COMMAND, new IntPtr(choice), IntPtr.Zero);
                    }
                    else
                    {
                        NativeMethods.PostMessageW(popup, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                }
                return IntPtr.Zero;
            }
            return NativeMethods.DefSubclassProc(hwnd, msg, w, l);
        };
        AssertEqual($"install {name} driver", NativeMethods.SetWindowSubclass(host, driver, 1, 0), true);
        try
        {
            NativeMethods.SetTimer(host, Timer, 20, IntPtr.Zero);
            show();
            if (failure is not null)
            {
                throw new InvalidOperationException($"{name}: check failed while the dialog was open.", failure);
            }
            AssertEqual($"{name} dialog was shown", dismissed != IntPtr.Zero, true);
        }
        finally
        {
            NativeMethods.KillTimer(host, Timer);
            NativeMethods.RemoveWindowSubclass(host, driver, 1);
        }
    }

    private static int RunDocumentSessionPeer(string path, string entryId)
    {
        var store = new DocumentSessionStore(path);
        var batch = store.Read()!;
        var entry = batch.Entries.Single(item => item.Id == entryId);
        Console.WriteLine("ready");
        switch (Console.ReadLine())
        {
            case "restore":
                break;
            case "discard":
                store.DiscardPending();
                return 0;
            case "save":
                return store.SaveWindow(null, entry.File) ? 0 : 1;
            default:
                return 1;
        }

        if (store.TryClaim(batch.Id, entry) is { } claim)
        {
            if (!store.Consume(claim) || !store.SaveWindow(claim, claim.File, SharedClose))
            {
                return 1;
            }

            Console.WriteLine("restored");
        }

        return 0;
    }
}
