using System;
using System.Collections;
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
            var viewer = new ViewerWindow(LogContentSource.FromFile(logPath));
            IntPtr host = NativeMethods.CreateWindowExW(
                0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, 0, 0, 1000, 720,
                IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
            AssertEqual("detached session fixture creates a host HWND", host != IntPtr.Zero, true);
            GCHandle handle = GCHandle.Alloc(viewer);
            try
            {
                // Exercise the production controls without running the app's global startup and shutdown.
                NativeMethods.SetWindowLongPtrW(host, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
                type.GetField("_hwnd", Instance)!.SetValue(viewer, host);
                type.GetMethod("RestoreFileSessionLayout", Instance)!.Invoke(viewer, [snapshot]);

                var activeBranches = (IList)type.GetField("_detachedSearchBranches", Instance)!.GetValue(viewer)!;
                AssertEqual("all Detached windows restored", activeBranches.Count, branches.Length);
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
                type.GetMethod("DisposeResources", Instance)!.Invoke(viewer, null);
                NativeMethods.DestroyWindow(host);
                handle.Free();
            }
        }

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
