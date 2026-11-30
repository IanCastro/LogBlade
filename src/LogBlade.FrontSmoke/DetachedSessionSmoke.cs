using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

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
            Branch(1, 0, warning),
            Branch(2, 1, excludeVerbose),
            Branch(3, 0, info)
        ];
        var session = new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            ManualFilters = [root],
            DetachedBranches = branches.Select(branch => branch.ToJson()).ToArray()
        };
        Save(session);

        for (int i = 0; i < 2; i++)
        {
            SavedFileSession loaded = SavedFileSession.FromJson(WindowStateStore.LoadLastOpenedFileState(statePath)!.Value.Session)!;
            SavedFileSession captured = RestoreAndReadControls(loaded);
            Save(captured);

            var capturedBranches = captured.GetRestorableBranches(1).ToDictionary(branch => branch.Number);
            using FilteredLogRecordSource matches = LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0,
                [root.Options, capturedBranches[1].Filters![0].Options, capturedBranches[2].Filters![0].Options]);
            AssertEqual("restored nested filters recalculate the expected result", matches.MatchedLineCount, 1L);
        }

        void Save(SavedFileSession snapshot)
        {
            LastOpenedFileState fileState = ViewerWindow.ResolveLastOpenedFileStateToSave(
                null, logPath, currentContentLoadedSuccessfully: true, selectedParserRuleName: null, session: snapshot)!.Value;
            WindowStateStore.SavePreservingLastOpenedFileState(statePath, new WindowStateSettings(), fileState);
        }

        SavedFileSession RestoreAndReadControls(SavedFileSession snapshot)
        {
            const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(ViewerWindow);
            MethodInfo shortcut = type.GetMethod("TryHandleGlobalShortcut", Instance)!;
            var viewer = new ViewerWindow(LogContentSource.FromFile(logPath));
            IntPtr host = NativeMethods.CreateWindowExW(
                0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 1000, 720,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
            AssertEqual("detached session fixture creates a host HWND", host != IntPtr.Zero, true);
            GCHandle handle = GCHandle.Alloc(viewer);
            var clicks = new List<IntPtr>();
            NativeMethods.SubclassProc recordClicks = (hwnd, message, wParam, lParam, _, _) =>
            {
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
                // Exercise the production controls without running the app's global startup and shutdown.
                NativeMethods.SetWindowLongPtrW(host, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
                type.GetField("_hwnd", Instance)!.SetValue(viewer, host);
                type.GetMethod("RestoreFileSessionLayout", Instance)!.Invoke(viewer, [snapshot]);
                AssertEqual("fixture observes native button clicks", NativeMethods.SetWindowSubclass(host, recordClicks, 1, 0), true);

                var activeBranches = (IList)type.GetField("_detachedSearchBranches", Instance)!.GetValue(viewer)!;
                AssertEqual("all Detached windows restored", activeBranches.Count, branches.Length);
                object rootBranch = type.GetField("_rootSearchBranch", Instance)!.GetValue(viewer)!;
                NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNOACTIVATE);
                AssertHorizontalFocus(GetFirstLevel(rootBranch), "main Filter");
                AssertHorizontalFocus(GetFirstLevel(activeBranches[0]!), "Detached Filter");
                AssertEnterActivation(GetFirstLevel(rootBranch), "main Filter");
                AssertEnterActivation(GetFirstLevel(activeBranches[0]!), "Detached Filter");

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

                return (SavedFileSession)type.GetMethod("CaptureFileSession", Instance)!.Invoke(viewer, [null])!;
            }
            finally
            {
                NativeMethods.RemoveWindowSubclass(host, recordClicks, 1);
                type.GetMethod("DisposeResources", Instance)!.Invoke(viewer, null);
                NativeMethods.DestroyWindow(host);
                handle.Free();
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

        static SavedDetachedBranch Branch(int number, int parent, SavedFilterLevel filter) => new()
        {
            Number = number,
            ParentNumber = parent,
            ParentManualPrefixCount = 1,
            Filters = [filter]
        };
    }
}
