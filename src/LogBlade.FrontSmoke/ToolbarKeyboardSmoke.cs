using System;
using System.Reflection;

internal static partial class Program
{
    private static void RunToolbarKeyboardNavigation()
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(ViewerWindow);
        MethodInfo shortcut = type.GetMethod("TryHandleGlobalShortcut", Instance)!;
        var viewer = new ViewerWindow(LogContentSource.FromMemory("Untitled", []));
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(
            0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 800, 240,
            IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        AssertEqual("toolbar fixture creates a host HWND", host != IntPtr.Zero, true);

        IntPtr clickedButton = IntPtr.Zero;
        int clickCount = 0;
        NativeMethods.SubclassProc recordClicks = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message == NativeMethods.WM_COMMAND &&
                ((wParam.ToInt64() >> 16) & 0xFFFF) == NativeMethods.BN_CLICKED && lParam != IntPtr.Zero)
            {
                clickedButton = lParam;
                clickCount++;
            }

            return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
        };
        var originalKeys = new byte[256];
        try
        {
            AssertEqual("toolbar fixture reads keyboard state", GetKeyboardState(originalKeys), true);
            var keys = new byte[256];
            AssertEqual("toolbar fixture clears modifiers", SetKeyboardState(keys), true);
            type.GetField("_hwnd", Instance)!.SetValue(viewer, host);
            type.GetMethod("CreateParserControls", Instance)!.Invoke(viewer, [instance]);
            AssertEqual("toolbar fixture observes native clicks", NativeMethods.SetWindowSubclass(host, recordClicks, 1, 0), true);

            IntPtr[] controls =
            [
                Control("_openButton"), Control("_pasteButton"), Control("_parserCombo"), Control("_highlightingButton"),
                Control("_themeButton"), Control("_regexReferenceButton"), Control("_guideButton")
            ];
            IntPtr combo = controls[2];
            for (int i = 0; i < controls.Length; i++)
            {
                NativeMethods.MoveWindow(controls[i], 8 + i * 96, 8, 88, controls[i] == combo ? 128 : 24, false);
            }

            NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.SetFocus(controls[0]);
            AssertEqual("toolbar starts on Open", NativeMethods.GetFocus(), controls[0]);
            AssertMove(NativeMethods.VK_LEFT, controls[0]);
            for (int i = 1; i < controls.Length; i++)
            {
                AssertMove(NativeMethods.VK_RIGHT, controls[i]);
            }

            AssertMove(NativeMethods.VK_RIGHT, controls[^1]);
            for (int i = controls.Length - 2; i >= 0; i--)
            {
                AssertMove(NativeMethods.VK_LEFT, controls[i]);
            }

            NativeMethods.ShowWindow(controls[1], NativeMethods.SW_HIDE);
            NativeMethods.EnableWindow(combo, false);
            AssertMove(NativeMethods.VK_RIGHT, controls[3]);
            AssertMove(NativeMethods.VK_LEFT, controls[0]);
            NativeMethods.EnableWindow(combo, true);
            NativeMethods.ShowWindow(controls[1], NativeMethods.SW_SHOWNOACTIVATE);

            foreach (int modifier in new[] { NativeMethods.VK_CONTROL, NativeMethods.VK_SHIFT, NativeMethods.VK_MENU })
            {
                keys[modifier] = 0x80;
                AssertEqual("toolbar fixture sets modifier state", SetKeyboardState(keys), true);
                AssertEqual("toolbar leaves modified arrows alone", Press(NativeMethods.VK_RIGHT), false);
                AssertEqual("toolbar leaves modified Enter alone", Press(NativeMethods.VK_RETURN), false);
                keys[modifier] = 0;
                AssertEqual("toolbar fixture clears modifier state", SetKeyboardState(keys), true);
            }

            AssertEqual("toolbar leaves Tab to standard navigation", Press(NativeMethods.VK_TAB), false);
            AssertEqual("Enter activates the focused button", Press(NativeMethods.VK_RETURN), true);
            AssertEqual("Enter sends the click to Open", clickedButton, controls[0]);
            AssertEqual("repeated Enter is consumed", Press(NativeMethods.VK_RETURN, repeated: true), true);
            AssertEqual("holding Enter sends only one click", clickCount, 1);

            NativeMethods.SendMessageW(combo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, "First parser");
            NativeMethods.SendMessageW(combo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, "Second parser");
            NativeMethods.SendMessageW(combo, NativeMethods.CB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
            NativeMethods.SetFocus(combo);
            AssertEqual("closed parser combo handles Enter", Press(NativeMethods.VK_RETURN), true);
            AssertEqual("Enter opens the parser list", IsDropped(), true);
            AssertEqual("holding Enter does not confirm immediately", Press(NativeMethods.VK_RETURN, repeated: true), true);
            AssertEqual("parser list stays open when Enter repeats", IsDropped(), true);
            keys[NativeMethods.VK_CONTROL] = 0x80;
            keys[NativeMethods.VK_SHIFT] = 0x80;
            AssertEqual("toolbar fixture sets Ctrl+Shift", SetKeyboardState(keys), true);
            AssertEqual("open parser list does not use the new toolbar Ctrl+Shift+Tab cycle", Press(NativeMethods.VK_TAB), false);
            AssertEqual("the unhandled shortcut leaves the parser list open", IsDropped(), true);
            keys[NativeMethods.VK_CONTROL] = keys[NativeMethods.VK_SHIFT] = 0;
            AssertEqual("toolbar fixture clears Ctrl+Shift", SetKeyboardState(keys), true);
            AssertEqual("open parser list keeps horizontal arrows native", Press(NativeMethods.VK_RIGHT), false);
            AssertEqual("open parser list keeps Down native", Press(NativeMethods.VK_DOWN), false);
            NativeMethods.SendMessageW(combo, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_DOWN), IntPtr.Zero);
            AssertEqual("open parser list keeps confirmation native", Press(NativeMethods.VK_RETURN), false);
            NativeMethods.SendMessageW(combo, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_RETURN), IntPtr.Zero);
            AssertEqual("native Enter closes the parser list", IsDropped(), false);
            AssertEqual("native Down and Enter select the next parser",
                NativeMethods.SendMessageW(combo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32(), 1);

            keys[NativeMethods.VK_CONTROL] = 0x80;
            AssertEqual("set Ctrl for the Untitled document", SetKeyboardState(keys), true);
            AssertEqual("Untitled also handles Ctrl+W", Press(NativeMethods.VK_W), true);
            const uint Close = NativeMethods.WM_CLOSE;
            AssertEqual("Ctrl+W closes Untitled through the normal window message",
                PeekMessageW(out var close, host, Close, Close, 1) && close.hwnd == host, true);

            bool IsDropped() => NativeMethods.SendMessageW(
                combo, NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;
        }
        finally
        {
            SetKeyboardState(originalKeys);
            NativeMethods.DestroyWindow(host);
            GC.KeepAlive(recordClicks);
        }

        IntPtr Control(string name) => (IntPtr)type.GetField(name, Instance)!.GetValue(viewer)!;

        bool Press(int key, bool repeated = false) => (bool)shortcut.Invoke(viewer,
        [new NativeMethods.MSG
        {
            hwnd = NativeMethods.GetFocus(),
            message = NativeMethods.WM_KEYDOWN,
            wParam = new IntPtr(key),
            lParam = new IntPtr(repeated ? NativeMethods.KEYDOWN_PREVIOUS_STATE : 0)
        }])!;

        void AssertMove(int key, IntPtr target)
        {
            AssertEqual("toolbar handles arrow", Press(key), true);
            AssertEqual("toolbar arrow moves to the expected control", NativeMethods.GetFocus(), target);
        }
    }
}
