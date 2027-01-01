using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

internal static partial class Program
{
    // These windows have their own message loop with IsDialogMessageW, or keys with their own tests.
    private static readonly string[] s_windowsWithOtherKeys =
    [
        nameof(ColumnListsWindow), nameof(DetachedFilterWindow), nameof(ExportOptionsWindow), nameof(HighlightRuleManagerWindow),
        nameof(ParserStageEditorWindow), nameof(RuleEditorWindow), nameof(RuleManagerWindow), nameof(ThemeEditorWindow),
        nameof(ViewerWindow), nameof(ViewportPaneWindow)
    ];

    // Every window that stays open beside the main one has the same Tab, Enter and Esc.
    private static void RunWindowKeys()
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const nuint CaptureId = 99;
        const int HideFocus = 1 | (NativeMethods.UISF_HIDEFOCUS << 16); // UIS_SET
        var tested = new HashSet<string>();
        var clicked = new List<IntPtr>();
        int closeRequests = 0;
        NativeMethods.SubclassProc capture = (hwnd, message, wParam, lParam, _, _) =>
        {
            switch (message)
            {
                case NativeMethods.WM_COMMAND when NativeMethods.HighWord(wParam) == NativeMethods.BN_CLICKED:
                    clicked.Add(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_CLOSE:
                    closeRequests++;
                    return IntPtr.Zero;
                default:
                    return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }
        };

        using TableProjectedViewport table = TableViewport(MemorySource("35=D|55=PETR4|"), TableRule("35"));
        table.ReadFromPercentage(0d, 1);
        using var details = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), lineHeight: 16, charWidth: 8, _ => { });
        var bounds = new NativeMethods.RECT { left = 100, top = 100, right = 600, bottom = 500 };
        details.Create(IntPtr.Zero, bounds);
        details.Update(table, table.CurrentRowSelectionKeys[0], fileVersion: 0);
        details.Open(bounds);
        AssertKeys("row details", details);

        using var reference = new TextReferenceWindow("Reference", "first\r\nsecond", () => { });
        reference.Show(IntPtr.Zero);
        AssertKeys("text reference", reference);

        IntPtr text = GetControls(Handle(reference))[0];
        NativeMethods.SetFocus(text);
        Press(NativeMethods.VK_A, control: true);
        NativeMethods.SendMessageW(text, NativeMethods.EM_GETSEL, out int first, out int last);
        AssertEqual("Ctrl+A selects the reference", (first, last), (0, "first\r\nsecond".Length));

        using var guide = new LogBladeGuideWindow(() => { });
        guide.Show(IntPtr.Zero);
        AssertKeys("guide features", guide);
        var links = (List<IntPtr>)typeof(LogBladeGuideWindow).GetField("_featureLinks", Instance)!.GetValue(guide)!;
        NativeMethods.SendMessageW(Handle(guide), NativeMethods.WM_COMMAND, IntPtr.Zero, links[0]);
        AssertKeys("guide text", guide);

        AssertOtherControlsReceiveEnter();

        // A new window must be tested here, or be in the list above if it has other keys.
        IEnumerable<string> windows = typeof(ViewerWindow).Assembly.GetTypes()
            .Where(type => type.IsClass && type.Name.EndsWith("Window", StringComparison.Ordinal)).Select(type => type.Name);
        AssertEqual("every window has tested keys", Join(windows.Order(StringComparer.Ordinal)),
            Join(tested.Concat(s_windowsWithOtherKeys).Order(StringComparer.Ordinal)));

        // The same keys without the capture.
        NativeMethods.SetFocus(details.TextButton);
        foreach (bool hidden in new[] { true, false })
        {
            Press(NativeMethods.VK_RETURN);
            AssertEqual("Enter hides and shows the text of the row details", (details.TextHidden, NativeMethods.IsWindowVisible(details.TextEdit)), (hidden, !hidden));
            Press(NativeMethods.VK_TAB);
            AssertEqual("Tab skips the hidden text", NativeMethods.GetFocus(), hidden ? details.FieldsPane.Hwnd : details.TextEdit);
            NativeMethods.SetFocus(details.TextButton);
        }

        foreach (IDisposable window in new IDisposable[] { details, reference, guide })
        {
            IntPtr hwnd = Handle(window);
            NativeMethods.SetFocus(GetControls(hwnd)[^1]);
            Press(NativeMethods.VK_ESCAPE);
            AssertEqual($"Esc closes {window.GetType().Name}", NativeMethods.IsWindow(hwnd), false);
        }

        GC.KeepAlive(capture);

        void AssertKeys(string name, IDisposable window)
        {
            tested.Add(window.GetType().Name);
            IntPtr hwnd = Handle(window);
            IntPtr[] controls = GetControls(hwnd);
            AssertEqual(name + ": more than one control", controls.Length > 1, true);
            AssertEqual(name + ": capture", NativeMethods.SetWindowSubclass(hwnd, capture, CaptureId, 0), true);

            NativeMethods.SendMessageW(hwnd, NativeMethods.WM_CHANGEUISTATE, new IntPtr(HideFocus), IntPtr.Zero);
            AssertEqual(name + ": the focus starts hidden", AppTheme.IsKeyboardFocusVisible(controls[0]), false);
            NativeMethods.SetFocus(controls[0]);
            var order = new List<IntPtr>();
            do
            {
                Press(NativeMethods.VK_TAB);
                order.Add(NativeMethods.GetFocus());
            }
            while (order[^1] != controls[0] && order.Count <= controls.Length);

            AssertEqual(name + ": Tab visits every control once and returns", Join(order.Order()), Join(controls.Order()));
            AssertEqual(name + ": Tab shows the focus", AppTheme.IsKeyboardFocusVisible(controls[0]), true);
            foreach (IntPtr expected in order[..^1].AsEnumerable().Reverse().Append(controls[0]))
            {
                Press(NativeMethods.VK_TAB, shift: true);
                AssertEqual(name + ": Shift+Tab visits the controls in reverse", NativeMethods.GetFocus(), expected);
            }

            foreach (IntPtr control in controls)
            {
                string label = $"{name}, control {Array.IndexOf(controls, control)}";
                NativeMethods.SetFocus(control);
                Press(NativeMethods.VK_TAB, control: true);
                AssertEqual(label + ": Ctrl+Tab keeps the focus", NativeMethods.GetFocus(), control);

                if (IsButton(control))
                {
                    NativeMethods.SendMessageW(hwnd, NativeMethods.WM_CHANGEUISTATE, new IntPtr(HideFocus), IntPtr.Zero);
                    AssertClicks(label + ": Enter clicks the button", control, () => Press(NativeMethods.VK_RETURN));
                    AssertEqual(label + ": Enter shows the focus", AppTheme.IsKeyboardFocusVisible(control), true);
                    AssertClicks(label + ": holding Enter clicks once", null, () => Press(NativeMethods.VK_RETURN, repeated: true));
                    AssertClicks(label + ": Ctrl+Enter does not click", null, () => Press(NativeMethods.VK_RETURN, control: true));
                    AssertClicks(label + ": Shift+Enter does not click", null, () => Press(NativeMethods.VK_RETURN, shift: true));
                }

                closeRequests = 0;
                AssertClicks(label + ": Esc does not click", null, () => Press(NativeMethods.VK_ESCAPE));
                AssertEqual(label + ": Esc closes the window", closeRequests, 1);
            }

            NativeMethods.RemoveWindowSubclass(hwnd, capture, CaptureId);
        }

        static void AssertOtherControlsReceiveEnter()
        {
            IntPtr window = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_POPUP, 0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            IntPtr control = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_CHILD | NativeMethods.WS_TABSTOP, 0, 0, 1, 1,
                window, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            var keys = new List<IntPtr>();
            NativeMethods.SubclassProc record = (hwnd, message, wParam, lParam, _, _) =>
            {
                if (message == NativeMethods.WM_KEYDOWN)
                {
                    keys.Add(wParam);
                }

                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            };
            NativeMethods.SetWindowSubclass(control, record, CaptureId, 0);
            WindowKeys.Attach(window);
            WithModifiers(control: false, alt: false, shift: false, () =>
                NativeMethods.SendMessageW(control, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_RETURN), IntPtr.Zero));
            AssertEqual("a control that is not a button receives Enter", Join(keys), NativeMethods.VK_RETURN.ToString());
            NativeMethods.DestroyWindow(window);
            GC.KeepAlive(record);
        }

        void AssertClicks(string label, IntPtr? expected, Action press)
        {
            clicked.Clear();
            press();
            AssertEqual(label, Join(clicked), expected?.ToString() ?? string.Empty);
        }

        static string Join<T>(IEnumerable<T> values) => string.Join(' ', values);

        static IntPtr Handle(IDisposable window) => (IntPtr)window.GetType().GetField("_hwnd", Instance)!.GetValue(window)!;

        static IntPtr[] GetControls(IntPtr window)
        {
            var controls = new List<IntPtr>();
            NativeMethods.EnumChildWindows(window, (control, _) =>
            {
                if ((NativeMethods.GetWindowLongPtrW(control, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.WS_TABSTOP) != 0 &&
                    NativeMethods.IsWindowVisible(control) && NativeMethods.IsWindowEnabled(control))
                {
                    controls.Add(control);
                }

                return true;
            }, IntPtr.Zero);
            return [.. controls];
        }

        static bool IsButton(IntPtr control)
        {
            var name = new char[16];
            return new string(name, 0, NativeMethods.GetClassNameW(control, name, name.Length)).Equals("Button", StringComparison.OrdinalIgnoreCase);
        }

        // Sent to the control, because the message loop of another window can be running.
        static void Press(int key, bool repeated = false, bool control = false, bool shift = false) => WithModifiers(control, alt: false, shift, () =>
        {
            NativeMethods.SendMessageW(NativeMethods.GetFocus(), NativeMethods.WM_KEYDOWN, new IntPtr(key),
                new IntPtr(repeated ? NativeMethods.KEYDOWN_PREVIOUS_STATE : 0));
            while (PeekMessageW(out NativeMethods.MSG message, IntPtr.Zero, 0, 0, removeMessage: 1))
            {
                NativeMethods.DispatchMessageW(ref message);
            }
        });
    }
}
