using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private static readonly NativeMethods.WindowProc CoordinationHostProc = NativeMethods.DefWindowProcW;

    private static void RunCoordinationTests(string tempRoot)
    {
        Run("Close All account isolation", RunCoordinationIsolation);
        Run("Close All participant access", RunCoordinationAccess);
        Run("Close All transport and coordinator lifetime", RunCoordinationTransport);
        Run("Close All reservations in multiple viewers", RunCoordinationWindows);
        Run("Close All shortcut", () => RunCloseAllShortcut(tempRoot));
    }

    private static void RunCoordinationIsolation()
    {
        var current = CloseAllCoordination.Scope;
        var other = new CoordinationScope(current.SessionId, "S-1-0-0");
        AssertEqual("distinct accounts use separate mutexes", current.MutexName != other.MutexName, true);
        AssertEqual("distinct accounts use separate pipes", current.PipeName(1) != other.PipeName(1), true);

        // Same executable, session and PID: only the account used to register the window differs.
        IntPtr foreign = CreateCoordinationHost(scope: other);
        try
        {
            AssertEqual("discovery ignores a viewer registered for another account",
                CloseAllCoordination.FindParticipants().Contains(Environment.ProcessId), false);
        }
        finally
        {
            NativeMethods.DestroyWindow(foreign);
        }
    }

    private static void RunCoordinationAccess()
    {
        using (var ended = StartCoordinationProcess("--coordination-window"))
        {
            ended.StandardInput.Close();
            AssertEqual("participant ended", ended.WaitForExit(10000), true);
            AssertEqual("ended process is not a participant", CloseAllCoordination.IsParticipant(ended.Id), false);
        }

        // Windows protects this process even from administrators, without needing a UAC prompt.
        Process[] system = Process.GetProcessesByName("csrss");
        int? restricted = system.FirstOrDefault(process => process.SessionId == CloseAllCoordination.Scope.SessionId)?.Id;
        Array.ForEach(system, process => process.Dispose());
        if (restricted is not int id)
        {
            // Isolated environments can hide it, and no other process is sure to be protected.
            Console.WriteLine("Skipped inaccessible process check: csrss is not visible in this session.");
            return;
        }

        AssertRefused("inaccessible process", () => CloseAllCoordination.IsParticipant(id));
    }

    private static void CheckInaccessiblePipe()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        // Match objects created by a process whose permissions exclude this one.
        var security = new PipeSecurity();
        using (var identity = WindowsIdentity.GetCurrent())
        {
            security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Deny));
        }

        using (var mutex = new Mutex(false, CloseAllCoordination.Scope.MutexName))
        {
            // An empty access list denies everyone.
            var descriptor = new RawSecurityDescriptor("D:");
            var bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            AssertEqual("restrict mutex access", SetKernelObjectSecurity(mutex.SafeWaitHandle, 4, bytes), true);
            AssertRefused("inaccessible mutex", () => CloseAllCoordination.RunAsync(
                _ => throw new Exception("Ran without the coordination mutex.")).GetAwaiter().GetResult());
        }

        using var pipe = NamedPipeServerStreamAcl.Create(CloseAllCoordination.Scope.PipeName(Environment.ProcessId),
            PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
        AssertRefused("inaccessible pipe", () => CloseAllCoordination.RunAsync(
            _ => throw new Exception("Reserved an inaccessible viewer.")).GetAwaiter().GetResult());
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKernelObjectSecurity(Microsoft.Win32.SafeHandles.SafeWaitHandle handle, uint information, byte[] descriptor);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, uint message, IntPtr wParam, System.Text.StringBuilder text);

    private static void AssertRefused(string name, Action action)
    {
        try
        {
            action();
        }
        catch (InvalidOperationException ex) when (ex.InnerException is not null)
        {
            AssertEqual(name + " explains the refusal", ex.Message.Contains("different permissions"), true);
            return;
        }

        throw new Exception(name + " was not refused.");
    }

    private static IntPtr CreateCoordinationHost(NativeMethods.WindowProc? proc = null, IntPtr data = default,
        CoordinationScope? scope = null)
    {
        string className = (scope ?? CloseAllCoordination.Scope).ViewerClassName;
        var wc = new NativeMethods.WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            lpfnWndProc = proc ?? CoordinationHostProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            lpszClassName = className
        };
        AssertEqual("register coordination test host", NativeMethods.RegisterClassExW(ref wc) != 0, true);
        IntPtr host = NativeMethods.CreateWindowExW(0, className, "", NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 700, 520, IntPtr.Zero, IntPtr.Zero, wc.hInstance, data);
        AssertEqual("create coordination host", host != IntPtr.Zero, true);
        return host;
    }

    private static Process StartCoordinationProcess(params string[] arguments) =>
        Process.Start(new ProcessStartInfo(Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true
        })!;

    private static void RunCoordinationTransport()
    {
        IntPtr host = CreateCoordinationHost();
        CheckInaccessiblePipe();
        using var stop = new CancellationTokenSource();
        using var held = new ManualResetEventSlim();
        using var released = new ManualResetEventSlim();
        bool refuse = false;
        bool fail = false;
        var finished = ReservationCommand.Reserve;
        var operation = Guid.Empty;
        Task listener = CloseAllCoordination.ListenAsync((command, id, token) =>
        {
            bool reserve = command == ReservationCommand.Reserve;
            token.ThrowIfCancellationRequested();
            if (Volatile.Read(ref fail))
            {
                throw new NotSupportedException("test");
            }

            if (reserve && Volatile.Read(ref refuse))
            {
                return Task.FromResult(ReservationReply.Busy);
            }

            if (reserve)
            {
                held.Set();
            }
            else
            {
                finished = command;
                operation = id;
                held.Reset();
                released.Set();
            }
            return Task.FromResult(ReservationReply.Accepted);
        }, stop.Token);

        try
        {
            static void Coordinate(Action action, CancellationToken token = default, bool close = false) =>
                CloseAllCoordination.RunAsync(_ => action(), token, close).GetAwaiter().GetResult();

            AssertEqual("discover one document per process", CloseAllCoordination.FindParticipants().Single(), Environment.ProcessId);
            Coordinate(() =>
            {
                AssertEqual("reservation acknowledged before callback", held.IsSet, true);
                AssertThrows<InvalidOperationException>("a second coordinator is refused", () => Coordinate(Unexpected));
            });
            AssertEqual("normal return waits for release", held.IsSet, false);
            AssertEqual("a plain reservation never closes", finished, ReservationCommand.Release);

            Coordinate(() => { }, close: true);
            AssertEqual("closing reaches the reserved viewer", finished, ReservationCommand.Close);
            Guid firstOperation = operation;
            Coordinate(() => { }, close: true);
            AssertEqual("each close has its own identity",
                firstOperation != Guid.Empty && operation != Guid.Empty && operation != firstOperation, true);
            AssertThrows<IOException>("failure before the decision", () => Coordinate(() => throw new IOException("test"), close: true));
            AssertEqual("a failure before the decision only releases", finished, ReservationCommand.Release);

            Volatile.Write(ref refuse, true);
            AssertThrows<InvalidOperationException>("a refusal aborts coordination", () => Coordinate(Unexpected));
            Volatile.Write(ref refuse, false);
            AssertThrows<IOException>("callback failure", () => Coordinate(() => throw new IOException("test")));
            AssertEqual("callback failure releases the document", held.IsSet, false);

            using var cancel = new CancellationTokenSource();
            AssertThrows<OperationCanceledException>("operation cancelled", () => Coordinate(cancel.Cancel, cancel.Token));
            AssertEqual("cancelling still waits for release", held.IsSet, false);

            released.Reset();
            using var peer = StartCoordinationProcess("--disconnect-coordinator");
            AssertEqual("coordinator process ended", peer.WaitForExit(10000), true);
            AssertEqual("coordinator reached the reserved callback", peer.ExitCode, 0);
            AssertEqual("disconnect releases the document", released.Wait(5000), true);
            Coordinate(() => AssertEqual("new coordinator after disconnect", held.IsSet, true));

            Volatile.Write(ref fail, true);
            AssertThrows<IOException>("an unexpected listener error aborts coordination", () => Coordinate(Unexpected));
            AssertEqual("an unexpected error ends the listener without a fault", listener.Wait(5000), true);
        }
        finally
        {
            stop.Cancel();
            NativeMethods.DestroyWindow(host);
            AssertEqual("listener stops with the window", listener.Wait(5000), true);
        }

        static void Unexpected() => throw new Exception("Coordination continued without an exclusive reservation.");
    }

    private const uint CheckReserved = NativeMethods.WM_APP + 150;
    private const uint CheckReleased = CheckReserved + 1;
    private const uint StartPicker = CheckReserved + 2;
    private const uint EndPicker = CheckReserved + 3;
    private const uint FinishPeer = CheckReserved + 4;
    private const uint CheckFocusOnRelease = CheckReserved + 5;
    private const uint HoldRequest = CheckReserved + 6;
    private const uint ResumeRequest = CheckReserved + 7;
    private const uint StartDividerDrag = CheckReserved + 8;
    private const uint EndDividerDrag = CheckReserved + 9;
    private const uint OpenNativeDialog = CheckReserved + 10;
    private const uint CloseNativeDialog = CheckReserved + 11;
    private const uint FocusHost = CheckReserved + 12;
    private const uint FailDeferredOpen = CheckReserved + 13;
    private const uint LeaveHost = CheckReserved + 14;
    private const uint LeaveHostControl = CheckReserved + 15;
    private const uint ReportFailures = CheckReserved + 16;
    private const uint ResumeHeldNotice = CheckReserved + 17;
    private const uint FreePipe = CheckReserved + 18;
    private const uint OpenEditor = CheckReserved + 19;
    private const uint EditorOpened = CheckReserved + 20;
    private const uint IgnoreEditorKeys = CheckReserved + 21;
    private const uint CloseEditorWithKeys = CheckReserved + 22;
    private const uint CheckEditorOpen = CheckReserved + 23;
    private const uint ReturnToHost = CheckReserved + 24;
    private const uint ChangeDraft = CheckReserved + 25;
    private const uint UndoDraft = CheckReserved + 26;
    private const uint OpenPrompt = CheckReserved + 27;

    private static void RunCoordinationWindows()
    {
        // A failed startup may never deliver an HWND to the parent.
        using (var early = StartCoordinationProcess("--coordination-window"))
        {
            early.StandardInput.Close();
            AssertEqual("peer exits even before the parent reads its HWND", early.WaitForExit(10000), true);
            AssertEqual("early peer stopped normally", early.ExitCode, 0);
        }

        var hosts = new System.Collections.Generic.Dictionary<int, IntPtr>();
        // Run alone so that no other viewer can take activation during the focus checks.
        foreach (var (mode, focus) in new[]
        {
            ("--coordination-window", FocusHost), ("--coordination-file-window", FocusHost),
            ("--coordination-window", LeaveHost), ("--coordination-file-window", LeaveHost),
            ("--coordination-window", LeaveHostControl), ("--coordination-window", ReturnToHost)
        })
        {
            using var loading = StartCoordinationProcess(mode);
            using (loading.StandardInput)
            {
                hosts.Add(loading.Id, new IntPtr(long.Parse(Reply(loading))));
                Command(loading, focus);
                CloseAllCoordination.RunAsync(_ => Command(loading, CheckReserved)).GetAwaiter().GetResult();
                Command(loading, CheckReleased);
            }

            AssertEqual("loading viewer exited", loading.WaitForExit(5000), true);
            AssertEqual("loading viewer completed all checks", loading.ExitCode, 0);
            hosts.Clear();
        }

        using (var failing = StartCoordinationProcess("--coordination-window"))
        {
            try
            {
                IntPtr failingHost = new(long.Parse(Reply(failing)));
                hosts.Add(failing.Id, failingHost);
                CloseAllCoordination.RunAsync(_ =>
                {
                    Command(failing, CheckReserved);
                    Command(failing, FailDeferredOpen);
                }).GetAwaiter().GetResult();

                IntPtr error = IntPtr.Zero;
                AssertEqual("opening error shown after release", SpinWait.SpinUntil(
                    () => (error = FindDialog(failingHost)) != IntPtr.Zero, TimeSpan.FromSeconds(5)), true);
                // A viewer still waiting to acknowledge its release would time out instead of refusing.
                AssertThrows<InvalidOperationException>("release acknowledged while the error is open", () =>
                    CloseAllCoordination.RunAsync(_ => throw new Exception("Reserved a viewer with an open error.")).GetAwaiter().GetResult());
                AssertEqual("opening error remains open", NativeMethods.IsWindow(error), true);
                NativeMethods.PostMessageW(error, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                AssertEqual("opening error closed", SpinWait.SpinUntil(
                    () => !NativeMethods.IsWindow(error), TimeSpan.FromSeconds(5)), true);
                CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
                failing.StandardInput.Close();
                AssertEqual("failing viewer exited", failing.WaitForExit(5000), true);
                AssertEqual("failing viewer completed all checks", failing.ExitCode, 0);
            }
            finally
            {
                // The modal error ignores EOF, so a failed check must not leave it on screen.
                if (!failing.HasExited)
                {
                    failing.Kill();
                }
            }

            hosts.Clear();
        }

        using (var blocked = StartCoordinationProcess("--coordination-blocked-window"))
        {
            using (blocked.StandardInput)
            {
                hosts.Add(blocked.Id, new IntPtr(long.Parse(Reply(blocked))));
                AssertThrows<TimeoutException>("an unavailable pipe aborts coordination", () =>
                    CloseAllCoordination.RunAsync(_ => throw new Exception("Reserved a viewer without a pipe.")).GetAwaiter().GetResult());
                Command(blocked, FreePipe);
                CloseAllCoordination.RunAsync(_ => Command(blocked, CheckReserved)).GetAwaiter().GetResult();
                Command(blocked, CheckReleased);
            }

            AssertEqual("blocked viewer exited", blocked.WaitForExit(5000), true);
            AssertEqual("blocked viewer completed all checks", blocked.ExitCode, 0);
            hosts.Clear();
        }

        using (var one = StartCoordinationProcess("--coordination-window"))
        using (var two = StartCoordinationProcess("--coordination-window"))
        {
            // Reservations follow the process order, so the other viewer is reserved first.
            Process editing = one.Id > two.Id ? one : two;
            Process other = editing == one ? two : one;
            using (one.StandardInput)
            using (two.StandardInput)
            {
                hosts.Add(editing.Id, new IntPtr(long.Parse(Reply(editing))));
                hosts.Add(other.Id, new IntPtr(long.Parse(Reply(other))));
                Command(editing, OpenEditor);
                CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
                Command(editing, ChangeDraft);
                AssertReservationRefused("a draft refuses coordination", "unsaved configuration changes");
                AssertEqual("the viewer reserved first is released", NativeMethods.IsWindowEnabled(hosts[other.Id]), true);
                AssertEqual("the viewer with the draft stays enabled", NativeMethods.IsWindowEnabled(hosts[editing.Id]), true);
                Command(editing, UndoDraft);
                CloseAllCoordination.RunAsync(_ => Command(editing, IgnoreEditorKeys)).GetAwaiter().GetResult();
                Command(editing, CloseEditorWithKeys);
            }

            AssertEqual("editing viewer exited", editing.WaitForExit(5000), true);
            AssertEqual("editing viewer completed all checks", editing.ExitCode, 0);
            AssertEqual("other viewer exited", other.WaitForExit(5000), true);
            AssertEqual("other viewer completed all checks", other.ExitCode, 0);
            hosts.Clear();
        }

        using (var notices = StartCoordinationProcess("--coordination-window"))
        {
            try
            {
                IntPtr host = new(long.Parse(Reply(notices)));
                hosts.Add(notices.Id, host);
                CloseAllCoordination.RunAsync(_ => Command(notices, ReportFailures)).GetAwaiter().GetResult();
                DismissNotice(host, "Failed to open pasted text: paste failure");
                AssertEqual("viewer paused between notices", Reply(notices), "between notices");
                CloseAllCoordination.RunAsync(_ =>
                {
                    Command(notices, ResumeHeldNotice);
                    AssertEqual("a new reservation holds the remaining notices", FindDialog(host), IntPtr.Zero);
                }).GetAwaiter().GetResult();
                DismissNotice(host, "Failed to undo the edit: edit failure");
                DismissNotice(host, "theme failure");
                CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
                AssertEqual("each notice shown once", FindDialog(host), IntPtr.Zero);
                notices.StandardInput.Close();
                AssertEqual("notice viewer exited", notices.WaitForExit(5000), true);
                AssertEqual("notice viewer completed all checks", notices.ExitCode, 0);
            }
            finally
            {
                if (!notices.HasExited)
                {
                    notices.Kill();
                }
            }

            hosts.Clear();
        }

        using var first = StartCoordinationProcess("--coordination-window");
        using var second = StartCoordinationProcess("--coordination-file-window");
        using (first.StandardInput)
        using (second.StandardInput)
        {
            foreach (Process peer in new[] { first, second })
            {
                hosts.Add(peer.Id, new IntPtr(long.Parse(Reply(peer))));
            }

            int[] expected = hosts.Keys.Order().ToArray();
            AssertEqual("only the two viewers participate", CloseAllCoordination.FindParticipants().SequenceEqual(expected), true);
            Command(first, CheckFocusOnRelease);
            CloseAllCoordination.RunAsync(pids =>
            {
                AssertEqual("two reservations acknowledged", pids.SequenceEqual(expected), true);
                Command(first, CheckReserved);
                Command(second, CheckReserved);
            }).GetAwaiter().GetResult();
            Command(first, CheckReleased);
            Command(second, CheckReleased);

            Process last = first.Id > second.Id ? first : second;
            Command(last, StartDividerDrag);
            AssertThrows<InvalidOperationException>("an active divider drag refuses coordination", () =>
                CloseAllCoordination.RunAsync(_ => throw new Exception("Reserved a viewer during a drag.")).GetAwaiter().GetResult());
            Command(first, CheckReleased);
            Command(second, CheckReleased);
            Command(last, EndDividerDrag);
            CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
            Command(last, CheckReleased);

            Command(last, StartPicker);
            AssertThrows<InvalidOperationException>("busy last peer aborts the first reservation", () =>
                CloseAllCoordination.RunAsync(_ => throw new Exception("Reserved a viewer with an open picker.")).GetAwaiter().GetResult());
            Command(last, EndPicker);
            Command(first, CheckReleased);
            Command(second, CheckReleased);

            foreach (uint open in new[] { OpenNativeDialog, OpenPrompt })
            {
                Command(last, open);
                AssertReservationRefused("a dialog behind another window refuses coordination", "cannot be reserved right now");
                Command(first, CheckReleased);
                Command(second, CheckReleased);
                Command(last, CloseNativeDialog);
                CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
                Command(last, CheckReleased);
            }

            Command(last, HoldRequest);
            AssertThrows<TimeoutException>("an unresponsive viewer aborts coordination", () =>
                CloseAllCoordination.RunAsync(_ => throw new Exception("Reserved an unresponsive viewer.")).GetAwaiter().GetResult());
            Command(first.Id < second.Id ? first : second, CheckReleased);
            Command(last, ResumeRequest);
            CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
            Command(last, CheckReleased);

            using var coordinator = StartCoordinationProcess("--disconnect-coordinator");
            AssertEqual("coordinator finished with both viewers reserved", coordinator.WaitForExit(10000), true);
            AssertEqual("coordinator reached the callback", coordinator.ExitCode, 0);
            foreach (Process peer in new[] { first, second })
            {
                AssertEqual("viewer recovers after the pipe is closed", SpinWait.SpinUntil(
                    () => NativeMethods.IsWindowEnabled(hosts[peer.Id]), TimeSpan.FromSeconds(5)), true);
                Command(peer, CheckReleased);
            }
        }

        foreach (Process peer in new[] { first, second })
        {
            AssertEqual("window peer exited", peer.WaitForExit(5000), true);
            AssertEqual("window peer completed all checks", peer.ExitCode, 0);
        }

        static void AssertReservationRefused(string name, string reason)
        {
            string message = "accepted";
            try
            {
                CloseAllCoordination.RunAsync(_ => { }).GetAwaiter().GetResult();
            }
            catch (InvalidOperationException ex)
            {
                message = ex.Message;
            }

            AssertEqual($"{name}: {message}", message.Contains(reason, StringComparison.Ordinal), true);
        }

        void Command(Process peer, uint command)
        {
            AssertEqual("post to viewer", NativeMethods.PostMessageW(hosts[peer.Id], command, IntPtr.Zero, IntPtr.Zero), true);
            AssertEqual($"viewer {peer.Id} command {command}", Reply(peer), "ok");
        }
    }

    private static string Reply(Process peer) => peer.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10))
        .GetAwaiter().GetResult() ?? throw new InvalidOperationException("Window peer exited before replying.");

    private static IntPtr FindDialog(IntPtr viewer, bool visible = true, string className = "#32770")
    {
        uint thread = NativeMethods.GetWindowThreadProcessId(viewer, out _);
        var name = new char[64];
        IntPtr dialog = IntPtr.Zero;
        NativeMethods.EnumThreadWindows(thread, (hwnd, _) =>
        {
            int length = NativeMethods.GetClassNameW(hwnd, name, name.Length);
            if (name.AsSpan(0, length).SequenceEqual(className) && (!visible || NativeMethods.IsWindowVisible(hwnd)))
            {
                dialog = hwnd;
            }

            return dialog == IntPtr.Zero;
        }, IntPtr.Zero);
        return dialog;
    }

    private static void DismissNotice(IntPtr viewer, string message)
    {
        IntPtr notice = IntPtr.Zero;
        AssertEqual("notice shown: " + message, SpinWait.SpinUntil(
            () => (notice = FindDialog(viewer)) != IntPtr.Zero, TimeSpan.FromSeconds(5)), true);
        AssertEqual("notice belongs to the viewer", NativeMethods.GetWindow(notice, NativeMethods.GW_OWNER), viewer);

        const int MessageTextId = 0xFFFF;
        var text = new System.Text.StringBuilder(512);
        SendMessageW(NativeMethods.GetDlgItem(notice, MessageTextId), 0x000D /* WM_GETTEXT */, new IntPtr(text.Capacity), text);
        AssertEqual("notice order", text.ToString().StartsWith(message, StringComparison.Ordinal), true);
        NativeMethods.PostMessageW(notice, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        AssertEqual("notice closed", SpinWait.SpinUntil(
            () => !NativeMethods.IsWindow(notice), TimeSpan.FromSeconds(5)), true);
    }

    private static int RunCoordinationWindow(string tempRoot, bool useFile, bool blockPipe = false)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        AppTheme.Initialize(ThemeSettingsStore.DefaultDefinition);
        var source = useFile
            ? LogContentSource.FromFile(WriteLog(tempRoot, "reserved.log", "initial"))
            : LogContentSource.FromMemory("Untitled", []);
        var viewer = new ViewerWindow(source, ThemeSettingsStore.DefaultThemeName,
            parserRulesPath: Path.Combine(tempRoot, "parsers.json"));
        var handle = GCHandle.Alloc(viewer);
        var proc = (NativeMethods.WindowProc)typeof(ViewerWindow).GetField("s_wndProc",
            BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        // Use the real viewer procedure, but never write the user's window state.
        Field("_windowStateSaved").SetValue(viewer, true);
        IntPtr host = CreateCoordinationHost(proc, GCHandle.ToIntPtr(handle));
        using var detached = new DetachedFilterWindow(viewer, host, 1, 1);
        detached.Show(activate: false, deferShow: true);
        IntPtr editor = CreatePopup(host);
        IntPtr nested = CreatePopup(editor);
        IntPtr disabled = CreatePopup(host);
        NativeMethods.EnableWindow(disabled, false);
        IntPtr edit = NativeMethods.CreateWindowExW(0, "EDIT", "draft", NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE,
            0, 0, 100, 20, nested, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        bool checkFocus = false;
        uint hostFocus = 0;
        bool hold = false;
        int noticeMessages = -1;
        IntPtr dialog = IntPtr.Zero;
        NativeMethods.MSG held = default;
        IntPtr[] enabled = [host, detached.Hwnd, editor, nested];
        NativeMethods.SendMessageW(host, NativeMethods.WM_APP_BEGIN_OPEN, IntPtr.Zero, IntPtr.Zero);
        const uint complete = NativeMethods.WM_APP_OPEN_COMPLETE;
        NativeMethods.MSG pending = default;
        AssertEqual("opening completed before reservation", SpinWait.SpinUntil(
            () => PeekMessageW(out pending, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
        bool ownsInitialPage = true;
        // Only one instance of the pipe can exist, so the viewer cannot create its own.
        using var blocker = blockPipe
            ? new NamedPipeServerStream(CloseAllCoordination.Scope.PipeName(Environment.ProcessId), PipeDirection.InOut, 1)
            : null;
        Invoke("StartCoordinationListener");
        // EOF also arrives if the test runner exits unexpectedly.
        _ = Task.Run(() =>
        {
            Console.ReadLine();
            NativeMethods.PostMessageW(host, FinishPeer, IntPtr.Zero, IntPtr.Zero);
        });
        Console.WriteLine(host.ToInt64());

        try
        {
            while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                switch (msg.message)
                {
                    case CheckFocusOnRelease:
                        checkFocus = true;
                        break;
                    case NativeMethods.WM_APP_COORDINATION when checkFocus:
                        // Only one process has an active editor. Check focus on the UI
                        // thread at dispatch, before another process can be activated.
                        if (Field("_windowReservation").GetValue(viewer) is null)
                        {
                            NativeMethods.ShowWindow(nested, NativeMethods.SW_SHOWNOACTIVATE);
                            NativeMethods.SetActiveWindow(nested);
                            NativeMethods.SetFocus(edit);
                            AssertEqual("active editor before reservation", NativeMethods.GetActiveWindow(), nested);
                            AssertEqual("focus before reservation", NativeMethods.GetFocus(), edit);
                            NativeMethods.DispatchMessageW(ref msg);
                        }
                        else
                        {
                            NativeMethods.DispatchMessageW(ref msg);
                            AssertEqual("focus restored on release", NativeMethods.GetFocus(), edit);
                            checkFocus = false;
                        }
                        continue;
                    case FocusHost:
                    case LeaveHost:
                    case LeaveHostControl:
                    case ReturnToHost:
                        hostFocus = msg.message;
                        break;
                    case NativeMethods.WM_APP_COORDINATION when hostFocus != 0:
                        IntPtr control = (IntPtr)Field("_openButton").GetValue(viewer)!;
                        if (Field("_windowReservation").GetValue(viewer) is null)
                        {
                            // While the first page loads, focus is still on the viewer itself.
                            NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNOACTIVATE);
                            NativeMethods.SetActiveWindow(host);
                            NativeMethods.SetFocus(host);
                            AssertEqual("viewer focused before reservation", NativeMethods.GetFocus(), host);
                            if (hostFocus is LeaveHostControl or ReturnToHost)
                            {
                                NativeMethods.SetFocus(control);
                                AssertEqual("control focused before leaving", NativeMethods.GetFocus(), control);
                            }
                            if (hostFocus != FocusHost)
                            {
                                // Only a visible window can become active again on release.
                                NativeMethods.ShowWindow(editor, NativeMethods.SW_SHOWNOACTIVATE);
                                NativeMethods.SetActiveWindow(editor);
                                AssertEqual("viewer inactive before reservation", NativeMethods.GetActiveWindow(), editor);
                            }
                            NativeMethods.DispatchMessageW(ref msg);
                        }
                        else if (hostFocus == ReturnToHost)
                        {
                            // The disabled viewer cannot restore its control when activated.
                            NativeMethods.SetActiveWindow(host);
                            DispatchNext(NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS);
                            AssertEqual("control not focused while reserved", NativeMethods.GetFocus() != control, true);
                            NativeMethods.DispatchMessageW(ref msg);
                            AssertEqual("release keeps the newly activated viewer", NativeMethods.GetActiveWindow(), host);
                            DispatchNext(NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS);
                            AssertEqual("control focused after release", NativeMethods.GetFocus(), control);
                            DispatchNext(NativeMethods.WM_APP_RESERVATION_RELEASED);
                            AssertEqual("deferred opening keeps the control focused", NativeMethods.GetFocus(), control);
                            hostFocus = 0;
                        }
                        else
                        {
                            NativeMethods.DispatchMessageW(ref msg);
                            if (hostFocus == FocusHost)
                            {
                                AssertEqual("viewer focus restored on release", NativeMethods.GetFocus(), host);
                            }
                            else
                            {
                                // A viewer behind another application has no focused window.
                                NativeMethods.SetFocus(IntPtr.Zero);
                            }
                            DispatchNext(NativeMethods.WM_APP_RESERVATION_RELEASED);
                            if (useFile)
                            {
                                DispatchNext(complete);
                            }
                            if (hostFocus != FocusHost)
                            {
                                AssertEqual("background opening does not take focus", NativeMethods.GetFocus(), IntPtr.Zero);
                                NativeMethods.SetActiveWindow(host);
                                DispatchNext(NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS);
                            }
                            AssertEqual("expected control focused after the deferred opening", NativeMethods.GetFocus(),
                                hostFocus == LeaveHostControl
                                    ? control
                                    : ((ViewportPaneWindow)Field("_mainPane").GetValue(viewer)!).Hwnd);
                            hostFocus = 0;
                        }
                        continue;
                    case CheckReserved:
                        foreach (IntPtr window in enabled)
                        {
                            AssertEqual("participant disabled", NativeMethods.IsWindowEnabled(window), false);
                            NativeMethods.SendMessageW(window, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                            AssertEqual("close ignored while reserved", NativeMethods.IsWindow(window), true);
                        }
                        ownsInitialPage = false;
                        NativeMethods.DispatchMessageW(ref pending);
                        AssertEqual("opening cannot change windows during reservation", Reader() is null, true);
                        if (source.FilePath is string log)
                        {
                            File.AppendAllText(log, "\r\nappended");
                        }
                        break;
                    case CheckReleased:
                        foreach (IntPtr window in enabled)
                        {
                            AssertEqual("participant enabled", NativeMethods.IsWindowEnabled(window), true);
                        }
                        AssertEqual("previously disabled window stays disabled", NativeMethods.IsWindowEnabled(disabled), false);
                        if (useFile)
                        {
                            if (Reader() is null)
                            {
                                AssertEqual("deferred file check completed", SpinWait.SpinUntil(
                                    () => PeekMessageW(out pending, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
                                NativeMethods.DispatchMessageW(ref pending);
                            }
                            AssertEqual("deferred explicit file includes new content", Reader()!.CurrentRows.Last(), "appended");
                        }
                        AssertEqual("opening applied on release", Reader() is not null, true);
                        AssertEqual("focus check completed", checkFocus || hostFocus != 0, false);
                        break;
                    case StartPicker:
                        Invoke("PauseDocumentRestore");
                        break;
                    case EndPicker:
                        Invoke("EndRestorePause", false);
                        break;
                    case StartDividerDrag:
                        Invoke("RestoreFileSessionLayout", new SavedFileSession
                        {
                            ManualFilters = [new SavedFilterLevel { Query = "initial" }],
                            SearchAreaRatio = 0.5
                        });
                        Invoke("BeginSearchResultsResize", 0, 200, host);
                        AssertEqual("divider owns the mouse", NativeMethods.GetCapture(), host);
                        break;
                    case EndDividerDrag:
                        AssertEqual("refusal preserves mouse capture", NativeMethods.GetCapture(), host);
                        NativeMethods.SendMessageW(host, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, IntPtr.Zero);
                        AssertEqual("mouse released after drag", NativeMethods.GetCapture(), IntPtr.Zero);
                        NativeMethods.SendMessageW(host, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, new IntPtr(300 << 16));
                        AssertEqual("moving after release leaves the divider in place", (double?)Field("_customSearchAreaRatio").GetValue(viewer), 0.5);
                        break;
                    case FailDeferredOpen:
                        var failed = (OpenWorkerResult)Field("_deferredRestoreResult").GetValue(viewer)!;
                        failed.Success = false;
                        failed.Message = "test failure";
                        break;
                    case OpenNativeDialog:
                    case OpenPrompt:
                        // Same window class and owner as a MessageBox opened by a Detached window.
                        dialog = NativeMethods.CreateWindowExW(0, "#32770", "", NativeMethods.WS_POPUP | NativeMethods.WS_VISIBLE,
                            -10000, -10000, 200, 50, detached.Hwnd, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
                        AssertEqual("create native dialog", dialog != IntPtr.Zero, true);
                        if (msg.message == OpenPrompt)
                        {
                            // LogBlade's own prompts also join the registry while they wait for an answer.
                            AuxiliaryWindowRegistry.RegisterConfigurationWindow(dialog, static () => false);
                        }
                        NativeMethods.SetActiveWindow(dialog);
                        AssertEqual("native dialog was active", NativeMethods.GetActiveWindow(), dialog);
                        // Another auxiliary window becomes the last active popup.
                        NativeMethods.SetActiveWindow(editor);
                        AssertEqual("auxiliary window covers the dialog", NativeMethods.GetLastActivePopup(host), editor);
                        break;
                    case CloseNativeDialog:
                        AssertEqual("refusal keeps the dialog open", NativeMethods.IsWindow(dialog), true);
                        NativeMethods.DestroyWindow(dialog);
                        break;
                    case ReportFailures:
                        AssertEqual("viewer reserved before the failures", Field("_windowReservation").GetValue(viewer) is not null, true);
                        noticeMessages = 0;
                        var paste = GCHandle.Alloc(new PastedTextLaunchResult(false, false, 0, "test", "paste failure"));
                        NativeMethods.SendMessageW(host, NativeMethods.WM_APP_PASTE_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(paste));
                        Invoke("ReportMemoryEditFailure", MemoryEditKind.Undo, host, new IOException("edit failure"));
                        Invoke("RejectThemeChange", "test", "theme failure");
                        break;
                    case NativeMethods.WM_APP_RESERVATION_RELEASED when noticeMessages >= 0:
                        if (++noticeMessages == 2)
                        {
                            // The first notice has closed and the next one has not opened yet.
                            held = msg;
                            Console.WriteLine("between notices");
                        }
                        else
                        {
                            NativeMethods.DispatchMessageW(ref msg);
                        }
                        continue;
                    case ResumeHeldNotice:
                        NativeMethods.DispatchMessageW(ref held);
                        break;
                    case OpenEditor:
                        // The editor runs its own message loop. Its callback receives the next commands.
                        var manager = new HighlightRuleManagerWindow([new HighlightRule { Pattern = "saved" }]);
                        NativeMethods.PostMessageW(host, EditorOpened, IntPtr.Zero, IntPtr.Zero);
                        manager.ShowModal(host, message => HandleEditorCommand(manager, message));
                        break;
                    case CheckEditorOpen:
                        throw new InvalidOperationException("The editor closed during the reservation.");
                    case FreePipe:
                        blocker!.Dispose();
                        break;
                    case HoldRequest:
                        hold = true;
                        break;
                    case NativeMethods.WM_APP_COORDINATION when hold:
                        held = msg;
                        continue;
                    case ResumeRequest:
                        hold = false;
                        AssertEqual("a coordination request reached the stalled viewer", held.message, (uint)NativeMethods.WM_APP_COORDINATION);
                        NativeMethods.DispatchMessageW(ref held);
                        break;
                    case FinishPeer:
                        return 0;
                    default:
                        NativeMethods.DispatchMessageW(ref msg);
                        continue;
                }
                Console.WriteLine("ok");
            }
            return 1;
        }
        finally
        {
            if (ownsInitialPage)
            {
                GCHandle page = GCHandle.FromIntPtr(pending.lParam);
                ((OpenWorkerResult)page.Target!).Discard();
                page.Free();
            }

            detached.CloseWithoutRemoving();
            AuxiliaryWindowRegistry.CloseAll();
            NativeMethods.DestroyWindow(host);
            handle.Free();
            AppTheme.Dispose();
        }

        bool HandleEditorCommand(HighlightRuleManagerWindow manager, NativeMethods.MSG message)
        {
            var window = (IntPtr)typeof(HighlightRuleManagerWindow).GetField("_hwnd", Instance)!.GetValue(manager)!;
            switch (message.message)
            {
                case EditorOpened:
                case CheckEditorOpen:
                    Console.WriteLine("ok");
                    return true;
                case ChangeDraft:
                    SetPattern("draft");
                    Console.WriteLine("ok");
                    return true;
                case UndoDraft:
                    AssertEqual("refusal keeps the editor open", NativeMethods.IsWindowEnabled(window), true);
                    AssertEqual("refusal keeps the draft", ReadWindowText(PatternEdit()), "draft");
                    SetPattern("saved");
                    Console.WriteLine("ok");
                    return true;
                case IgnoreEditorKeys:
                    AssertEqual("editor disabled while reserved", NativeMethods.IsWindowEnabled(window), false);
                    NativeMethods.PostMessageW(window, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
                    NativeMethods.PostMessageW(host, CheckEditorOpen, IntPtr.Zero, IntPtr.Zero);
                    return true;
                case FinishPeer:
                    // The runner stopped early. End this loop so that the outer one can exit.
                    NativeMethods.DestroyWindow(window);
                    NativeMethods.PostMessageW(host, FinishPeer, IntPtr.Zero, IntPtr.Zero);
                    return true;
                case CloseEditorWithKeys:
                    // Closing returns to the outer loop, which acknowledges OpenEditor.
                    NativeMethods.PostMessageW(window, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
                    return true;
                default:
                    return false;
            }

            IntPtr PatternEdit() =>
                (IntPtr)typeof(HighlightRuleManagerWindow).GetField("_patternEdit", Instance)!.GetValue(manager)!;
            void SetPattern(string text) => NativeMethods.SetWindowTextW(PatternEdit(), text);
        }

        void DispatchNext(uint message)
        {
            NativeMethods.MSG next = default;
            AssertEqual($"message {message} received", SpinWait.SpinUntil(
                () => PeekMessageW(out next, host, message, message, 1), TimeSpan.FromSeconds(5)), true);
            NativeMethods.DispatchMessageW(ref next);
        }

        IViewportReader? Reader() => ((ViewportPaneWindow)Field("_mainPane").GetValue(viewer)!).Reader;
        FieldInfo Field(string name) => typeof(ViewerWindow).GetField(name, Instance)!;
        void Invoke(string name, params object[] args) => typeof(ViewerWindow).GetMethod(name, Instance)!.Invoke(viewer, args);

        static IntPtr CreatePopup(IntPtr owner)
        {
            IntPtr popup = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_POPUP,
                -10000, -10000, 200, 50, owner, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
            AssertEqual("create nested editor", popup != IntPtr.Zero, true);
            AuxiliaryWindowRegistry.RegisterConfigurationWindow(popup);
            return popup;
        }
    }
}
