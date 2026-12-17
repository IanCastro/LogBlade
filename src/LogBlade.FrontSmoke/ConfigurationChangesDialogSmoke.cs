using System;
using System.Runtime.InteropServices;
using System.Text;

internal static partial class Program
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetLastActivePopup(IntPtr owner);

    private static void RunConfigurationChangesDialog()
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
                CheckLabel(lParam, NativeMethods.IDYES, "Save");
                CheckLabel(lParam, NativeMethods.IDNO, "Discard");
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
            }
        }
        finally
        {
            NativeMethods.RemoveWindowSubclass(owner, ownerProc, 1);
            NativeMethods.DestroyWindow(owner);
            AppTheme.Initialize(original);
        }

        void Check(string name, UnsavedConfigurationChoice expected, Action<IntPtr> choose)
        {
            answer = choose;
            AssertEqual("start prompt watchdog", NativeMethods.SetTimer(owner, WatchdogTimer, 5000, IntPtr.Zero) != 0, true);
            UnsavedConfigurationChoice result;
            try
            {
                result = UnsavedConfigurationPrompt.Show(owner, name);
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
