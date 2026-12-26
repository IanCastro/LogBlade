using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static partial class Program
{
    private static void RunRestoredDetachedFilterControls(string tempRoot)
    {
        string logPath = WriteLog(tempRoot, "detached-session.log",
            "event WARN normal\r\nevent WARN verbose\r\nevent info note\r\n");
        string statePath = Path.Combine(tempRoot, "detached-session.json");
        SavedFilterLevel root = new() { Query = "event", UseRegex = false };
        SavedFilterLevel warning = new() { Query = "warn", UseRegex = false, IgnoreCase = true };
        SavedFilterLevel excludeVerbose = new() { Query = "verbose", UseRegex = false, InvertMatch = true };
        SavedFilterLevel info = new() { Query = "^event info" };
        SavedDetachedBranch[] branches =
        [
            Branch(1, 0, warning, root),
            Branch(2, 1, excludeVerbose),
            Branch(3, 0, info)
        ];
        var session = new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            ManualFilters = [root, warning],
            DetachedBranches = branches.Select(branch => branch.ToJson()).ToArray()
        };
        Save(session);

        for (int i = 0; i < 2; i++)
        {
            SavedFileSession loaded = SavedFileSession.FromJson(WindowStateStore.LoadLastOpenedFileState(statePath)!.Value.Session)!;
            SavedFileSession captured = RestoreAndReadControls(loaded, checkPaneCycle: i == 1);
            Save(captured);

            var capturedBranches = captured.GetRestorableBranches(2).ToDictionary(branch => branch.Number);
            using FilteredLogRecordSource matches = LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0,
                [root.Options, capturedBranches[1].Filters![0].Options, capturedBranches[2].Filters![0].Options]);
            AssertEqual("restored nested filters recalculate the expected result", matches.MatchedLineCount, 1L);
        }

        void Save(SavedFileSession snapshot)
        {
            LastOpenedFileState fileState = ViewerWindow.ResolveLastOpenedFileStateToSave(
                null, logPath, currentContentLoadedSuccessfully: true, selectedParser: default, session: snapshot)!.Value;
            WindowStateStore.SavePreservingLastOpenedFileState(statePath, new WindowStateSettings(), fileState);
        }

        SavedFileSession RestoreAndReadControls(SavedFileSession snapshot, bool checkPaneCycle)
        {
            const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(ViewerWindow);
            MethodInfo shortcut = type.GetMethod("TryHandleGlobalShortcut", Instance)!;
            var mainWindowProc = type.GetMethod("WindowProc", BindingFlags.Static | BindingFlags.NonPublic)!
                .CreateDelegate<NativeMethods.WindowProc>();
            var viewer = new ViewerWindow(LogContentSource.FromFile(logPath));
            IntPtr host = NativeMethods.CreateWindowExW(
                0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 1000, 720,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
            AssertEqual("detached session fixture creates a host HWND", host != IntPtr.Zero, true);
            GCHandle handle = GCHandle.Alloc(viewer);
            var originalKeyboardState = new byte[256];
            AssertEqual("fixture reads the thread keyboard state", GetKeyboardState(originalKeyboardState), true);
            var clicks = new List<IntPtr>();
            NativeMethods.SubclassProc hostSubclass = (hwnd, message, wParam, lParam, _, _) =>
            {
                if (message is NativeMethods.WM_ACTIVATE or NativeMethods.WM_ACTIVATEAPP or NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS)
                {
                    return mainWindowProc(hwnd, message, wParam, lParam);
                }

                if (message == NativeMethods.WM_COMMAND &&
                    ((wParam.ToInt64() >> 16) & 0xFFFF) == NativeMethods.BN_CLICKED &&
                    lParam != IntPtr.Zero)
                {
                    clicks.Add(lParam);
                }

                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            };
            try
            {
                var keyboardState = (byte[])originalKeyboardState.Clone();
                keyboardState[NativeMethods.VK_CONTROL] = 0;
                keyboardState[NativeMethods.VK_SHIFT] = 0;
                AssertEqual("fixture starts with unmodified keys", SetKeyboardState(keyboardState), true);
                // Exercise the production controls without running the app's global startup and shutdown.
                NativeMethods.SetWindowLongPtrW(host, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
                type.GetField("_hwnd", Instance)!.SetValue(viewer, host);
                var mainPane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8);
                mainPane.Create(host, NativeMethods.GetModuleHandleW(null));
                type.GetField("_mainPane", Instance)!.SetValue(viewer, mainPane);
                type.GetMethod("RestoreFileSessionLayout", Instance)!.Invoke(viewer, [snapshot]);
                AssertEqual("fixture subclasses the main host", NativeMethods.SetWindowSubclass(host, hostSubclass, 1, 0), true);

                var activeBranches = (IList)type.GetField("_detachedSearchBranches", Instance)!.GetValue(viewer)!;
                AssertEqual("all Detached windows restored", activeBranches.Count, branches.Length);
                object rootBranch = type.GetField("_rootSearchBranch", Instance)!.GetValue(viewer)!;
                NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNOACTIVATE);
                AssertHorizontalFocus(GetFirstLevel(rootBranch), "main Filter");
                AssertHorizontalFocus(GetFirstLevel(activeBranches[0]!), "Detached Filter");
                AssertEnterActivation(GetFirstLevel(rootBranch), "main Filter");
                AssertEnterActivation(GetFirstLevel(activeBranches[0]!), "Detached Filter");
                AssertCtrlTabFocus(rootBranch, "main Filter", mainPane.Hwnd);
                AssertCtrlTabFocus(activeBranches[0]!, "Detached Filter", IntPtr.Zero);

                for (int i = 0; i < branches.Length; i++)
                {
                    object branch = activeBranches[i]!;
                    Type branchType = branch.GetType();
                    AssertEqual("restored Detached number", (int)branchType.GetProperty("Number")!.GetValue(branch)!, branches[i].Number);
                    var window = (DetachedFilterWindow)branchType.GetProperty("Window")!.GetValue(branch)!;
                    var levels = (IList)branchType.GetProperty("Levels")!.GetValue(branch)!;
                    SavedFilterLevel expected = branches[i].Filters![0];
                    object level = levels[0]!;
                    IntPtr edit = GetControl(level, "SearchEdit");
                    AssertEqual("edit belongs to its Detached", NativeMethods.GetParent(edit), window.Hwnd);
                    var text = new StringBuilder(NativeMethods.GetWindowTextLengthW(edit) + 1);
                    NativeMethods.GetWindowTextW(edit, text, text.Capacity);
                    AssertEqual("native Detached edit text", text.ToString(), expected.Query);
                    AssertEqual("native Regex checkbox", IsChecked(level, "RegexCheckbox"), expected.UseRegex);
                    AssertEqual("native Ignore case checkbox", IsChecked(level, "IgnoreCaseCheckbox"), expected.IgnoreCase);
                    AssertEqual("native Invert match checkbox", IsChecked(level, "InvertMatchCheckbox"), expected.InvertMatch);
                }

                var captured = (SavedFileSession)type.GetMethod("CaptureFileSession", Instance)!.Invoke(viewer, [null])!;
                AssertSearchSynchronization(rootBranch, "main");
                AssertSearchSynchronization(activeBranches[0]!, "Detached");
                AssertKeyboardPaneSelection(rootBranch, "main", mainPane);
                AssertKeyboardPaneSelection(activeBranches[0]!, "Detached");
                AssertWindowFocusRestore(mainPane, activeBranches[0]!, activeBranches[1]!);
                AssertFilterClipboardRouting(GetFirstLevel(rootBranch), "main Filter");
                AssertFilterClipboardRouting(GetFirstLevel(activeBranches[0]!), "Detached Filter");
                if (checkPaneCycle)
                {
                    AssertPaneCycleAcrossWindows(rootBranch, activeBranches, mainPane);
                    AssertCloseDocumentShortcut(mainPane.Hwnd, GetControl(GetFirstLevel(activeBranches[0]!), "SearchEdit"));
                    AssertEditorCloseLoops();
                }

                return captured;
            }
            finally
            {
                NativeMethods.RemoveWindowSubclass(host, hostSubclass, 1);
                type.GetMethod("DisposeResources", Instance)!.Invoke(viewer, null);
                NativeMethods.DestroyWindow(host);
                handle.Free();
                SetKeyboardState(originalKeyboardState);
            }

            void AssertFilterClipboardRouting(object level, string label)
            {
                uint clipboardSequence = 1;
                string clipboard = string.Empty;
                using var log = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                    clipboardWriter: static (_, _) => false, getClipboardSequence: () => clipboardSequence);
                log.Create(host, NativeMethods.GetModuleHandleW(null));
                log.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);
                IntPtr edit = GetControl(level, "SearchEdit");
                FieldInfo originalProc = level.GetType().GetField("OriginalSearchEditProc")!;
                var original = (IntPtr)originalProc.GetValue(level)!;
                string originalText = ReadEdit();
                var nativeCommands = new List<uint>();
                NativeMethods.WindowProc simulateNativeClipboard = (hwnd, message, wParam, lParam) =>
                {
                    if (message == NativeMethods.WM_CONTEXTMENU)
                    {
                        nativeCommands.Add(message);
                        return IntPtr.Zero;
                    }

                    if (message is NativeMethods.WM_COPY or NativeMethods.WM_CUT)
                    {
                        nativeCommands.Add(message);
                        NativeMethods.SendMessageW(hwnd, NativeMethods.EM_GETSEL, out int start, out int end);
                        string text = ReadEdit();
                        clipboard = text[start..end];
                        clipboardSequence++;
                        if (message == NativeMethods.WM_CUT)
                        {
                            NativeMethods.SetWindowTextW(hwnd, text.Remove(start, end - start));
                        }

                        return IntPtr.Zero;
                    }

                    return NativeMethods.CallWindowProcW(original, hwnd, message, wParam, lParam);
                };

                var previous = new byte[256];
                AssertEqual(label + " reads keyboard state for copy routing", GetKeyboardState(previous), true);
                var state = (byte[])previous.Clone();
                state[NativeMethods.VK_SHIFT] = state[NativeMethods.VK_MENU] = 0;
                originalProc.SetValue(level, Marshal.GetFunctionPointerForDelegate(simulateNativeClipboard));
                try
                {
                    string content = string.Join("\r\n", Enumerable.Repeat("row", log.VisibleDataLineCount * 3));
                    foreach (int key in new[] { NativeMethods.VK_C, NativeMethods.VK_INSERT, NativeMethods.VK_X })
                    {
                        NativeMethods.SetWindowTextW(edit, "keep drop");
                        NativeMethods.SetFocus(edit);
                        var reader = new ProjectedViewport(new LogRecordSource(MemorySource(content), Encoding.UTF8, 0), wrapLongLines: true);
                        reader.ReadFromPercentage(0d, log.VisibleDataLineCount);
                        log.SetReader(reader, log.VisibleDataLineCount);
                        state[NativeMethods.VK_CONTROL] = 0;
                        AssertEqual(label + " clears Ctrl before paging", SetKeyboardState(state), true);
                        NativeMethods.SendMessageW(log.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_NEXT), IntPtr.Zero);
                        state[NativeMethods.VK_CONTROL] = 0x80;
                        AssertEqual(label + " sets Ctrl for the clipboard shortcut", SetKeyboardState(state), true);
                        NativeMethods.SendMessageW(log.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_C), IntPtr.Zero);
                        ViewportCopyRequest? pending = log.GetPendingCopy();
                        AssertEqual(label + " starts with a pending log copy", pending is not null, true);
                        NativeMethods.SendMessageW(edit, NativeMethods.WM_CONTEXTMENU, edit, new IntPtr(-1));
                        AssertEqual(label + " passes the context menu to the native edit", nativeCommands[^1], (uint)NativeMethods.WM_CONTEXTMENU);
                        AssertEqual(label + " dismissing the menu leaves the original copy valid", log.GetPendingCopy(), pending);

                        bool cut = key == NativeMethods.VK_X;
                        NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(5), new IntPtr(5));
                        if (cut)
                        {
                            AssertEqual(label + " leaves Ctrl+X without a selection native", PressKey(edit, key), false);
                            NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(5), new IntPtr(9));
                            NativeMethods.SendMessageW(edit, NativeMethods.EM_SETREADONLY, new IntPtr(1), IntPtr.Zero);
                            AssertEqual(label + " leaves read-only Ctrl+X native", PressKey(edit, key), false);
                            NativeMethods.SendMessageW(edit, NativeMethods.EM_SETREADONLY, IntPtr.Zero, IntPtr.Zero);
                            AssertEqual(label + " a cut without a write preserves the pending copy", log.GetPendingCopy(), pending);
                        }

                        NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(5), new IntPtr(9));
                        int previousCommands = nativeCommands.Count;
                        AssertEqual(label + " handles the clipboard shortcut", PressKey(edit, key), true);
                        AssertEqual(label + " forwards exactly one native clipboard message", nativeCommands.Count, previousCommands + 1);
                        AssertEqual(label + " forwards the expected message", nativeCommands[^1],
                            cut ? (uint)NativeMethods.WM_CUT : NativeMethods.WM_COPY);
                        AssertEqual(label + " native clipboard operation completes inline", clipboard, "drop");
                        AssertEqual(label + " only cut removes the selected text", ReadEdit(), cut ? "keep " : "keep drop");
                        AssertEqual(label + " the new clipboard version invalidates the old copy", log.GetPendingCopy(), null);
                        AssertEqual(label + " keeps focus in the same edit", NativeMethods.GetFocus(), edit);
                        WaitForDocumentViewport(log);
                        AssertEqual(label + " the clipboard shortcut does not cancel the log page",
                            log.TryGetSelectedRowKeys(out var selected) && selected.Count == 1 ? selected[0].StartOffset : -1,
                            5L * log.VisibleDataLineCount);
                    }
                }
                finally
                {
                    originalProc.SetValue(level, original);
                    NativeMethods.SetWindowTextW(edit, originalText);
                    SetKeyboardState(previous);
                    GC.KeepAlive(simulateNativeClipboard);
                }

                string ReadEdit()
                {
                    var value = new StringBuilder(NativeMethods.GetWindowTextLengthW(edit) + 1);
                    NativeMethods.GetWindowTextW(edit, value, value.Capacity);
                    return value.ToString();
                }
            }

            void AssertHorizontalFocus(object level, string label)
            {
                IntPtr edit = GetControl(level, "SearchEdit");
                IntPtr regex = GetControl(level, "RegexCheckbox");
                bool regexChecked = IsChecked(level, "RegexCheckbox");
                int length = NativeMethods.GetWindowTextLengthW(edit);
                NativeMethods.SetFocus(edit);

                NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(1), new IntPtr(length));
                AssertEqual(label + " keeps selection editing native", PressKey(edit, NativeMethods.VK_RIGHT), false);
                NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(length), new IntPtr(length));
                AssertEqual(label + " holds focus on repeat", PressKey(edit, NativeMethods.VK_RIGHT, repeated: true), false);
                AssertEqual(label + " edit still focused", NativeMethods.GetFocus(), edit);
                AssertEqual(label + " exits edit on fresh press", PressKey(edit, NativeMethods.VK_RIGHT), true);
                AssertEqual(label + " reaches Regex", NativeMethods.GetFocus(), regex);
                AssertEqual(label + " returns to edit", PressKey(regex, NativeMethods.VK_LEFT), true);
                AssertEqual(label + " edit restored focus", NativeMethods.GetFocus(), edit);
                AssertEqual(label + " checkbox state unchanged", IsChecked(level, "RegexCheckbox"), regexChecked);
            }

            void AssertEnterActivation(object level, string label)
            {
                IntPtr edit = GetControl(level, "SearchEdit");
                IntPtr regex = GetControl(level, "RegexCheckbox");
                IntPtr branchButton = GetControl(level, "DetachButton");
                IntPtr hiddenButton = GetControl(level, "MoveUpButton");
                bool wasChecked = IsChecked(level, "RegexCheckbox");

                NativeMethods.SetFocus(edit);
                AssertEqual(label + " leaves Enter in the edit native", PressKey(edit, NativeMethods.VK_RETURN), false);
                AssertEqual(label + " does not activate an unfocused checkbox", PressKey(regex, NativeMethods.VK_RETURN), false);
                NativeMethods.SetFocus(regex);
                AssertEqual(label + " leaves Space native", PressKey(regex, NativeMethods.VK_SPACE), false);
                AssertEqual(label + " handles Enter on the checkbox", PressKey(regex, NativeMethods.VK_RETURN), true);
                AssertEqual(label + " toggles the checkbox", IsChecked(level, "RegexCheckbox"), !wasChecked);
                AssertEqual(label + " sends one checkbox click", clicks.Count(hwnd => hwnd == regex), 1);
                AssertEqual(label + " consumes repeated Enter", PressKey(regex, NativeMethods.VK_RETURN, repeated: true), true);
                AssertEqual(label + " does not repeat the checkbox click", clicks.Count(hwnd => hwnd == regex), 1);
                AssertEqual(label + " handles another press", PressKey(regex, NativeMethods.VK_RETURN), true);
                AssertEqual(label + " restores the original checkbox state", IsChecked(level, "RegexCheckbox"), wasChecked);

                NativeMethods.EnableWindow(regex, false);
                AssertEqual(label + " ignores disabled checkbox", PressKey(regex, NativeMethods.VK_RETURN), false);
                NativeMethods.EnableWindow(regex, true);
                AssertEqual(label + " disabled checkbox received no click", clicks.Count(hwnd => hwnd == regex), 2);
                AssertEqual(label + " ignores hidden Move up", PressKey(hiddenButton, NativeMethods.VK_RETURN), false);

                NativeMethods.SetFocus(branchButton);
                AssertEqual(label + " handles Enter on a push button", PressKey(branchButton, NativeMethods.VK_RETURN), true);
                AssertEqual(label + " sends its native click", clicks.Count(hwnd => hwnd == branchButton), 1);
            }

            void AssertCtrlTabFocus(object branch, string label, IntPtr logPane)
            {
                var levels = (IList)branch.GetType().GetProperty("Levels")!.GetValue(branch)!;
                IntPtr first = GetResultsPane(levels[0]!);
                IntPtr second = GetResultsPane(levels[1]!);
                IntPtr firstEdit = GetControl(levels[0]!, "SearchEdit");
                IntPtr secondEdit = GetControl(levels[1]!, "SearchEdit");
                IntPtr secondCheckbox = GetControl(levels[1]!, "RegexCheckbox");
                IntPtr secondButton = GetControl(levels[1]!, "DetachButton");
                IntPtr emptyEdit = GetControl(levels[2]!, "SearchEdit");
                bool hasLogPane = logPane != IntPtr.Zero;

                var keyboardState = new byte[256];
                AssertEqual("read thread keyboard state", GetKeyboardState(keyboardState), true);
                byte previousControl = keyboardState[NativeMethods.VK_CONTROL];
                byte previousShift = keyboardState[NativeMethods.VK_SHIFT];
                try
                {
                    keyboardState[NativeMethods.VK_CONTROL] |= 0x80;
                    keyboardState[NativeMethods.VK_SHIFT] &= 0x7F;
                    AssertEqual("set thread Ctrl state", SetKeyboardState(keyboardState), true);

                    AssertTab(secondEdit, second, "second edit opens its results");
                    AssertTab(secondCheckbox, second, "checkbox opens its results");
                    AssertTab(secondButton, second, "button opens its results");

                    NativeMethods.ShowWindow(first, NativeMethods.SW_HIDE);
                    AssertTab(firstEdit, second, "first row skips hidden results to focus the next results");
                    NativeMethods.ShowWindow(first, NativeMethods.SW_SHOWNOACTIVATE);
                    NativeMethods.EnableWindow(first, false);
                    AssertTab(firstEdit, second, "first row skips disabled results to focus the next results");
                    NativeMethods.EnableWindow(first, true);

                    if (hasLogPane)
                    {
                        AssertTab(logPane, first, "log cycles to first results");
                    }

                    AssertTab(first, second, "first results cycle to second results");

                    keyboardState[NativeMethods.VK_SHIFT] |= 0x80;
                    AssertEqual("set thread Ctrl+Shift state", SetKeyboardState(keyboardState), true);
                    AssertTab(secondEdit, first, "second edit goes to the previous results");
                    AssertTab(secondCheckbox, first, "checkbox goes to the previous results");
                    AssertTab(secondButton, first, "button goes to the previous results");
                    AssertTab(emptyEdit, second, "empty row goes to the last results");

                    NativeMethods.ShowWindow(second, NativeMethods.SW_HIDE);
                    AssertTab(emptyEdit, first, "empty row skips hidden results");
                    NativeMethods.ShowWindow(second, NativeMethods.SW_SHOWNOACTIVATE);
                    if (hasLogPane)
                    {
                        AssertTab(firstEdit, logPane, "first row goes to the log");
                        NativeMethods.EnableWindow(first, false);
                        AssertTab(secondEdit, logPane, "second row skips disabled results");
                        NativeMethods.EnableWindow(first, true);
                        AssertTab(first, logPane, "first results cycle back to the log");
                    }

                    AssertTab(second, first, "results still cycle backwards");
                }
                finally
                {
                    keyboardState[NativeMethods.VK_CONTROL] = previousControl;
                    keyboardState[NativeMethods.VK_SHIFT] = previousShift;
                    SetKeyboardState(keyboardState);
                }

                void AssertTab(IntPtr from, IntPtr to, string message)
                {
                    NativeMethods.SetFocus(from);
                    AssertEqual($"{label} {message}: initial focus", NativeMethods.GetFocus(), from);
                    AssertEqual($"{label} {message}: handle Ctrl+Tab", PressKey(from, NativeMethods.VK_TAB), true);
                    AssertEqual($"{label} {message}", NativeMethods.GetFocus(), to);
                }

                static IntPtr GetResultsPane(object level) =>
                    ((ViewportPaneWindow)level.GetType().GetField("ResultsPane")!.GetValue(level)!).Hwnd;
            }

            void AssertPaneCycleAcrossWindows(object root, IList detached, ViewportPaneWindow log)
            {
                ViewportPaneWindow firstMainResult = GetResultPane(root, 0);
                ViewportPaneWindow lastMainResult = GetResultPane(root, 1);
                ViewportPaneWindow firstDetachedResult = GetResultPane(detached[0]!, 0);
                ViewportPaneWindow lastDetachedResult = GetResultPane(detached[0]!, 1);
                ViewportPaneWindow nestedResult = GetResultPane(detached[1]!, 0);
                ViewportPaneWindow lastWindowResult = GetResultPane(detached[2]!, 0);
                ViewportPaneWindow[] cycle = [log, firstMainResult, lastMainResult, firstDetachedResult,
                    lastDetachedResult, nestedResult, lastWindowResult];
                IntPtr nestedHost = NativeMethods.GetParent(nestedResult.Hwnd);
                IntPtr lastHost = NativeMethods.GetParent(lastWindowResult.Hwnd);
                IntPtr toolbar = (IntPtr)type.GetField("_pasteButton", Instance)!.GetValue(viewer)!;
                IntPtr firstMainEdit = GetControl(GetFirstLevel(root), "SearchEdit");
                IntPtr lastMainEdit = GetControl(GetLevel(root, 1), "SearchEdit");
                IntPtr emptyMainEdit = GetControl(GetLevel(root, 2), "SearchEdit");
                IntPtr firstDetachedEdit = GetControl(GetFirstLevel(detached[0]!), "SearchEdit");
                IntPtr emptyLastWindowEdit = GetControl(GetLevel(detached[2]!, 1), "SearchEdit");

                LoadResults(nestedResult);
                LoadResults(lastWindowResult);
                var selectCell = typeof(ViewportPaneWindow).GetMethod("SelectSingleGridCell", Instance)!;
                AssertEqual("the nested pane starts with a selected cell", (bool)selectCell.Invoke(nestedResult, [1, 1, false, true])!, true);
                AssertEqual("the nested pane has one selected row", nestedResult.TryGetSelectedRowKeys(out var selected), true);
                SavedViewportState savedView = nestedResult.CaptureSessionView()!;
                var firstRow = ((ISelectableViewportReader)lastWindowResult.Reader!).CurrentRowSelectionKeys[0];
                AssertEqual("the final Detached starts without selection", lastWindowResult.HasSelection, false);

                var previous = new byte[256];
                AssertEqual("read keyboard state for the global pane cycle", GetKeyboardState(previous), true);
                var keyboard = (byte[])previous.Clone();
                keyboard[NativeMethods.VK_CONTROL] = 0x80;
                keyboard[NativeMethods.VK_SHIFT] = keyboard[NativeMethods.VK_MENU] = 0;
                try
                {
                    AssertEqual("set Ctrl for the global pane cycle", SetKeyboardState(keyboard), true);
                    NativeMethods.SetFocus(log.Hwnd);
                    for (int i = 1; i <= cycle.Length; i++)
                    {
                        AssertStep(cycle[i % cycle.Length], "forward cycle " + i);
                    }

                    AssertEqual("keyboard arrival selects the first row in an untouched Detached",
                        lastWindowResult.TryGetSelectedRowKeys(out var fromFirstFocus) && fromFirstFocus.SequenceEqual(new[] { firstRow }), true);
                    AssertFrom(toolbar, log, "forward from the toolbar enters the first main pane");
                    AssertFrom(emptyMainEdit, firstDetachedResult, "the empty main Filter goes to the next window");
                    AssertFrom(emptyLastWindowEdit, log, "the empty Filter in the last Detached wraps to the main window");
                    NativeMethods.ShowWindow(lastMainResult.Hwnd, NativeMethods.SW_HIDE);
                    AssertFrom(lastMainEdit, firstDetachedResult, "the last Filter skips its hidden result and advances to the next window");
                    NativeMethods.ShowWindow(lastMainResult.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);

                    foreach (ViewportPaneWindow pane in cycle.Take(3))
                    {
                        NativeMethods.ShowWindow(pane.Hwnd, NativeMethods.SW_HIDE);
                    }

                    AssertFrom(toolbar, firstDetachedResult, "forward from the toolbar skips the main window when it has no panes");
                    AssertFrom(emptyMainEdit, firstDetachedResult, "forward from a Filter with no local panes still reaches the next window");
                    foreach (ViewportPaneWindow pane in cycle.Take(3))
                    {
                        NativeMethods.ShowWindow(pane.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                    }

                    NativeMethods.SetFocus(log.Hwnd);
                    keyboard[NativeMethods.VK_SHIFT] = 0x80;
                    AssertEqual("set Ctrl+Shift for the global pane cycle", SetKeyboardState(keyboard), true);
                    for (int i = cycle.Length - 1; i >= 0; i--)
                    {
                        AssertStep(cycle[i], "reverse cycle " + i);
                    }

                    AssertFrom(toolbar, lastWindowResult, "reverse from the toolbar enters the last Detached");
                    AssertFrom(firstMainEdit, log, "reverse from the first main Filter prefers the visible log");
                    AssertFrom(firstDetachedEdit, lastMainResult, "reverse from the first Detached Filter enters the previous window");
                    NativeMethods.ShowWindow(log.Hwnd, NativeMethods.SW_HIDE);
                    AssertFrom(firstMainEdit, lastWindowResult, "reverse from the first main Filter crosses windows when the log is hidden");
                    NativeMethods.ShowWindow(log.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);

                    AssertEqual("the nested selection survives focus in both directions",
                        nestedResult.TryGetSelectedRowKeys(out var returned) && returned.SequenceEqual(selected), true);
                    SavedViewportState returnedView = nestedResult.CaptureSessionView()!;
                    AssertEqual("the nested pane keeps its scroll position",
                        (returnedView.TopResult, returnedView.HorizontalOffset), (savedView.TopResult, savedView.HorizontalOffset));

                    keyboard[NativeMethods.VK_SHIFT] = 0;
                    AssertEqual("set Ctrl for edge cases", SetKeyboardState(keyboard), true);
                    NativeMethods.EnableWindow(firstDetachedResult.Hwnd, false);
                    NativeMethods.SetFocus(lastMainResult.Hwnd);
                    AssertStep(lastDetachedResult, "entering a Detached skips its disabled first pane");
                    NativeMethods.EnableWindow(firstDetachedResult.Hwnd, true);

                    NativeMethods.ShowWindow(nestedHost, NativeMethods.SW_SHOWMINIMIZED);
                    AssertEqual("the nested Detached is minimized", NativeMethods.IsIconic(nestedHost), true);
                    NativeMethods.SetFocus(lastDetachedResult.Hwnd);
                    AssertStep(lastWindowResult, "skip a minimized Detached");
                    AssertEqual("Ctrl+Tab does not restore the minimized Detached", NativeMethods.IsIconic(nestedHost), true);

                    NativeMethods.ShowWindow(firstDetachedResult.Hwnd, NativeMethods.SW_HIDE);
                    NativeMethods.ShowWindow(lastDetachedResult.Hwnd, NativeMethods.SW_HIDE);
                    NativeMethods.SetFocus(lastMainResult.Hwnd);
                    AssertStep(lastWindowResult, "skip a window with no visible panes");

                    NativeMethods.ShowWindow(lastHost, NativeMethods.SW_HIDE);
                    NativeMethods.SetFocus(lastMainResult.Hwnd);
                    AssertStep(log, "cycle within the main window when no Detached is eligible");
                    AssertFrom(emptyMainEdit, log, "the last Filter wraps locally when no Detached is eligible");
                    keyboard[NativeMethods.VK_SHIFT] = 0x80;
                    AssertEqual("set Ctrl+Shift for local fallback", SetKeyboardState(keyboard), true);
                    AssertFrom(toolbar, lastMainResult, "reverse from the toolbar wraps locally when no Detached is eligible");
                    NativeMethods.ShowWindow(firstMainResult.Hwnd, NativeMethods.SW_HIDE);
                    NativeMethods.ShowWindow(lastMainResult.Hwnd, NativeMethods.SW_HIDE);
                    keyboard[NativeMethods.VK_SHIFT] = 0;
                    AssertEqual("set Ctrl for the final pane", SetKeyboardState(keyboard), true);
                    NativeMethods.SetFocus(log.Hwnd);
                    AssertStep(log, "keep focus on the only eligible pane");
                    NativeMethods.ShowWindow(log.Hwnd, NativeMethods.SW_HIDE);
                    AssertStays(emptyMainEdit, "forward from a Filter stays put when no pane exists");
                    AssertStays(toolbar, "forward from the toolbar stays put when no pane exists");
                    keyboard[NativeMethods.VK_SHIFT] = 0x80;
                    AssertEqual("set Ctrl+Shift with no panes", SetKeyboardState(keyboard), true);
                    AssertStays(firstMainEdit, "reverse from a Filter stays put when no pane exists");
                    AssertStays(toolbar, "reverse from the toolbar stays put when no pane exists");
                }
                finally
                {
                    NativeMethods.EnableWindow(firstDetachedResult.Hwnd, true);
                    foreach (ViewportPaneWindow pane in cycle)
                    {
                        NativeMethods.ShowWindow(pane.Hwnd, NativeMethods.SW_SHOWNOACTIVATE);
                    }

                    NativeMethods.ShowWindow(nestedHost, NativeMethods.SW_SHOWNORMAL);
                    NativeMethods.ShowWindow(lastHost, NativeMethods.SW_SHOWNOACTIVATE);
                    SetKeyboardState(previous);
                }

                void AssertFrom(IntPtr origin, ViewportPaneWindow expected, string message)
                {
                    NativeMethods.SetFocus(origin);
                    AssertEqual(message + " starts on the control", NativeMethods.GetFocus(), origin);
                    AssertStep(expected, message);
                }

                void AssertStays(IntPtr origin, string message)
                {
                    NativeMethods.SetFocus(origin);
                    AssertEqual(message + " handles Ctrl+Tab", PressKey(origin, NativeMethods.VK_TAB), true);
                    AssertEqual(message, NativeMethods.GetFocus(), origin);
                }

                void AssertStep(ViewportPaneWindow expected, string message)
                {
                    IntPtr expectedHost = NativeMethods.GetParent(expected.Hwnd);
                    AssertEqual(message + " handles Ctrl+Tab", PressKey(NativeMethods.GetFocus(), NativeMethods.VK_TAB), true);
                    DrainRestoreMessages(expectedHost);
                    AssertEqual(message + " activates the target window", NativeMethods.GetActiveWindow(), expectedHost);
                    AssertEqual(message + " focuses the expected pane", NativeMethods.GetFocus(), expected.Hwnd);
                }

                static void LoadResults(ViewportPaneWindow pane)
                {
                    string content = string.Join("\r\n", Enumerable.Range(0, pane.VisibleDataLineCount + 8).Select(i => $"event {i}"));
                    var reader = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(MemorySource(content), Encoding.UTF8, 0,
                        new SearchOptions("event", UseRegex: false, IgnoreCase: false)));
                    reader.ReadFromRowOrdinal(5, pane.VisibleDataLineCount);
                    pane.SetReader(reader, pane.VisibleDataLineCount);
                }
            }

            void AssertEditorCloseLoops()
            {
                const uint SendKey = NativeMethods.WM_APP + 40, Finish = SendKey + 1;
                var close = type.GetMethod("TryHandleDocumentCloseShortcut", Instance)!
                    .CreateDelegate<Func<NativeMethods.MSG, bool>>(viewer);
                Func<IntPtr> editorHandle = null!;
                NativeMethods.SubclassProc driver = (hwnd, message, wParam, lParam, _, _) =>
                {
                    if (message == SendKey)
                    {
                        IntPtr editor = editorHandle();
                        IntPtr control = wParam != IntPtr.Zero ? wParam : NativeMethods.GetNextDlgTabItem(editor, IntPtr.Zero, false);
                        NativeMethods.PostMessageW(control == IntPtr.Zero ? editor : control,
                            NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_W), IntPtr.Zero);
                        // End the modal loop before it dispatches the document's posted WM_CLOSE.
                        NativeMethods.PostMessageW(host, Finish, IntPtr.Zero, editor);
                        return IntPtr.Zero;
                    }

                    if (message == Finish)
                    {
                        NativeMethods.DestroyWindow(lParam);
                        return IntPtr.Zero;
                    }

                    return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                };
                AssertEqual("install editor keyboard driver", NativeMethods.SetWindowSubclass(host, driver, 2, 0), true);
                try
                {
                    Check(new RuleManagerWindow([], null), manager => manager.ShowModal(host, close));
                    Check(new RuleEditorWindow([]), editor => editor.ShowModal(host, close));
                    Check(new ParserStageEditorWindow(), editor => editor.ShowModal(host, close));
                    Check(new HighlightRuleManagerWindow([]), editor => editor.ShowModal(host, close));
                    const string dark = ThemeSettingsStore.DefaultThemeName;
                    Check(new ThemeEditorWindow([dark], dark, ThemeSettingsStore.DefaultDefinition,
                        _ => null, (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => null),
                        editor => editor.ShowModal(host, close));
                    Check(new ParserStageEditorWindow(), editor => editor.ShowModal(host, close), origin: host);
                }
                finally
                {
                    NativeMethods.RemoveWindowSubclass(host, driver, 2);
                }

                void Check<T>(T editor, Action<T> show, IntPtr origin = default)
                {
                    const uint Close = NativeMethods.WM_CLOSE;
                    string name = typeof(T).Name;
                    FieldInfo field = typeof(T).GetField("_hwnd", Instance) ?? throw new MissingFieldException(name, "_hwnd");
                    editorHandle = () => (IntPtr)field.GetValue(editor)!;
                    AssertEqual($"queue Ctrl+W in {name}", NativeMethods.PostMessageW(host, SendKey, origin, IntPtr.Zero), true);
                    WithModifiers(control: true, alt: false, shift: false, () => show(editor));
                    AssertEqual($"{name} forwards Ctrl+W to the document",
                        PeekMessageW(out var request, host, Close, Close, 1) && request.hwnd == host, true);
                }
            }

            void AssertCloseDocumentShortcut(IntPtr mainControl, IntPtr detachedControl)
            {
                IntPtr detachedHost = NativeMethods.GetParent(detachedControl);
                IntPtr auxiliary = CreateWindow(host);
                IntPtr manager = CreateWindow(host);
                IntPtr editor = CreateWindow(manager);
                IntPtr stage = CreateWindow(editor);
                IntPtr otherDocument = CreateWindow(IntPtr.Zero);
                IntPtr otherManager = CreateWindow(otherDocument);
                IntPtr edit = NativeMethods.CreateWindowExW(0, "EDIT", string.Empty, NativeMethods.WS_CHILD, 0, 0, 80, 20,
                    stage, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
                AssertEqual("nested stage edit created", edit != IntPtr.Zero, true);
                AuxiliaryWindowRegistry.Register(auxiliary);
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(otherManager);
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(manager);
                var resolved = new List<IntPtr>();
                bool discardStage = false;
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(editor, () =>
                {
                    resolved.Add(editor);
                    return false;
                });
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(stage, () =>
                {
                    resolved.Add(stage);
                    return discardStage && NativeMethods.DestroyWindow(stage);
                });
                var previous = new byte[256];
                AssertEqual("read keyboard state for Ctrl+W", GetKeyboardState(previous), true);
                var keys = (byte[])previous.Clone();
                keys[NativeMethods.VK_CONTROL] = 0x80;
                keys[NativeMethods.VK_SHIFT] = keys[NativeMethods.VK_MENU] = 0;
                const uint Close = NativeMethods.WM_CLOSE;
                try
                {
                    AssertEqual("set Ctrl for the close shortcut", SetKeyboardState(keys), true);
                    foreach ((string name, IntPtr control) in new[]
                    {
                        ("viewer", mainControl), ("Detached", detachedControl), ("parser manager", manager),
                        ("rule", editor), ("stage", stage), ("stage edit", edit)
                    })
                    {
                        AssertEqual($"Ctrl+W handles {name}", PressKey(control, NativeMethods.VK_W), true);
                        AssertEqual("a repeated Ctrl+W is consumed", PressKey(control, NativeMethods.VK_W, repeated: true), true);
                        AssertEqual("Ctrl+W posts WM_CLOSE to the main window",
                            PeekMessageW(out var message, host, Close, Close, 1) && message.hwnd == host, true);
                        AssertEqual("holding Ctrl+W does not post a second request", PeekMessageW(out _, host, Close, Close, 1), false);
                        AssertEqual("Ctrl+W does not post a branch close", PeekMessageW(out _, detachedHost, Close, Close, 1), false);
                    }

                    AssertEqual("the shortcut does not apply to an auxiliary window", PressKey(auxiliary, NativeMethods.VK_W), false);
                    AssertEqual("the shortcut ignores another document", PressKey(otherDocument, NativeMethods.VK_W), false);
                    AssertEqual("the shortcut ignores another document's manager", PressKey(otherManager, NativeMethods.VK_W), false);
                    keys[NativeMethods.VK_SHIFT] = 0x80;
                    AssertEqual("set Ctrl+Shift for the close shortcut", SetKeyboardState(keys), true);
                    // Hold the operation so that these checks only cover the routing of the key.
                    FieldInfo running = type.GetField("_closeAllRunning", Instance)!;
                    running.SetValue(viewer, 1);
                    foreach (IntPtr control in new[] { mainControl, detachedControl, manager, editor, stage, edit })
                    {
                        AssertEqual("Ctrl+Shift+W is handled wherever Ctrl+W is", PressKey(control, NativeMethods.VK_W), true);
                    }
                    AssertEqual("Ctrl+Shift+W does not apply to an auxiliary window", PressKey(auxiliary, NativeMethods.VK_W), false);
                    AssertEqual("Ctrl+Shift+W ignores another document", PressKey(otherDocument, NativeMethods.VK_W), false);
                    running.SetValue(viewer, 0);
                    AssertEqual("a repeated Ctrl+Shift+W is consumed", PressKey(edit, NativeMethods.VK_W, repeated: true), true);
                    AssertEqual("holding Ctrl+Shift+W does not start the operation", running.GetValue(viewer), 0);
                    keys[NativeMethods.VK_SHIFT] = 0;
                    keys[NativeMethods.VK_MENU] = 0x80;
                    AssertEqual("set Ctrl+Alt", SetKeyboardState(keys), true);
                    AssertEqual("Ctrl+Alt+W is not a close request", PressKey(edit, NativeMethods.VK_W), false);
                    AssertEqual("other combinations do not post WM_CLOSE", PeekMessageW(out _, host, Close, Close, 1), false);

                    keys[NativeMethods.VK_MENU] = 0;
                    AssertEqual("restore Ctrl without Shift or Alt", SetKeyboardState(keys), true);
                    AssertEqual("start closing from a nested stage", PressKey(edit, NativeMethods.VK_W), true);
                    DispatchClose();
                    AssertEqual("cancel at the stage stops before its parent", resolved.SequenceEqual([stage]), true);
                    AssertEqual("cancel keeps the stage and document open", NativeMethods.IsWindow(stage) && NativeMethods.IsWindow(host), true);
                    AssertEqual("cancel stops the close sequence", PeekMessageW(out _, host, Close, Close, 1), false);

                    discardStage = true;
                    AssertEqual("Ctrl+W still works after returning to the viewer", PressKey(mainControl, NativeMethods.VK_W), true);
                    DispatchClose();
                    DispatchClose();
                    AssertEqual("resolve the stage before the outer editor", resolved.SequenceEqual([stage, stage, editor]), true);
                    AssertEqual("a failed save keeps the editor open", NativeMethods.IsWindow(editor) && NativeMethods.IsWindow(host), true);
                    AssertEqual("a failed save stops the close sequence", PeekMessageW(out _, host, Close, Close, 1), false);
                    AssertEqual("the other document receives no close", PeekMessageW(out _, otherDocument, Close, Close, 1), false);
                }
                finally
                {
                    SetKeyboardState(previous);
                    foreach (IntPtr window in new[] { stage, editor, manager, auxiliary, otherManager, otherDocument })
                    {
                        AuxiliaryWindowRegistry.Unregister(window);
                        if (NativeMethods.IsWindow(window))
                        {
                            NativeMethods.DestroyWindow(window);
                        }
                    }
                }

                void DispatchClose()
                {
                    AssertEqual("the main window receives WM_CLOSE", PeekMessageW(out var close, host, Close, Close, 1), true);
                    mainWindowProc(host, close.message, close.wParam, close.lParam);
                }

                static IntPtr CreateWindow(IntPtr owner)
                {
                    IntPtr window = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
                        -10000, -10000, 400, 240, owner, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
                    AssertEqual("close shortcut fixture creates a window", window != IntPtr.Zero, true);
                    return window;
                }
            }

            static ViewportPaneWindow GetResultPane(object branch, int index)
            {
                object level = GetLevel(branch, index);
                return (ViewportPaneWindow)level.GetType().GetField("ResultsPane")!.GetValue(level)!;
            }

            static object GetLevel(object branch, int index) =>
                ((IList)branch.GetType().GetProperty("Levels")!.GetValue(branch)!)[index]!;

            void AssertSearchSynchronization(object branch, string label)
            {
                const BindingFlags PrivatePane = BindingFlags.Instance | BindingFlags.NonPublic;
                var levels = (IList)branch.GetType().GetProperty("Levels")!.GetValue(branch)!;
                ViewportPaneWindow upper = GetPane(levels[0]!);
                ViewportPaneWindow lower = GetPane(levels[1]!);
                LoadResults(upper);
                LoadResults(lower);
                var sourceKeys = ((ISelectableViewportReader)lower.Reader!).CurrentRowSelectionKeys;
                ViewportRowSelectionKey synchronizedRow = sourceKeys[1];
                ViewportRowSelectionKey nextRow = sourceKeys[2];
                const int HorizontalOffset = 5;
                try
                {
                    AssertEqual(label + " upper result starts without a selection", upper.HasSelection, false);
                    ClickBelowAndReturn(expectedColumns: [1, 2, 3]);
                    typeof(ViewportPaneWindow).GetMethod("SelectSingleGridCell", PrivatePane)!.Invoke(upper, [0, 2, false, true]);
                    ClickBelowAndReturn(expectedColumns: [2]);
                }
                finally
                {
                    upper.SetStatus(string.Empty);
                    upper.RestoreSessionPresentation(new SavedViewportState());
                    lower.SetStatus(string.Empty);
                }

                void ClickBelowAndReturn(int[] expectedColumns)
                {
                    upper.RestoreSessionPresentation(new SavedViewportState { HorizontalOffset = HorizontalOffset });
                    var point = new IntPtr(65 | (36 << 16));
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);

                    var wait = Stopwatch.StartNew();
                    while (!IsSelected(upper, synchronizedRow) && wait.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        const int Complete = NativeMethods.WM_APP_VIEWPORT_COMPLETE;
                        if (PeekMessageW(out var message, upper.Hwnd, Complete, Complete, 1))
                        {
                            NativeMethods.DispatchMessageW(ref message);
                        }
                        else
                        {
                            Thread.Sleep(1);
                        }
                    }

                    AssertEqual(label + " click synchronizes the selected row above", IsSelected(upper, synchronizedRow), true);
                    AssertEqual(label + " synchronization keeps focus below", NativeMethods.GetFocus(), lower.Hwnd);
                    AssertEqual(label + " synchronization preserves horizontal scroll", upper.CaptureSessionView()!.HorizontalOffset, HorizontalOffset);

                    var keyboardState = new byte[256];
                    AssertEqual("read state for reverse pane Tab", GetKeyboardState(keyboardState), true);
                    var keys = (byte[])keyboardState.Clone();
                    keys[NativeMethods.VK_CONTROL] = keys[NativeMethods.VK_SHIFT] = 0x80;
                    try
                    {
                        AssertEqual("set state for reverse pane Tab", SetKeyboardState(keys), true);
                        AssertEqual(label + " handles Ctrl+Shift+Tab from the lower pane", PressKey(lower.Hwnd, NativeMethods.VK_TAB), true);
                    }
                    finally
                    {
                        SetKeyboardState(keyboardState);
                    }

                    AssertEqual(label + " Ctrl+Shift+Tab returns to the upper pane", NativeMethods.GetFocus(), upper.Hwnd);
                    AssertEqual(label + " Ctrl+Shift+Tab keeps the synchronized row", IsSelected(upper, synchronizedRow), true);
                    var columns = (HashSet<int>)typeof(ViewportPaneWindow).GetField("_cellSelectionColumns", PrivatePane)!.GetValue(upper)!;
                    AssertEqual(label + " synchronized row selects the expected data columns", columns.SetEquals(expectedColumns), true);
                    NativeMethods.SendMessageW(upper.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_DOWN), IntPtr.Zero);
                    AssertEqual(label + " Down moves from the synchronized row", IsSelected(upper, nextRow), true);
                }

                void LoadResults(ViewportPaneWindow pane)
                {
                    var results = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0,
                        new SearchOptions(@"event (?<kind>\w+) (?<message>\w+)", UseRegex: true, IgnoreCase: false)));
                    int visibleLines = Math.Max(1, pane.VisibleDataLineCount - 1);
                    results.ReadFromRowOrdinal(0, visibleLines);
                    pane.SetReader(results, visibleLines);
                }

                static bool IsSelected(ViewportPaneWindow pane, ViewportRowSelectionKey expected) =>
                    pane.TryGetSelectedRowKeys(out var selected) && selected.Count == 1 && selected[0] == expected;

                static ViewportPaneWindow GetPane(object level) =>
                    (ViewportPaneWindow)level.GetType().GetField("ResultsPane")!.GetValue(level)!;
            }

            void AssertKeyboardPaneSelection(object branch, string label, ViewportPaneWindow? logPane = null)
            {
                object level = GetFirstLevel(branch);
                var pane = (ViewportPaneWindow)level.GetType().GetField("ResultsPane")!.GetValue(level)!;
                var window = (DetachedFilterWindow?)branch.GetType().GetProperty("Window")!.GetValue(branch);
                IntPtr searchEdit = GetControl(level, "SearchEdit");
                const long SecondRow = 1;

                if (logPane is not null)
                {
                    var logReader = new ProjectedViewport(new LogRecordSource(logPath, Encoding.UTF8, 0), wrapLongLines: true);
                    long secondLineOffset = Encoding.UTF8.GetByteCount("event WARN normal\r\n");
                    logReader.ReadFromOffset(secondLineOffset, logPane.VisibleDataLineCount);
                    logPane.SetReader(logReader, logPane.VisibleDataLineCount);
                    TabTo(searchEdit, logPane, control: true, shift: true);
                    AssertSelectedRow(logPane, logReader.CurrentRowSelectionKeys[0]);
                    AssertEqual("log stays on its current top row", logReader.CurrentRowSelectionKeys[0].StartOffset, secondLineOffset);
                }

                LogContentSource gridSource = LogContentSource.FromMemory("grid", Encoding.UTF8.GetBytes(
                    string.Join("\r\n", Enumerable.Range(0, 100).Select(i => $"event WARN message{i}"))));
                var reader = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(gridSource, Encoding.UTF8, 0,
                    new SearchOptions(@"event (?<kind>\w+) (?<message>\w+)", UseRegex: true, IgnoreCase: false)));
                int visibleLines = Math.Max(1, pane.VisibleDataLineCount - 1);
                reader.ReadFromRowOrdinal(SecondRow, visibleLines);
                pane.SetReader(reader, visibleLines);
                NativeMethods.SetFocus(pane.Hwnd);
                AssertEqual(label + " programmatic focus does not select rows", pane.HasSelection, false);

                bool backwards = window is not null;
                IntPtr previous = NativeMethods.GetNextDlgTabItem(window?.Hwnd ?? host, pane.Hwnd, !backwards);
                TabTo(previous, pane, control: false, shift: backwards);
                AssertSelectedRow(pane, reader.CurrentRowSelectionKeys[0]);
                AssertEqual(label + " initial focus selects every data column", SelectedColumns().SequenceEqual(new[] { 1, 2, 3 }), true);
                AssertEqual(label + " initial focus does not scroll vertically", reader.TopRowOrdinal, SecondRow);
                AssertEqual(label + " initial focus does not scroll horizontally", pane.CaptureSessionView()!.HorizontalOffset, 0);

                const BindingFlags PrivatePane = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(ViewportPaneWindow).GetMethod("SelectSingleGridCell", PrivatePane)!.Invoke(pane, [1, 2, false, true]);
                int savedHorizontalOffset = pane.CaptureSessionView()!.HorizontalOffset;
                TabTo(searchEdit, pane, control: true, shift: false);
                AssertSelectedRow(pane, reader.CurrentRowSelectionKeys[1]);
                AssertEqual(label + " returning preserves the selected cell", SelectedColumns().SequenceEqual(new[] { 2 }), true);
                AssertEqual(label + " returning preserves the horizontal offset", pane.CaptureSessionView()!.HorizontalOffset, savedHorizontalOffset);

                var emptyReader = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0, "no-match"));
                emptyReader.ReadFromRowOrdinal(0, pane.VisibleDataLineCount);
                pane.SetReader(emptyReader, pane.VisibleDataLineCount);
                TabTo(searchEdit, pane, control: true, shift: false);
                AssertEqual(label + " empty result has no selection", pane.HasSelection, false);
                AssertEqual(label + " empty result paints a focus outline", ReadPaneEdgePixel(pane), (uint)AppTheme.FocusColor);
                NativeMethods.SetFocus(searchEdit);
                AssertEqual(label + " empty result clears the focus outline", ReadPaneEdgePixel(pane), (uint)AppTheme.TrailingAreaColor);

                IEnumerable<int> SelectedColumns() => ((HashSet<int>)typeof(ViewportPaneWindow)
                    .GetField("_cellSelectionColumns", PrivatePane)!.GetValue(pane)!).OrderBy(column => column);

                void TabTo(IntPtr from, ViewportPaneWindow to, bool control, bool shift)
                {
                    var keyboardState = new byte[256];
                    AssertEqual("read keyboard state before panel Tab", GetKeyboardState(keyboardState), true);
                    var keys = (byte[])keyboardState.Clone();
                    keys[NativeMethods.VK_CONTROL] = control ? (byte)0x80 : (byte)0;
                    keys[NativeMethods.VK_SHIFT] = shift ? (byte)0x80 : (byte)0;
                    try
                    {
                        AssertEqual("set keyboard state for panel Tab", SetKeyboardState(keys), true);
                        NativeMethods.SetFocus(from);
                        AssertEqual(label + " starts Tab on the expected control", NativeMethods.GetFocus(), from);
                        var message = new NativeMethods.MSG { hwnd = from, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(NativeMethods.VK_TAB) };
                        bool handled = control ? PressKey(from, NativeMethods.VK_TAB) : window is not null
                            ? window.TryHandleTabNavigation(message)
                            : (bool)type.GetMethod("TryHandleTabNavigation", Instance)!.Invoke(viewer, [message])!;
                        AssertEqual(label + " handles panel Tab", handled, true);
                        AssertEqual(label + " Tab focuses the expected panel", NativeMethods.GetFocus(), to.Hwnd);
                    }
                    finally
                    {
                        SetKeyboardState(keyboardState);
                    }
                }

                void AssertSelectedRow(ViewportPaneWindow target, ViewportRowSelectionKey expected)
                {
                    AssertEqual(label + " selects exactly one row", target.TryGetSelectedRowKeys(out var keys) && keys.Count == 1, true);
                    AssertEqual(label + " selects the expected source row", keys[0], expected);
                }
            }

            void AssertWindowFocusRestore(ViewportPaneWindow mainPane, object firstBranch, object secondBranch)
            {
                IntPtr first = ((DetachedFilterWindow)firstBranch.GetType().GetProperty("Window")!.GetValue(firstBranch)!).Hwnd;
                IntPtr second = ((DetachedFilterWindow)secondBranch.GetType().GetProperty("Window")!.GetValue(secondBranch)!).Hwnd;
                object firstLevel = GetFirstLevel(firstBranch);
                var results = (ViewportPaneWindow)firstLevel.GetType().GetField("ResultsPane")!.GetValue(firstLevel)!;
                IntPtr search = GetControl(GetFirstLevel(secondBranch), "SearchEdit");
                var reader = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0, "event"));
                reader.ReadFromRowOrdinal(0, results.VisibleDataLineCount);
                results.SetReader(reader, results.VisibleDataLineCount);
                AssertEqual("log starts with a selection", mainPane.TryGetSelectedRowKeys(out var selected), true);
                SavedViewportState view = mainPane.CaptureSessionView()!;

                NativeMethods.SetFocus(mainPane.Hwnd);
                NativeMethods.SetFocus(results.Hwnd);
                NativeMethods.SetFocus(search);
                NativeMethods.SendMessageW(search, NativeMethods.EM_SETSEL, new IntPtr(1), new IntPtr(3));
                Activate(host, mainPane.Hwnd, "main restores its log after visiting Detached");
                AssertEqual("reactivation preserves log selection", mainPane.TryGetSelectedRowKeys(out var restored) && restored.SequenceEqual(selected), true);
                AssertEqual("reactivation preserves log position", mainPane.CaptureSessionView()!.SourceOffset, view.SourceOffset);
                Activate(first, results.Hwnd, "first Detached restores its unselected results");
                AssertEqual("reactivation does not create a selection", results.HasSelection, false);
                Activate(second, search, "second Detached restores its search edit");
                NativeMethods.SendMessageW(search, NativeMethods.EM_GETSEL, out int selectionStart, out int selectionEnd);
                AssertEqual("search keeps the selected text range", (selectionStart, selectionEnd), (1, 3));

                IntPtr instance = NativeMethods.GetModuleHandleW(null);
                type.GetMethod("CreateParserControls", Instance)!.Invoke(viewer, [instance]);
                IntPtr combo = (IntPtr)type.GetField("_parserCombo", Instance)!.GetValue(viewer)!;
                IntPtr paste = (IntPtr)type.GetField("_pasteButton", Instance)!.GetValue(viewer)!;
                IntPtr auxiliary = NativeMethods.CreateWindowExW(
                    0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 400, 240,
                    host, IntPtr.Zero, instance, IntPtr.Zero);
                AssertEqual("focus fixture creates an auxiliary window", auxiliary != IntPtr.Zero, true);
                try
                {
                    NativeMethods.ShowWindow(auxiliary, NativeMethods.SW_SHOWNOACTIVATE);
                    NativeMethods.SetFocus(combo);
                    NativeMethods.SendMessageW(host, NativeMethods.WM_ACTIVATEAPP, IntPtr.Zero, IntPtr.Zero);
                    NativeMethods.SetFocus(host);
                    NativeMethods.SetActiveWindow(auxiliary);
                    NativeMethods.SendMessageW(host, NativeMethods.WM_ACTIVATEAPP, new IntPtr(1), IntPtr.Zero);
                    Activate(host, combo, "app deactivation captures the parser combo before focus is cleared");
                    AssertEqual("restoring the parser combo does not reopen its list",
                        NativeMethods.SendMessageW(combo, NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero), IntPtr.Zero);

                    NativeMethods.SetFocus(paste);
                    NativeMethods.SetActiveWindow(auxiliary);
                    NativeMethods.DestroyWindow(auxiliary);
                    auxiliary = IntPtr.Zero;
                    Activate(host, paste, "closing an auxiliary window restores the toolbar button");
                }
                finally
                {
                    if (auxiliary != IntPtr.Zero)
                    {
                        NativeMethods.DestroyWindow(auxiliary);
                    }
                }

                NativeMethods.SetActiveWindow(first);
                NativeMethods.SetActiveWindow(host);
                NativeMethods.SetFocus(paste);
                DrainRestoreMessages(host);
                AssertEqual("a control already given focus wins over the pending restore", NativeMethods.GetFocus(), paste);

                NativeMethods.SetActiveWindow(first);
                NativeMethods.SetActiveWindow(host);
                NativeMethods.SetFocus(search);
                DrainRestoreMessages(host);
                AssertEqual("a stale restore cannot take focus from another window", NativeMethods.GetFocus(), search);

                AssertInvalidTarget(() => NativeMethods.ShowWindow(results.Hwnd, NativeMethods.SW_HIDE),
                    () => NativeMethods.ShowWindow(results.Hwnd, NativeMethods.SW_SHOWNOACTIVATE), "hidden");
                AssertInvalidTarget(() => NativeMethods.EnableWindow(results.Hwnd, false),
                    () => NativeMethods.EnableWindow(results.Hwnd, true), "disabled");
                AssertInvalidTarget(() => results.Reparent(host), () => results.Reparent(first), "reparented");

                NativeMethods.SetFocus(combo);
                NativeMethods.SetActiveWindow(first);
                NativeMethods.DestroyWindow(combo);
                Activate(host, host, "destroyed control is not restored");

                void AssertInvalidTarget(Action invalidate, Action reset, string scenario)
                {
                    NativeMethods.SetFocus(results.Hwnd);
                    NativeMethods.SetActiveWindow(second);
                    invalidate();
                    try
                    {
                        Activate(first, first, scenario + " result is not restored");
                    }
                    finally
                    {
                        reset();
                    }
                }

                static void Activate(IntPtr window, IntPtr expected, string message)
                {
                    NativeMethods.SetActiveWindow(window);
                    DrainRestoreMessages(window);
                    AssertEqual(message, NativeMethods.GetFocus(), expected);
                }
            }

            static void DrainRestoreMessages(IntPtr window)
            {
                const uint Restore = NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS;
                while (PeekMessageW(out var message, window, Restore, Restore, 1))
                {
                    NativeMethods.DispatchMessageW(ref message);
                }
            }

            bool PressKey(IntPtr control, int key, bool repeated = false) =>
                (bool)shortcut.Invoke(viewer,
                [
                    new NativeMethods.MSG
                    {
                        hwnd = control,
                        message = NativeMethods.WM_KEYDOWN,
                        wParam = new IntPtr(key),
                        lParam = new IntPtr(repeated ? NativeMethods.KEYDOWN_PREVIOUS_STATE : 0)
                    }
                ])!;
        }

        static object GetFirstLevel(object branch) =>
            ((IList)branch.GetType().GetProperty("Levels")!.GetValue(branch)!)[0]!;

        static IntPtr GetControl(object level, string name) =>
            (IntPtr)level.GetType().GetField(name)!.GetValue(level)!;

        static bool IsChecked(object level, string name) =>
            NativeMethods.SendMessageW(GetControl(level, name), NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt32()
                == NativeMethods.BST_CHECKED;

        static SavedDetachedBranch Branch(int number, int parent, params SavedFilterLevel[] filters) => new()
        {
            Number = number,
            ParentNumber = parent,
            ParentManualPrefixCount = 1,
            Filters = filters
        };
    }

    private static uint ReadPaneEdgePixel(ViewportPaneWindow pane)
    {
        NativeMethods.GetClientRect(pane.Hwnd, out NativeMethods.RECT rect);
        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr dc = NativeMethods.CreateCompatibleDC(screenDc);
        IntPtr bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, rect.right, rect.bottom);
        IntPtr previous = NativeMethods.SelectObject(dc, bitmap);
        try
        {
            typeof(ViewportPaneWindow).GetMethod("PaintViewportToDc", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(pane, [dc, rect]);
            return GetPixel(dc, 4, rect.bottom - 1);
        }
        finally
        {
            NativeMethods.SelectObject(dc, previous);
            NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(dc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);
}
