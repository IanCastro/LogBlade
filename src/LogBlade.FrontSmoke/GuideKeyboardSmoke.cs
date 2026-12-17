using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

internal static partial class Program
{
    private static void RunLogBladeGuideKeyboardNavigation()
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const int MinimumContentWidth = 400;
        Type type = typeof(LogBladeGuideWindow);
        var originalKeys = new byte[256];
        AssertEqual("read guide fixture keyboard state", GetKeyboardState(originalKeys), true);
        var keys = (byte[])originalKeys.Clone();
        IntPtr owner = NativeMethods.CreateWindowExW(
            0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 720, 720,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        AssertEqual("guide fixture creates the owner", owner != IntPtr.Zero, true);

        try
        {
            using var guide = new LogBladeGuideWindow(() => { });
            type.GetMethod("RegisterClass", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);
            type.GetMethod("CreateWindow", Instance)!.Invoke(guide, [owner]);
            IntPtr window = Handle("_hwnd");
            IntPtr title = Handle("_pageTitle");
            IntPtr featureList = Handle("_featureList");
            IntPtr content = Handle("_contentEdit");
            IntPtr back = Handle("_backButton");
            IntPtr fullGuide = Handle("_openFullGuideLink");
            IntPtr close = Handle("_closeButton");
            var links = (List<IntPtr>)type.GetField("_featureLinks", Instance)!.GetValue(guide)!;
            var descriptions = (List<IntPtr>)type.GetField("_featureDescriptions", Instance)!.GetValue(guide)!;
            NativeMethods.MoveWindow(window, -10000, -10000, 680, 640, false);
            NativeMethods.ShowWindow(owner, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.ShowWindow(window, NativeMethods.SW_SHOWNOACTIVATE);
            NativeMethods.SetFocus(links[0]);
            AssertEqual("guide starts on the first feature", NativeMethods.GetFocus(), links[0]);
            int wideDescriptionWidth = Width(descriptions[0]);
            Resize(280, 260);
            AssertEqual("guide resizes below the old minimum", Bounds(window).right - Bounds(window).left, 280);
            AssertEqual("the feature description uses the narrower content width", Width(descriptions[0]) < wideDescriptionWidth, true);
            AssertEqual("the description ends at the content edge", Bounds(descriptions[0]).right, Bounds(links[0]).right);
            AssertEqual("feature list stays above its footer", Bounds(featureList).bottom <= Bounds(fullGuide).top, true);
            AssertEqual("narrow footer actions stack without overlap", Bounds(fullGuide).bottom <= Bounds(close).top, true);
            NativeMethods.SendMessageW(featureList, NativeMethods.WM_MOUSEWHEEL,
                new IntPtr(-NativeMethods.WHEEL_DELTA << 16), IntPtr.Zero);
            AssertEqual("wheel scrolls the short feature list", ScrollOffset(featureList) > 0, true);
            AssertEqual("the narrow feature list keeps its minimum content width", Bounds(links[0]).right - Bounds(links[0]).left, MinimumContentWidth);
            int listVerticalOffset = ScrollOffset(featureList);
            int featureLeft = Bounds(links[0]).left;
            var titleBounds = Bounds(title);
            var footerBounds = Bounds(fullGuide);
            ScrollHorizontally(featureList, NativeMethods.SB_RIGHT);
            AssertEqual("the feature list scrolls right", Bounds(links[0]).left < featureLeft, true);
            AssertEqual("horizontal feature scrolling leaves the vertical offset alone", ScrollOffset(featureList), listVerticalOffset);
            AssertEqual("horizontal feature scrolling leaves the title fixed", Bounds(title), titleBounds);
            AssertEqual("horizontal feature scrolling leaves the footer fixed", Bounds(fullGuide), footerBounds);
            ScrollHorizontally(featureList, NativeMethods.SB_LEFT);
            AssertEqual("the feature list scrolls left", Bounds(links[0]).left, featureLeft);

            NativeMethods.SetFocus(fullGuide);
            AssertHorizontalThreshold(featureList, MinimumContentWidth - 1);
            ScrollHorizontally(featureList, NativeMethods.SB_RIGHT);
            AssertEqual("one pixel of feature overflow can scroll", Bounds(links[0]).left, Bounds(featureList).left - 1);
            AssertHorizontalThreshold(featureList, MinimumContentWidth);
            AssertEqual("widening clears the feature list offset", Bounds(links[0]).left, Bounds(featureList).left);
            AssertHorizontalThreshold(featureList, MinimumContentWidth + 1);
            Resize(280, 260);
            NativeMethods.SetFocus(links[0]);
            NativeMethods.SendMessageW(featureList, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_TOP), IntPtr.Zero);
            AssertEqual("the feature scrollbar can return to the top", ScrollOffset(featureList), 0);
            NativeMethods.SendMessageW(featureList, NativeMethods.WM_COMMAND, IntPtr.Zero, links[1]);
            AssertEqual("click notifications in the scrollable list open the feature", PageTitle(), LogBladeGuideContent.Features[1].Title);
            FocusWith(NativeMethods.VK_BACK, links[1]);
            FocusWith(NativeMethods.VK_UP, links[0]);

            FocusWith(NativeMethods.VK_UP, links[0]);
            for (int i = 1; i < links.Count; i++)
            {
                FocusWith(NativeMethods.VK_DOWN, links[i]);
                AssertEqual("arrow focus reveals the feature link", Bounds(links[i]).top >= Bounds(featureList).top &&
                    Bounds(links[i]).bottom <= Bounds(featureList).bottom, true);
            }

            AssertEqual("guide arrows show keyboard focus", AppTheme.IsKeyboardFocusVisible(links[^1]), true);
            FocusWith(NativeMethods.VK_DOWN, fullGuide);
            FocusWith(NativeMethods.VK_LEFT, fullGuide);
            FocusWith(NativeMethods.VK_RIGHT, close);
            FocusWith(NativeMethods.VK_RIGHT, close);
            FocusWith(NativeMethods.VK_TAB, links[0]);
            AssertEqual("Tab reveals the first feature after wrapping", ScrollOffset(featureList), 0);
            Press(NativeMethods.VK_TAB, shift: true);
            AssertEqual("Shift+Tab wraps back to Close", NativeMethods.GetFocus(), close);
            FocusWith(NativeMethods.VK_LEFT, fullGuide);
            FocusWith(NativeMethods.VK_UP, links[^1]);

            Press(NativeMethods.VK_RETURN, repeated: true);
            AssertEqual("repeated Enter does not open a guide page", PageTitle(), LogBladeGuideContent.PageTitle);
            FocusWith(NativeMethods.VK_UP, links[^2]);
            FocusWith(NativeMethods.VK_RETURN, content);
            AssertEqual("Enter opens the focused feature", PageTitle(), LogBladeGuideContent.Features[^2].Title);
            AssertEqual("narrow feature details have a horizontal scrollbar", HasHorizontalBar(content), true);
            AssertHorizontalReading();
            AssertTextReadingNavigation();

            FocusWith(NativeMethods.VK_TAB, back);
            FocusWith(NativeMethods.VK_RIGHT, close);
            FocusWith(NativeMethods.VK_LEFT, back);
            FocusWith(NativeMethods.VK_UP, content);
            FocusWith(NativeMethods.VK_BACK, links[^2]);
            AssertEqual("Backspace returns to the feature list", PageTitle(), LogBladeGuideContent.PageTitle);
            FocusWith(NativeMethods.VK_BACK, links[^2]);

            FocusWith(NativeMethods.VK_DOWN, links[^1]);
            FocusWith(NativeMethods.VK_DOWN, fullGuide);
            FocusWith(NativeMethods.VK_RETURN, content);
            AssertEqual("Enter opens the full guide", PageTitle(), "Full guide");
            int narrowLineCount = EditValue(NativeMethods.EM_GETLINECOUNT);
            AssertHorizontalThreshold(content, MinimumContentWidth - 1);
            AssertEqual("narrow Full guide widths keep the same line breaks", EditValue(NativeMethods.EM_GETLINECOUNT), narrowLineCount);
            AssertHorizontalThreshold(content, MinimumContentWidth);
            AssertHorizontalThreshold(content, MinimumContentWidth + 1);
            Resize(280, 260);
            AssertHorizontalReading();
            FocusWith(NativeMethods.VK_NEXT, content);
            FocusWith(NativeMethods.VK_RIGHT, content);
            int readingY = TextScroll().y;
            Resize(680, 640);
            AssertEqual("widening hides the Full guide horizontal scrollbar", HasHorizontalBar(content), false);
            AssertEqual("widening clears the text's horizontal offset", TextScroll().x, 0);
            AssertEqual("widening does not reset vertical reading to the top", readingY > 0 && TextScroll().y > 0, true);
            AssertEqual("full guide reflows when widened", EditValue(NativeMethods.EM_GETLINECOUNT) < narrowLineCount, true);
            Resize(280, 260);
            AssertTextReadingNavigation();

            FocusWith(NativeMethods.VK_TAB, back);
            FocusWith(NativeMethods.VK_RETURN, fullGuide);
            FocusWith(NativeMethods.VK_RETURN, content);
            FocusWith(NativeMethods.VK_BACK, fullGuide);
            FocusWith(NativeMethods.VK_RIGHT, close);
            Press(NativeMethods.VK_RETURN);
            AssertEqual("Enter on Close closes the guide", NativeMethods.IsWindow(window), false);

            IntPtr Handle(string name) => (IntPtr)type.GetField(name, Instance)!.GetValue(guide)!;

            void Resize(int width, int height) => NativeMethods.MoveWindow(window, -10000, -10000, width, height, false);

            void AssertHorizontalThreshold(IntPtr body, int width)
            {
                int actual = UsableWidth();
                for (int pass = 0; actual != width && pass < 4; pass++)
                {
                    NativeMethods.RECT outer = Bounds(window);
                    Resize(outer.right - outer.left + width - actual, 260);
                    actual = UsableWidth();
                }

                AssertEqual("guide reaches the requested useful width", actual, width);
                AssertEqual($"guide horizontal scrollbar at {width} px", HasHorizontalBar(body), width < MinimumContentWidth);

                int UsableWidth()
                {
                    NativeMethods.GetClientRect(body, out NativeMethods.RECT client);
                    if (body != content)
                    {
                        return client.right;
                    }

                    NativeMethods.RECT format = default;
                    NativeMethods.SendMessageW(content, NativeMethods.EM_GETRECT, IntPtr.Zero, ref format);
                    return Math.Min(client.right, format.right) - format.left;
                }
            }

            static bool HasHorizontalBar(IntPtr control) =>
                (NativeMethods.GetWindowLongPtrW(control, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.WS_HSCROLL) != 0;

            static void ScrollHorizontally(IntPtr control, int command) =>
                NativeMethods.SendMessageW(control, NativeMethods.WM_HSCROLL, new IntPtr(command), IntPtr.Zero);

            NativeMethods.POINT TextScroll()
            {
                NativeMethods.POINT position = default;
                NativeMethods.SendMessageW(content, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref position);
                return position;
            }

            static NativeMethods.RECT Bounds(IntPtr control)
            {
                NativeMethods.GetWindowRect(control, out NativeMethods.RECT rect);
                return rect;
            }

            static int Width(IntPtr control)
            {
                NativeMethods.RECT rect = Bounds(control);
                return rect.right - rect.left;
            }

            static int ScrollOffset(IntPtr control)
            {
                NativeMethods.SCROLLINFO scroll = new()
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                    fMask = NativeMethods.SIF_POS
                };
                AssertEqual("read guide scroll offset", NativeMethods.GetScrollInfo(control, NativeMethods.SB_VERT, ref scroll), true);
                return scroll.nPos;
            }

            int EditValue(int message, IntPtr wParam = default) =>
                NativeMethods.SendMessageW(content, (uint)message, wParam, IntPtr.Zero).ToInt32();

            int FirstLine() => EditValue(NativeMethods.EM_GETFIRSTVISIBLELINE);

            (int Start, int End) Selection()
            {
                NativeMethods.SendMessageW(content, NativeMethods.EM_GETSEL, out int first, out int last);
                return (first, last);
            }

            void AssertHorizontalReading()
            {
                var caret = Selection();
                FocusWith(NativeMethods.VK_RIGHT, content);
                AssertEqual("Right scrolls guide text without moving the caret", TextScroll().x > 0 && Selection() == caret, true);
                FocusWith(NativeMethods.VK_LEFT, content);
                AssertEqual("Left scrolls back without moving the caret", TextScroll().x == 0 && Selection() == caret, true);
            }

            void AssertTextReadingNavigation()
            {
                var caret = Selection();
                int top = ScrollOffset(content);
                FocusWith(NativeMethods.VK_DOWN, content);
                AssertEqual("Down scrolls without moving the caret", ScrollOffset(content) > top && Selection() == caret, true);
                FocusWith(NativeMethods.VK_UP, content);
                AssertEqual("Up scrolls back without moving the caret", ScrollOffset(content) == top && Selection() == caret, true);
                Press(NativeMethods.VK_NEXT);
                int pageDown = ScrollOffset(content);
                AssertEqual("Page Down scrolls without changing the selection", pageDown > top && Selection() == caret, true);
                Press(NativeMethods.VK_PRIOR);
                AssertEqual("Page Up scrolls back without changing the selection", ScrollOffset(content) < pageDown && Selection() == caret, true);
                Press(NativeMethods.VK_RIGHT, shift: true);
                AssertEqual("Shift+Right cannot select text in reading mode", Selection(), caret);

                FocusWith(NativeMethods.VK_DOWN, content);
                StartKeyboardSelection();
                Press(NativeMethods.VK_RETURN, repeated: true);
                Press(NativeMethods.VK_RIGHT, shift: true);
                AssertEqual("Shift+Right selects after Enter", Selection().End > Selection().Start, true);
                int beforeExit = ScrollOffset(content);
                FocusWith(NativeMethods.VK_ESCAPE, content);
                Press(NativeMethods.VK_ESCAPE, repeated: true);
                AssertEqual("Esc exits selection without closing or scrolling", NativeMethods.IsWindow(window) && ScrollOffset(content) == beforeExit, true);
                AssertReadingDown();

                StartKeyboardSelection();
                beforeExit = ScrollOffset(content);
                FocusWith(NativeMethods.VK_RETURN, content);
                AssertEqual("Enter exits selection without scrolling", ScrollOffset(content), beforeExit);
                AssertReadingDown();

                StartKeyboardSelection();
                FocusWith(NativeMethods.VK_TAB, back);
                Press(NativeMethods.VK_TAB, shift: true);
                AssertEqual("Shift+Tab still returns to the content", NativeMethods.GetFocus(), content);
                AssertReadingDown();
                StartKeyboardSelection();
                Press(NativeMethods.VK_TAB, shift: true);
                AssertEqual("Shift+Tab from selection moves focus to Close", NativeMethods.GetFocus(), close);
                FocusWith(NativeMethods.VK_UP, content);
                AssertReadingDown();

                Press(NativeMethods.VK_A, control: true);
                var all = Selection();
                AssertEqual("Ctrl+A still selects guide text", all.Start == 0 && all.End > 0, true);
                NativeMethods.SendMessageW(content, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_TOP), IntPtr.Zero);
                var mousePoint = new IntPtr(20 | (12 << 16));
                NativeMethods.SendMessageW(content, NativeMethods.WM_LBUTTONDBLCLK, new IntPtr(1), mousePoint);
                NativeMethods.SendMessageW(content, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, mousePoint);
                var mouseSelection = Selection();
                AssertEqual("the mouse can select without Enter", mouseSelection.End > mouseSelection.Start && mouseSelection != all, true);
            }

            void StartKeyboardSelection()
            {
                int firstLine = FirstLine();
                int firstCharacter = EditValue(NativeMethods.EM_LINEINDEX, new IntPtr(firstLine));
                FocusWith(NativeMethods.VK_RETURN, content);
                AssertEqual("Enter sets the caret in the current visible text", Selection(), (firstCharacter, firstCharacter));
                AssertEqual("entering selection does not jump to the start", FirstLine(), firstLine);
            }

            void AssertReadingDown()
            {
                int before = ScrollOffset(content);
                var selection = Selection();
                FocusWith(NativeMethods.VK_DOWN, content);
                AssertEqual("leaving selection restores Down scrolling", ScrollOffset(content) > before && Selection() == selection, true);
            }

            string PageTitle()
            {
                var value = new StringBuilder(200);
                NativeMethods.GetWindowTextW(title, value, value.Capacity);
                return value.ToString();
            }

            void FocusWith(int key, IntPtr expected)
            {
                Press(key);
                IntPtr actual = NativeMethods.GetFocus();
                if (actual != expected)
                {
                    AssertEqual($"Guide '{PageTitle()}', key 0x{key:X2}: expected {ControlName(expected)}, " +
                        $"got {ControlName(actual)} (active window: {NativeMethods.GetActiveWindow()})", actual, expected);
                }
            }

            string ControlName(IntPtr control)
            {
                if (control == IntPtr.Zero) return "no focus";
                if (control == content) return "text";
                if (control == fullGuide) return "Open full guide";
                if (control == back) return "Back";
                if (control == close) return "Close";
                int index = links.IndexOf(control);
                return index >= 0 ? LogBladeGuideContent.Features[index].Title : "other control";
            }

            void Press(int key, bool repeated = false, bool control = false, bool shift = false)
            {
                keys[NativeMethods.VK_CONTROL] = control ? (byte)0x80 : (byte)0;
                keys[NativeMethods.VK_SHIFT] = shift ? (byte)0x80 : (byte)0;
                keys[NativeMethods.VK_MENU] = 0;
                AssertEqual("set guide fixture keyboard state", SetKeyboardState(keys), true);
                NativeMethods.SendMessageW(NativeMethods.GetFocus(), NativeMethods.WM_KEYDOWN, new IntPtr(key),
                    new IntPtr(repeated ? NativeMethods.KEYDOWN_PREVIOUS_STATE : 0));
                while (NativeMethods.IsWindow(window) &&
                    (PeekMessageW(out var message, window, NativeMethods.WM_COMMAND, NativeMethods.WM_COMMAND, 1) ||
                        PeekMessageW(out message, window, NativeMethods.WM_CLOSE, NativeMethods.WM_CLOSE, 1)))
                {
                    NativeMethods.DispatchMessageW(ref message);
                }
            }
        }
        finally
        {
            NativeMethods.DestroyWindow(owner);
            SetKeyboardState(originalKeys);
        }
    }
}
