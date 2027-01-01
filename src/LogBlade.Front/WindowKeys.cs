using System;

/// <summary>
/// The keys of every window that stays open beside the main one: Tab and Shift+Tab visit the controls,
/// Enter clicks the focused button and Esc closes the window.
/// </summary>
internal static class WindowKeys
{
    private const nuint SubclassId = 1;

    private static readonly NativeMethods.SubclassProc s_controlProc = ControlProc;

    /// <summary>
    /// The order of Tab is the order in which the controls were created.
    /// A window with other uses for these keys must subclass its controls after this, to receive them first.
    /// </summary>
    public static void Attach(IntPtr window)
    {
        // The controls handle the keys because the message loop of another window can be running.
        NativeMethods.EnumChildWindows(
            window,
            static (control, _) =>
            {
                if ((NativeMethods.GetWindowLongPtrW(control, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.WS_TABSTOP) != 0)
                {
                    NativeMethods.SetWindowSubclass(control, s_controlProc, SubclassId, 0);
                }

                return true;
            },
            IntPtr.Zero);
    }

    private static IntPtr ControlProc(IntPtr control, uint message, IntPtr wParam, IntPtr lParam, nuint subclassId, nuint referenceData)
    {
        if (message == NativeMethods.WM_KEYDOWN &&
            TryHandleKey(control, wParam.ToInt32(), repeated: (lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) != 0))
        {
            return IntPtr.Zero;
        }

        if (message == NativeMethods.WM_NCDESTROY)
        {
            NativeMethods.RemoveWindowSubclass(control, s_controlProc, subclassId);
        }

        return NativeMethods.DefSubclassProc(control, message, wParam, lParam);
    }

    private static bool TryHandleKey(IntPtr control, int key, bool repeated)
    {
        IntPtr window = NativeMethods.GetAncestor(control, NativeMethods.GA_ROOT);
        bool shift = IsKeyDown(NativeMethods.VK_SHIFT);
        switch (key)
        {
            case NativeMethods.VK_TAB when !IsKeyDown(NativeMethods.VK_CONTROL):
                AppTheme.ShowKeyboardFocusCues(window);
                NativeMethods.SetFocus(NativeMethods.GetNextDlgTabItem(window, control, shift));
                return true;
            case NativeMethods.VK_RETURN when !shift && !IsKeyDown(NativeMethods.VK_CONTROL) && IsButton(control):
                if (!repeated)
                {
                    AppTheme.ShowKeyboardFocusCues(window);
                    NativeMethods.SendMessageW(control, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                }

                return true;
            case NativeMethods.VK_ESCAPE:
                NativeMethods.PostMessageW(window, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                return true;
            default:
                return false;
        }
    }

    private static bool IsButton(IntPtr control) =>
        (NativeMethods.SendMessageW(control, NativeMethods.WM_GETDLGCODE, IntPtr.Zero, IntPtr.Zero).ToInt64() & NativeMethods.DLGC_BUTTON) != 0;

    private static bool IsKeyDown(int key) => (NativeMethods.GetKeyState(key) & 0x8000) != 0;
}
