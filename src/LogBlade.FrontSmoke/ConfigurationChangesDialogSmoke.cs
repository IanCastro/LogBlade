using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr owner);

    private static void RunConfigurationChangesDialog() => RunChangesDialogTests(sessionRoot: null);

    private static void RunChangesDialogTests(string? sessionRoot)
    {
        const uint EnterIdle = 0x0121;
        const int WatchdogTimer = 1;
        IntPtr owner = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 420, 240, IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        AssertEqual("the prompt fixture creates an owner", owner != IntPtr.Zero, true);
        ThemeDefinition original = AppTheme.CurrentDefinition;
        Action<IntPtr>? answer = null;
        Exception? failure = null;

        // WM_ENTERIDLE reaches the owner once the actual modal dialog is ready for input.
        NativeMethods.SubclassProc ownerProc = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message == NativeMethods.WM_TIMER && wParam == new IntPtr(WatchdogTimer))
            {
                NativeMethods.KillTimer(owner, WatchdogTimer);
                failure ??= new TimeoutException("The configuration prompt did not finish.");
                IntPtr popup = GetLastActivePopup(owner);
                if (popup != IntPtr.Zero && popup != owner)
                {
                    NativeMethods.EndDialog(popup, new IntPtr(NativeMethods.IDCANCEL));
                }

                return IntPtr.Zero;
            }

            if (message != EnterIdle || wParam != IntPtr.Zero || lParam == IntPtr.Zero || answer is null)
            {
                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }

            Action<IntPtr> choose = answer;
            answer = null;
            try
            {
                AssertEqual("the editor owns the prompt", NativeMethods.GetParent(lParam), owner);
                AssertEqual("the modal prompt disables its owner", NativeMethods.IsWindowEnabled(owner), false);
                AssertEqual("a second close does not prompt the editor again",
                    AuxiliaryWindowRegistry.TryCloseTopConfigurationWindow(), ConfigurationWindowCloseResult.KeptOpen);
                if (sessionRoot is not null)
                {
                    CheckLabel(lParam, NativeMethods.IDYES, "Retry");
                    CheckLabel(lParam, NativeMethods.IDNO, "Close without saving");
                }
                CheckLabel(lParam, NativeMethods.IDCANCEL, "Cancel");
                AssertEqual("Cancel receives the initial focus", NativeMethods.GetFocus(),
                    NativeMethods.GetDlgItem(lParam, NativeMethods.IDCANCEL));
                AssertEqual("the prompt shows keyboard focus", AppTheme.IsKeyboardFocusVisible(NativeMethods.GetFocus()), true);
                choose(lParam);
            }
            catch (Exception ex)
            {
                failure = ex;
                NativeMethods.EndDialog(lParam, new IntPtr(NativeMethods.IDCANCEL));
            }

            return IntPtr.Zero;
        };

        try
        {
            AssertEqual("subclass the prompt owner", NativeMethods.SetWindowSubclass(owner, ownerProc, 1, 0), true);
            NativeMethods.ShowWindow(owner, NativeMethods.SW_SHOWNOACTIVATE);
            foreach (var theme in new[] { ThemeSettingsStore.DefaultDefinition, ThemeSettingsStore.LightDefinition })
            {
                AppTheme.Initialize(theme);
                if (sessionRoot is not null)
                {
                    CheckSessionFailure(sessionRoot);
                    continue;
                }

                Check("parser rule", UnsavedConfigurationChoice.KeepEditing, dialog => Press(dialog, NativeMethods.VK_RETURN));
                Check("parser stage", UnsavedConfigurationChoice.Save, dialog =>
                {
                    Press(dialog, NativeMethods.VK_TAB);
                    AssertEqual("Tab wraps from Cancel to Save", NativeMethods.GetFocus(),
                        NativeMethods.GetDlgItem(dialog, NativeMethods.IDYES));
                    Press(dialog, NativeMethods.VK_RETURN);
                });
                Check("highlighting configuration", UnsavedConfigurationChoice.Discard, dialog =>
                {
                    Press(dialog, NativeMethods.VK_TAB, shift: true);
                    AssertEqual("Shift+Tab goes from Cancel to Discard", NativeMethods.GetFocus(),
                        NativeMethods.GetDlgItem(dialog, NativeMethods.IDNO));
                    Press(dialog, NativeMethods.VK_RETURN);
                });
                Check("theme", UnsavedConfigurationChoice.Discard, dialog =>
                    NativeMethods.SendMessageW(NativeMethods.GetDlgItem(dialog, NativeMethods.IDNO),
                        NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero));
                Check("theme", UnsavedConfigurationChoice.KeepEditing, dialog =>
                {
                    Press(dialog, NativeMethods.VK_TAB);
                    Press(dialog, NativeMethods.VK_ESCAPE);
                });
                Check("parser stage", UnsavedConfigurationChoice.KeepEditing, dialog =>
                    NativeMethods.SendMessageW(dialog, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
                CheckExport("default Cancel", false, dialog => Press(dialog, NativeMethods.VK_RETURN));
                CheckExport("Escape", false, dialog => Press(dialog, NativeMethods.VK_ESCAPE));
                CheckExport("close export warning", false, dialog =>
                    NativeMethods.SendMessageW(dialog, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
                CheckExport("export anyway", true, dialog =>
                {
                    Press(dialog, NativeMethods.VK_TAB, shift: true);
                    AssertEqual("Shift+Tab reaches Export anyway", NativeMethods.GetFocus(),
                        NativeMethods.GetDlgItem(dialog, NativeMethods.IDYES));
                    Press(dialog, NativeMethods.VK_RETURN);
                });
            }
        }
        finally
        {
            NativeMethods.RemoveWindowSubclass(owner, ownerProc, 1);
            NativeMethods.DestroyWindow(owner);
            AppTheme.Initialize(original);
        }

        void CheckSessionFailure(string root)
        {
            const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
            string path = Path.Combine(root, "session-prompt.json");
            var store = new DocumentSessionStore(path);
            var entry = SessionEntry(Path.Combine(root, "restoring.log"), "current", 5);
            var viewer = new ViewerWindow(LogContentSource.FromFile(entry.File.FilePath),
                ThemeSettingsStore.DefaultThemeName, documentSessionStore: store);
            typeof(ViewerWindow).GetField("_hwnd", instance)!.SetValue(viewer, owner);
            // Saving the session also clears the individual file. Never touch the user's state.
            typeof(ViewerWindow).GetField("_windowStatePath", instance)!.SetValue(viewer, path + ".window");
            typeof(ViewerWindow).GetField("_restoredEntry", instance)!.SetValue(viewer, entry);
            var save = typeof(ViewerWindow).GetMethod("TrySaveDocumentSession", instance)!.CreateDelegate<Func<bool>>(viewer);

            File.WriteAllText(path, "{broken");
            CheckPrompt("default Cancel", false, dialog => Press(dialog, NativeMethods.VK_RETURN), save);
            CheckPrompt("Escape", false, dialog => Press(dialog, NativeMethods.VK_ESCAPE), save);
            CheckPrompt("close prompt", false, dialog =>
                NativeMethods.SendMessageW(dialog, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero), save);
            CheckPrompt("close without saving", true, dialog =>
            {
                Press(dialog, NativeMethods.VK_TAB, shift: true);
                Press(dialog, NativeMethods.VK_RETURN);
            }, save);
            AssertEqual("discard leaves a corrupt batch untouched", File.ReadAllText(path), "{broken");

            var pending = SessionEntry(entry.File.FilePath, "another window", 0);
            WriteDocumentBatch(path, pending);
            byte[] before = File.ReadAllBytes(path);
            using var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            CheckPrompt("locked file", false, dialog => Press(dialog, NativeMethods.VK_ESCAPE), save);
            AssertEqual("cancelling leaves the batch untouched", File.ReadAllBytes(path).SequenceEqual(before), true);
            CheckPrompt("retry after unlocking", true, dialog =>
            {
                locked.Dispose();
                Press(dialog, NativeMethods.VK_TAB);
                Press(dialog, NativeMethods.VK_RETURN);
            }, save);
            AssertEqual("retry replaces the pending window with this one", store.Read()!.Entries.Single().Id, entry.Id);
        }

        void Check(string name, UnsavedConfigurationChoice expected, Action<IntPtr> choose) =>
            CheckPrompt(name, expected, dialog =>
            {
                CheckLabel(dialog, NativeMethods.IDYES, "Save");
                CheckLabel(dialog, NativeMethods.IDNO, "Discard");
                choose(dialog);
            }, () => UnsavedConfigurationPrompt.Show(owner, name));

        void CheckExport(string name, bool expected, Action<IntPtr> choose) =>
            CheckPrompt(name, expected, dialog =>
            {
                CheckLabel(dialog, NativeMethods.IDYES, "Export anyway");
                CheckLabel(dialog, 101, "Future: mode 42");
                AssertEqual("no Discard option for a parser export", NativeMethods.GetDlgItem(dialog, NativeMethods.IDNO), IntPtr.Zero);
                choose(dialog);
            }, () => ConfigurationChangesDialog.ConfirmParserExport(owner, "Future: mode 42"));

        void CheckPrompt<T>(string name, T expected, Action<IntPtr> choose, Func<T> show)
        {
            answer = choose;
            AssertEqual("start prompt watchdog", NativeMethods.SetTimer(owner, WatchdogTimer, 5000, IntPtr.Zero) != 0, true);
            T result;
            try
            {
                result = show();
            }
            finally
            {
                NativeMethods.KillTimer(owner, WatchdogTimer);
            }

            if (failure is not null)
            {
                throw failure;
            }

            AssertEqual($"{name} displayed a native prompt", answer is null, true);
            AssertEqual($"{name} prompt choice", result, expected);
            AssertEqual("closing the prompt restores its owner", NativeMethods.IsWindowEnabled(owner), true);
        }

        static void CheckLabel(IntPtr dialog, int id, string label)
        {
            var text = new StringBuilder(32);
            NativeMethods.GetWindowTextW(NativeMethods.GetDlgItem(dialog, id), text, text.Capacity);
            AssertEqual($"prompt button {id}", text.ToString(), label);
        }

        static void Press(IntPtr dialog, int key, bool shift = false) =>
            WithModifiers(control: false, alt: false, shift, () =>
            {
                var message = new NativeMethods.MSG
                {
                    hwnd = NativeMethods.GetFocus(),
                    message = NativeMethods.WM_KEYDOWN,
                    wParam = new IntPtr(key)
                };
                AssertEqual($"native dialog handles key 0x{key:X2}", NativeMethods.IsDialogMessageW(dialog, ref message), true);
            });
    }
}
