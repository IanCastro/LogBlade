using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private const uint CheckLoaded = NativeMethods.WM_APP + 200;
    private const uint PressCloseAll = CheckLoaded + 1;
    private const uint OpenDraft = CheckLoaded + 2;
    private const uint RevertDraft = CheckLoaded + 3;
    private const uint HoldFailedOpen = CheckLoaded + 4;
    private const uint CheckKeptOpen = CheckLoaded + 5;
    private const uint DraftOpened = CheckLoaded + 6;
    private const uint JoinSession = CheckLoaded + 7;
    private const uint OpenExport = CheckLoaded + 8;
    private const uint CloseExport = CheckLoaded + 9;
    private const uint StopPeer = CheckLoaded + 10;

    private static void RunCloseAllShortcut(string tempRoot)
    {
        string logA = WriteLog(tempRoot, "close-a.log", "a");
        string logB = WriteLog(tempRoot, "close-b.log", "b");
        string NewSession() => Path.Combine(tempRoot, $"close-all-{Guid.NewGuid():N}.json");

        // Every viewer closes. Only those with a file join the batch, including the same file twice.
        // An earlier session that was never restored does not come back.
        string session = NewSession();
        WriteDocumentBatch(session, SessionEntry(logA, "earlier", 0), SessionEntry(logA, "earlier", 0));
        WithPeers([(session, logA), (session, logB), (session, logB), (session, "")], peers =>
        {
            Send(peers[1], PressCloseAll);
            AssertClosed(peers);
            AssertBatch(session, logA, logB, logB);
        });

        // Windows closed one by one before Ctrl+Shift+W do not come back with the others.
        session = NewSession();
        WithPeers([(session, logA), (session, logA), (session, logB), (session, logB), (session, logB)], peers =>
        {
            foreach (var peer in peers)
            {
                Send(peer, JoinSession);
            }

            CloseOne(peers[0]);
            AssertBatch(session, logA);
            CloseOne(peers[1]);
            AssertBatch(session, logA);
            Send(peers[2], PressCloseAll);
            AssertClosed(peers[2..]);
            AssertBatch(session, logB, logB, logB);
        });

        // Outside a session, a single close also replaces the pending windows, and the reverse.
        session = NewSession();
        WriteDocumentBatch(session, SessionEntry(logB, "earlier", 0));
        WithPeers([(session, ""), (session, logA), (session, logB)], peers =>
        {
            CloseOne(peers[0]);
            AssertBatch(session, logB);
            CloseOne(peers[1]);
            AssertBatch(session);
            AssertEqual("the closed file is restored next", Candidate(session), Path.GetFullPath(logA));
            Send(peers[2], PressCloseAll);
            AssertClosed(peers[2..]);
            AssertBatch(session, logB);
            AssertEqual("closing all replaces the individual file", Candidate(session), null);
        });

        // The individual file is not lost if its restoration failed, whichever window starts the operation.
        foreach (int origin in new[] { 0, 1 })
        {
            session = NewSession();
            LastOpenedFileState saved = SessionEntry(logA, "unrestored", 0).File;
            WindowStateStore.SavePreservingLastOpenedFileState(WindowStatePath(session), new WindowStateSettings(), saved);
            using var locked = new FileStream(logA, FileMode.Open, FileAccess.Read, FileShare.None);
            WithPeers([(session, logA), (session, logB)], peers =>
            {
                DismissNotice(peers[0].Viewer, "Failed to open file:");
                AssertEqual("a failed restoration keeps the individual file", Candidate(session), Path.GetFullPath(logA));
                Send(peers[origin], PressCloseAll);
                AssertClosed(peers);
                AssertBatch(session, logA, logB);
                LastOpenedFileState kept = new DocumentSessionStore(session).Read()!.Entries.Single(entry => entry.File.FilePath == logA).File;
                AssertEqual("the unrestored window keeps its Filters", SavedFileSession.FromJson(kept.Session)!.ManualFilters!.Single().Query,
                    SavedFileSession.FromJson(saved.Session)!.ManualFilters!.Single().Query);
            });
        }

        // Two windows closing together never clear what the other one has just saved.
        foreach (bool sessionFirst in new[] { true, false })
        {
            session = NewSession();
            WithPeers([(session, logA), (session, logB)], peers =>
            {
                Send(peers[0], JoinSession);
                var (first, second) = sessionFirst ? (peers[0], peers[1]) : (peers[1], peers[0]);
                // Holding the batch stops both windows between saving and clearing.
                WindowStateStore.WithWriteLock(session, () =>
                {
                    NativeMethods.PostMessageW(first.Viewer, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(300);
                    NativeMethods.PostMessageW(second.Viewer, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(300);
                    return true;
                }, "Global\\LogBlade.Configuration.");
                AssertClosed(peers);
                bool batch = new DocumentSessionStore(session).Read() is { Entries.Count: 1 };
                AssertEqual("only the last of two simultaneous closes is restored", batch != (Candidate(session) is not null), true);
            });
        }

        // One draft keeps every viewer open. The shortcut also works inside the editor.
        session = NewSession();
        WithPeers([(session, logA), (session, logB)], peers =>
        {
            Send(peers[1], OpenDraft);
            Send(peers[0], PressCloseAll);
            DismissNotice(peers[0].Viewer, "A LogBlade window has unsaved configuration changes.");
            foreach (var peer in peers)
            {
                Send(peer, CheckKeptOpen);
            }
            AssertEqual("a refusal writes no session", File.Exists(session), false);
            Send(peers[1], RevertDraft);
            Send(peers[1], PressCloseAll);
            AssertClosed(peers);
            AssertBatch(session, logA, logB);
        });

        // An open Export window keeps every viewer open, like the native dialogs.
        session = NewSession();
        WithPeers([(session, logA), (session, logB)], peers =>
        {
            Send(peers[1], OpenExport);
            Send(peers[0], PressCloseAll);
            DismissNotice(peers[0].Viewer, "A LogBlade window cannot be reserved right now.");
            Send(peers[1], PressCloseAll);
            DismissNotice(peers[1].Viewer, "A LogBlade window cannot be reserved right now.");
            foreach (var peer in peers)
            {
                Send(peer, CheckKeptOpen);
            }
            AssertEqual("an open export writes no session", File.Exists(session), false);
            Send(peers[1], CloseExport);
            Send(peers[0], PressCloseAll);
            AssertClosed(peers);
            AssertBatch(session, logA, logB);
        });

        // A viewer that cannot save its session stays open and resumes what was held.
        session = NewSession();
        string broken = NewSession();
        File.WriteAllText(broken, "{");
        WithPeers([(session, logA), (broken, logB)], peers =>
        {
            Send(peers[1], HoldFailedOpen);
            Send(peers[0], PressCloseAll);
            AssertClosed([peers[0]]);
            AssertBatch(session, logA);

            IntPtr viewer = peers[1].Viewer;
            IntPtr prompt = IntPtr.Zero;
            AssertEqual("save failure shown", SpinWait.SpinUntil(
                () => (prompt = FindDialog(viewer)) != IntPtr.Zero, TimeSpan.FromSeconds(5)), true);
            AssertEqual("the prompt offers to close without saving",
                NativeMethods.GetDlgItem(prompt, NativeMethods.IDNO) != IntPtr.Zero, true);
            NativeMethods.PostMessageW(prompt, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            AssertEqual("save failure closed", SpinWait.SpinUntil(
                () => !NativeMethods.IsWindow(prompt), TimeSpan.FromSeconds(5)), true);
            DismissNotice(viewer, "Failed to open file: held failure");
            Send(peers[1], CheckKeptOpen);
            AssertEqual("cancelling keeps the invalid session file", File.ReadAllText(broken), "{");

            File.Delete(broken);
            Send(peers[1], PressCloseAll);
            AssertClosed([peers[1]]);
            AssertBatch(broken, logB);
        });

        // A viewer that closes alone can have Export open. The prompt has its own message loop, so Export waits for it.
        broken = NewSession();
        File.WriteAllText(broken, "{");
        WithPeers([(broken, logA)], peers =>
        {
            Send(peers[0], JoinSession);
            Send(peers[0], OpenExport);
            IntPtr viewer = peers[0].Viewer;
            IntPtr export = FindDialog(viewer, className: "LogBladeExportOptionsWindow");
            AssertEqual("export enabled before the prompt", NativeMethods.IsWindowEnabled(export), true);
            NativeMethods.PostMessageW(viewer, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            IntPtr prompt = IntPtr.Zero;
            AssertEqual("save failure shown with export open", SpinWait.SpinUntil(
                () => (prompt = FindDialog(viewer)) != IntPtr.Zero, TimeSpan.FromSeconds(5)), true);
            AssertEqual("export disabled during the prompt", NativeMethods.IsWindowEnabled(export), false);
            NativeMethods.PostMessageW(prompt, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            AssertEqual("export enabled after the prompt", SpinWait.SpinUntil(
                () => NativeMethods.IsWindowEnabled(export), TimeSpan.FromSeconds(5)), true);
            File.Delete(broken);
            CloseOne(peers[0]);
        });

        static string? Candidate(string session) =>
            WindowStateStore.LoadLastOpenedFileState(WindowStatePath(session))?.FilePath;

        static void CloseOne((Process Process, IntPtr Control, IntPtr Viewer) peer)
        {
            AssertEqual("close one viewer", NativeMethods.PostMessageW(peer.Viewer, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero), true);
            AssertClosed([peer]);
        }

        static void AssertBatch(string path, params string[] logs) =>
            AssertEqual("files in the session", string.Join("|", new DocumentSessionStore(path).Read()!.Entries
                .Select(entry => entry.File.FilePath).Order()), string.Join("|", logs.Select(Path.GetFullPath).Order()));

        static void AssertClosed(IReadOnlyList<(Process Process, IntPtr Control, IntPtr Viewer)> peers)
        {
            foreach (var peer in peers)
            {
                AssertEqual("viewer closed", peer.Process.WaitForExit(10000), true);
                AssertEqual("viewer ended normally", peer.Process.ExitCode, 0);
            }
        }

        static void Send((Process Process, IntPtr Control, IntPtr Viewer) peer, uint command)
        {
            AssertEqual("post to viewer", NativeMethods.PostMessageW(peer.Control, command, IntPtr.Zero, IntPtr.Zero), true);
            AssertEqual($"viewer command {command - CheckLoaded}", Reply(peer.Process), "ok");
        }

        static void WithPeers((string Session, string Log)[] files,
            Action<(Process Process, IntPtr Control, IntPtr Viewer)[]> action)
        {
            Process[] processes = files.Select(file =>
                StartCoordinationProcess("--close-all-window", file.Session, file.Log)).ToArray();
            try
            {
                var peers = processes.Select(process =>
                {
                    IntPtr control = new(long.Parse(Reply(process)));
                    AssertEqual("viewer loaded", SpinWait.SpinUntil(() =>
                    {
                        NativeMethods.PostMessageW(control, CheckLoaded, IntPtr.Zero, IntPtr.Zero);
                        return Reply(process) == "loaded";
                    }, TimeSpan.FromSeconds(10)), true);
                    return (process, control, new IntPtr(long.Parse(Reply(process))));
                }).ToArray();
                action(peers);
            }
            finally
            {
                foreach (Process process in processes)
                {
                    // A failed check can leave a prompt open that ignores the end of the input.
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }

                    process.Dispose();
                }
            }
        }
    }

    private static string WindowStatePath(string session) => session + ".window";

    // Runs the real viewer loop. A hidden window on the same thread receives the commands.
    private static int RunCloseAllPeer(string tempRoot, string session, string log)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        AppTheme.Initialize(ThemeSettingsStore.DefaultDefinition);
        // Restore the individual file when it is the requested log, like a start without arguments.
        LastOpenedFileState? saved = WindowStateStore.LoadLastOpenedFileState(WindowStatePath(session));
        saved = saved?.FilePath == log ? saved : null;
        var viewer = new ViewerWindow(log.Length == 0 ? LogContentSource.FromMemory("Untitled", []) : LogContentSource.FromFile(log),
            ThemeSettingsStore.DefaultThemeName, saved, parserRulesPath: Path.Combine(tempRoot, "parsers.json"));
        // Never write the user's window state or session.
        Field("_windowStatePath").SetValue(viewer, WindowStatePath(session));
        Field("_documentSessionPath").SetValue(viewer, session);

        var closeShortcut = typeof(ViewerWindow).GetMethod("TryHandleKeyDuringConfiguration", Instance)!
            .CreateDelegate<Func<NativeMethods.MSG, bool>>(viewer);
        HighlightRuleManagerWindow? editor = null;
        Exception? failure = null;
        IntPtr control = IntPtr.Zero;
        NativeMethods.SubclassProc driver = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message is < CheckLoaded or > StopPeer)
            {
                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }

            try
            {
                Handle(message);
            }
            catch (Exception ex)
            {
                failure = ex;
                Console.WriteLine(ex.Message);
                NativeMethods.DestroyWindow(Viewer());
            }

            return IntPtr.Zero;
        };
        control = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_POPUP, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        AssertEqual("install close driver", NativeMethods.SetWindowSubclass(control, driver, 1, 0), true);
        // EOF also arrives if the test runner exits unexpectedly.
        _ = Task.Run(() =>
        {
            Console.ReadLine();
            NativeMethods.PostMessageW(control, StopPeer, IntPtr.Zero, IntPtr.Zero);
        });
        Console.WriteLine(control.ToInt64());
        viewer.Run();
        return failure is null ? 0 : 1;

        void Handle(uint message)
        {
            switch (message)
            {
                case CheckLoaded:
                    bool loaded = ((ViewportPaneWindow?)Field("_mainPane").GetValue(viewer))?.Reader is not null ||
                        (saved is not null && FindDialog(Viewer()) != IntPtr.Zero);
                    Console.WriteLine(loaded ? "loaded" : "loading");
                    if (loaded)
                    {
                        Console.WriteLine(Viewer().ToInt64());
                    }
                    return;
                case PressCloseAll:
                    IntPtr target = editor is null ? Viewer() : PatternEdit();
                    AssertEqual("Ctrl+Shift+W handled", viewer.TryHandleViewerKeyDown(new NativeMethods.MSG
                    {
                        hwnd = target, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(NativeMethods.VK_W)
                    }, control: true, shift: true, alt: false), true);
                    break;
                case OpenDraft:
                    editor = new HighlightRuleManagerWindow([new HighlightRule { Pattern = "saved" }]);
                    // The editor's own loop acknowledges the command.
                    NativeMethods.PostMessageW(control, DraftOpened, IntPtr.Zero, IntPtr.Zero);
                    editor.ShowModal(Viewer(), closeShortcut);
                    editor = null;
                    return;
                case DraftOpened:
                    NativeMethods.SetWindowTextW(PatternEdit(), "draft");
                    break;
                case RevertDraft:
                    AssertEqual("refusal keeps the draft", ReadWindowText(PatternEdit()), "draft");
                    NativeMethods.SetWindowTextW(PatternEdit(), "saved");
                    break;
                case OpenExport:
                    typeof(ViewerWindow).GetMethod("ExportCurrentOutput", Instance)!.Invoke(viewer, [Viewer()]);
                    AssertEqual("export open", Field("_exportWindow").GetValue(viewer) is not null, true);
                    break;
                case CloseExport:
                    NativeMethods.SendMessageW(AuxiliaryWindowRegistry.GetOpenWindowsSnapshot().Single(),
                        NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    AssertEqual("export closed", Field("_exportWindow").GetValue(viewer) is null, true);
                    break;
                case JoinSession:
                    // The state of a window restored from the session or opened with --session.
                    Field("_documentSessionStore").SetValue(viewer, new DocumentSessionStore(session));
                    break;
                case HoldFailedOpen:
                    // The state left by a read that failed while the viewer was reserved.
                    Field("_deferredRestoreResult").SetValue(viewer, new OpenWorkerResult
                    {
                        RequestId = (long)Field("_latestOpenRequestId").GetValue(viewer)!, Message = "held failure"
                    });
                    break;
                case CheckKeptOpen:
                    AssertEqual("viewer enabled", NativeMethods.IsWindowEnabled(Viewer()), true);
                    AssertEqual("viewer no longer closing", Field("_closeAllGroup").GetValue(viewer) is null, true);
                    AssertEqual("viewer outside the session batch", Field("_documentSessionStore").GetValue(viewer) is null, true);
                    break;
                case StopPeer:
                    NativeMethods.DestroyWindow(Viewer());
                    return;
            }

            Console.WriteLine("ok");
        }

        IntPtr PatternEdit() => (IntPtr)typeof(HighlightRuleManagerWindow).GetField("_patternEdit", Instance)!.GetValue(editor)!;
        IntPtr Viewer() => (IntPtr)Field("_hwnd").GetValue(viewer)!;
        FieldInfo Field(string name) => typeof(ViewerWindow).GetField(name, Instance)!;
    }
}
