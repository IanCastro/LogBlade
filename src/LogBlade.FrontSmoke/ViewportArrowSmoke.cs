using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static partial class Program
{
    private static void RunViewportArrowNavigation()
    {
        string[] rows = Enumerable.Range(0, 24).Select(i => $"match tag {i} " + new string('x', 180)).ToArray();
        LogContentSource source = LogContentSource.FromMemory("arrows", Encoding.UTF8.GetBytes(string.Join("\r\n", rows)));
        TestPane(grid: false);
        TestPane(grid: true);

        void TestPane(bool grid)
        {
            string label = grid ? "results" : "main viewer";
            IntPtr instance = NativeMethods.GetModuleHandleW(null);
            IntPtr host = NativeMethods.CreateWindowExW(
                0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW, -10000, -10000, 400, 240,
                IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            AssertEqual($"{label} host created", host != IntPtr.Zero, true);
            try
            {
                int activations = 0;
                using var pane = new ViewportPaneWindow(
                    NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                    onRowActivated: grid ? (_, _) => activations++ : null);
                pane.Create(host, instance);
                pane.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);
                ProjectedViewport reader = grid
                    ? new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                        new SearchOptions("match (?<group>tag)", UseRegex: true, IgnoreCase: false)))
                    : new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
                int visibleLines = Math.Max(1, pane.VisibleDataLineCount - (grid ? 1 : 0));
                reader.ReadFromPercentage(0d, visibleLines);
                pane.SetReader(reader, visibleLines);
                ViewportRowSelectionKey first = FirstKey();
                ViewportRowSelectionKey endTop;
                using (IViewportReader endReader = reader.CloneForWorker())
                {
                    endReader.ReadFromPercentage(100d, pane.VisibleDataLineCount);
                    endTop = ((ISelectableViewportReader)endReader).CurrentRowSelectionKeys[0];
                }

                Press(NativeMethods.VK_END);
                int rightEdge = pane.CaptureSessionView()!.HorizontalOffset;
                AssertEqual($"{label} has horizontal scrolling", rightEdge > 1, true);
                Press(NativeMethods.VK_HOME);

                Press(NativeMethods.VK_DOWN);
                AssertEqual($"{label} first arrow selects first row", SelectedKey(), first);
                Press(NativeMethods.VK_DOWN);
                ViewportRowSelectionKey second = ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys[1];
                AssertEqual($"{label} Down selects second row", SelectedKey(), second);
                AssertEqual($"{label} selection does not scroll a visible row", FirstKey(), first);
                Press(NativeMethods.VK_UP);
                AssertEqual($"{label} Up returns to first row", SelectedKey(), first);

                int beforeScroll = activations;
                Press(NativeMethods.VK_RIGHT, alt: true);
                AssertEqual($"{label} Alt+Right scrolls one column", pane.CaptureSessionView()!.HorizontalOffset, 1);
                Press(NativeMethods.VK_LEFT, alt: true);
                AssertEqual($"{label} Alt+Left scrolls back", pane.CaptureSessionView()!.HorizontalOffset, 0);
                Press(NativeMethods.VK_DOWN, alt: true);
                WaitForTop(second);
                AssertEqual($"{label} Alt+Down preserves selected row", SelectedKey(), first);
                Press(NativeMethods.VK_UP, alt: true);
                WaitForTop(first);
                AssertEqual($"{label} Alt scroll does not activate results", activations, beforeScroll);
                AssertEdgeScroll(AssertFirstSelection);
                AssertEdgeScroll(AssertFirstSelection, altAsKeyDown: true);
                AssertHorizontalWheel();
                AssertPageScroll(AssertFirstSelection);
                AssertPageScroll(AssertFirstSelection, altAsKeyDown: true);
                AssertPageBoundaries();
                AssertPlainPages();
                AssertShiftPages();
                Press(NativeMethods.VK_HOME);

                Press(NativeMethods.VK_RIGHT);
                int rightOffset = pane.CaptureSessionView()!.HorizontalOffset;
                if (grid)
                {
                    AssertEqual("Right reveals the end of Text without leaving it", SelectedColumn(), 1);
                    AssertEqual("Right scrolls to the end of the wide Text column", rightOffset > 1, true);
                    Press(NativeMethods.VK_RIGHT);
                    AssertEqual("the next Right selects the capture cell", SelectedColumn(), 2);
                }
                else
                {
                    AssertEqual($"{label} Right scrolls one character without Alt", rightOffset, 1);
                }

                AssertEqual($"{label} Right does not select another row", SelectedKey(), first);
                Press(NativeMethods.VK_LEFT);
                if (!grid)
                {
                    AssertEqual($"{label} Left scrolls back without Alt", pane.CaptureSessionView()!.HorizontalOffset, 0);
                }

                AssertControlHorizontalArrows();
                Press(NativeMethods.VK_HOME);

                int x = grid ? 65 : 12;
                int y = grid ? 20 : 4;
                var point = new IntPtr(x | (y << 16));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDBLCLK, IntPtr.Zero, point);
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                AssertTextSelected();
                if (!grid)
                {
                    Press(NativeMethods.VK_RIGHT);
                    AssertTextSelected();
                    Press(NativeMethods.VK_LEFT);
                    AssertTextSelected();
                }

                AssertEdgeScroll(AssertTextSelected);
                AssertEdgeScroll(AssertTextSelected, altAsKeyDown: true);
                AssertPageScroll(AssertTextSelected);
                Press(NativeMethods.VK_RIGHT, alt: true);
                AssertTextSelected();
                Press(NativeMethods.VK_DOWN, alt: true);
                WaitForTop(second);
                AssertTextSelected();

                var visibleRows = ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys;
                ViewportRowSelectionKey third = visibleRows[1];
                ViewportRowSelectionKey previousLast = visibleRows[^1];
                for (int i = 0; i < visibleRows.Count; i++)
                {
                    Press(NativeMethods.VK_DOWN);
                }

                AssertEqual($"{label} selects through the last visible row", SelectedKey(), previousLast);
                Press(NativeMethods.VK_DOWN);
                WaitForTop(third);
                AssertEqual($"{label} selects the newly revealed row", SelectedKey().CompareTo(previousLast) > 0, true);

                if (grid)
                {
                    AssertWideColumnTraversal();
                    AssertHiddenCaptureCopy();
                }
                else
                {
                    AssertLongLinePaging();
                }

                AssertPagingDuringShrink();

                void AssertHiddenCaptureCopy()
                {
                    var results = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                        new SearchOptions(@"match (?<group>tag \d+)", UseRegex: true, IgnoreCase: false)));
                    results.ReadFromRowOrdinal(0, pane.VisibleDataLineCount);
                    pane.SetReader(results, pane.VisibleDataLineCount);
                    const int TextWidth = 80;
                    pane.RestoreSessionPresentation(new SavedViewportState
                    {
                        ColumnHeaders = [.. results.ColumnHeaders],
                        ColumnWidths = [4, TextWidth, 64],
                        HorizontalOffset = TextWidth
                    });

                    var capturePoint = new IntPtr(40 | (20 << 16));
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDBLCLK, IntPtr.Zero, capturePoint);
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, capturePoint);
                    AssertTextSelected();
                    AssertEqual("copy reads the visible selected word", pane.TryGetTextSelectionForClipboard(false, out string visible), true);
                    AssertEqual("copy includes only part of the capture", visible, "tag");

                    for (int step = 0; step < TextWidth; step++)
                    {
                        Press(NativeMethods.VK_LEFT, alt: true);
                    }

                    AssertHorizontallyHidden("Alt+Left");
                    AssertCapturePayload("Alt+Left");
                    int wheelDelta = ((TextWidth + 2) / 3) * NativeMethods.WHEEL_DELTA;
                    Wheel(-wheelDelta, control: true);
                    AssertEqual("Ctrl+wheel down reveals the capture again", pane.CaptureSessionView()!.HorizontalOffset >= TextWidth, true);
                    Wheel(wheelDelta, control: true);
                    AssertHorizontallyHidden("Ctrl+wheel up");
                    AssertCapturePayload("Ctrl+wheel up");

                    Wheel(-wheelDelta, control: true);
                    var visibleKeys = ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys;
                    ViewportRowSelectionKey captureRow = visibleKeys[0];
                    ViewportRowSelectionKey next = visibleKeys[1];
                    Press(NativeMethods.VK_DOWN, alt: true);
                    WaitForTop(next);
                    AssertCaptureOffscreen("Alt+Down");
                    AssertCapturePayload("Alt+Down");
                    Press(NativeMethods.VK_UP, alt: true);
                    WaitForTop(captureRow);

                    ViewportRowSelectionKey pageTop = PageDownTop();
                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForTop(pageTop);
                    AssertCaptureOffscreen("Alt+PgDown");
                    AssertCapturePayload("Alt+PgDown");
                    Press(NativeMethods.VK_HOME);
                    AssertEqual("clearing the selection releases the hidden capture",
                        pane.TryGetTextSelectionForClipboard(true, out _), false);

                    void AssertHorizontallyHidden(string action)
                    {
                        NativeMethods.GetClientRect(pane.Hwnd, out NativeMethods.RECT bounds);
                        AssertEqual("the capture is entirely to the right of the viewport", TextWidth * 8 >= bounds.right, true);
                        AssertEqual(action + " hides the capture at the left edge", pane.CaptureSessionView()!.HorizontalOffset, 0);
                    }

                    void AssertCaptureOffscreen(string action) => AssertEqual(action + " unloads the selected row",
                        ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(captureRow), false);

                    void AssertCapturePayload(string action)
                    {
                        AssertTextSelected();
                        ViewportRowSelectionKey top = FirstKey();
                        int horizontalOffset = pane.CaptureSessionView()!.HorizontalOffset;
                        AssertEqual("Ctrl+C can build text for the hidden capture", pane.TryGetTextSelectionForClipboard(false, out string hidden), true);
                        AssertEqual(action + " keeps the selected text", hidden, visible);
                        AssertEqual("Ctrl+Shift+C can build text with the hidden capture header",
                            pane.TryGetTextSelectionForClipboard(true, out string withHeader), true);
                        AssertEqual("the copied header belongs to the capture", withHeader, "group\r\ntag");
                        AssertEqual("copy leaves the horizontal position alone", pane.CaptureSessionView()!.HorizontalOffset, horizontalOffset);
                        AssertEqual("copy leaves the row position alone", FirstKey(), top);
                        AssertTextSelected();
                    }
                }

                void AssertPagingDuringShrink()
                {
                    const int TallLines = 12;
                    const int ShortLines = 4;
                    const int OriginIndex = 8;
                    NativeMethods.GetWindowRect(pane.Hwnd, out NativeMethods.RECT bounds);
                    int height = bounds.bottom - bounds.top;

                    foreach (int key in new[] { NativeMethods.VK_PRIOR, NativeMethods.VK_NEXT })
                    {
                        ProjectedViewport fresh = grid
                            ? new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                                new SearchOptions("match (?<group>tag)", UseRegex: true, IgnoreCase: false)))
                            : new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
                        fresh.ReadFromPercentage(0d, TallLines);
                        int targetIndex = OriginIndex + (key == NativeMethods.VK_PRIOR ? -ShortLines : ShortLines);
                        ViewportRowSelectionKey tallFirst = fresh.CurrentRowSelectionKeys[0];
                        ViewportRowSelectionKey origin = fresh.CurrentRowSelectionKeys[OriginIndex];
                        ViewportRowSelectionKey expectedTop = fresh.CurrentRowSelectionKeys[targetIndex - (ShortLines - 1)];
                        ViewportRowSelectionKey expected;
                        using (IViewportReader all = fresh.CloneForWorker())
                        {
                            all.ReadFromPercentage(0d, rows.Length);
                            expected = ((ISelectableViewportReader)all).CurrentRowSelectionKeys[targetIndex];
                        }

                        ResizeTo(TallLines);
                        WaitForViewportIdle();
                        pane.SetReader(fresh, TallLines);
                        WaitForTop(tallFirst);
                        for (int i = 0; i <= OriginIndex; i++)
                        {
                            Press(NativeMethods.VK_DOWN);
                        }

                        AssertEqual($"{label} starts paging from line nine", SelectedKey(), origin);
                        ResizeTo(ShortLines);
                        AssertEqual($"{label} reader still has the taller page", pane.Reader!.CurrentRows.Count, TallLines);
                        Press(key);
                        WaitForTop(expectedTop);
                        AssertEqual($"{label} moves exactly four lines from the original selection after shrink", SelectedKey(), expected);
                        AssertEqual($"{label} keeps the destination visible after shrink",
                            ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(expected), true);
                    }

                    void ResizeTo(int dataLines)
                    {
                        height += (dataLines - pane.VisibleDataLineCount) * 16;
                        pane.SetBounds(new NativeMethods.RECT { right = 320, bottom = height }, visible: true);
                        AssertEqual($"{label} shows requested data lines", pane.VisibleDataLineCount, dataLines);
                    }
                }

                void AssertWideColumnTraversal()
                {
                    var results = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                        new SearchOptions(@"match (?<wide>tag) (?<tail>\d+)", UseRegex: true, IgnoreCase: false)));
                    results.ReadFromRowOrdinal(0, pane.VisibleDataLineCount);
                    pane.SetReader(results, pane.VisibleDataLineCount);
                    const int WideStart = 20;
                    const int WideWidth = 100;
                    pane.RestoreSessionPresentation(new SavedViewportState
                    {
                        ColumnHeaders = [.. results.ColumnHeaders],
                        ColumnWidths = [4, WideStart, WideWidth, 16]
                    });

                    NativeMethods.SCROLLINFO horizontal = new()
                    {
                        cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                        fMask = NativeMethods.SIF_PAGE
                    };
                    AssertEqual("read results horizontal viewport width", NativeMethods.GetScrollInfo(pane.Hwnd, NativeMethods.SB_HORZ, ref horizontal), true);
                    int endOffset = WideStart + WideWidth - (int)horizontal.nPage;
                    Press(NativeMethods.VK_DOWN);
                    ViewportRowSelectionKey row = SelectedKey();
                    int beforeTraversal = activations;

                    Press(NativeMethods.VK_RIGHT);
                    AssertCell(2, WideStart, "entering from the left shows the start");
                    Press(NativeMethods.VK_RIGHT, alt: true);
                    AssertCell(2, WideStart + 1, "manual right scroll keeps the selected cell");
                    Press(NativeMethods.VK_RIGHT);
                    AssertCell(2, endOffset, "Right shows the hidden end without leaving the cell");
                    Press(NativeMethods.VK_RIGHT);
                    AssertEqual("the next Right selects the neighboring column", SelectedColumn(), 3);
                    Press(NativeMethods.VK_LEFT);
                    AssertCell(2, endOffset, "entering from the right still shows the end");
                    Press(NativeMethods.VK_LEFT, alt: true);
                    AssertCell(2, endOffset - 1, "manual left scroll keeps the selected cell");
                    Press(NativeMethods.VK_LEFT);
                    AssertCell(2, WideStart, "Left shows the hidden start without leaving the cell");
                    Press(NativeMethods.VK_LEFT);
                    AssertCell(1, 0, "the next Left selects the neighboring column");
                    AssertEqual("horizontal navigation does not activate results", activations, beforeTraversal);

                    void AssertCell(int column, int offset, string scenario)
                    {
                        AssertEqual(scenario + ": column", SelectedColumn(), column);
                        AssertEqual(scenario + ": row", SelectedKey(), row);
                        AssertEqual(scenario + ": scroll offset", pane.CaptureSessionView()!.HorizontalOffset, offset);
                    }
                }

                void AssertFirstSelection()
                {
                    AssertEqual($"{label} scrolling preserves selected row", SelectedKey(), first);
                    if (grid)
                    {
                        AssertEqual("scrolling preserves the selected grid column", SelectedColumn(), 1);
                    }
                }

                void AssertHorizontalWheel()
                {
                    const int Notch = NativeMethods.WHEEL_DELTA;
                    const int HalfNotch = Notch / 2;
                    IntPtr originalFocus = NativeMethods.GetFocus();
                    int beforeWheel = activations;

                    Wheel(-HalfNotch, control: true);
                    AssertOffset(0, "partial Ctrl+wheel does not scroll yet");
                    Wheel(-HalfNotch, control: true);
                    AssertOffset(3, "partial Ctrl+wheel deltas accumulate to one notch right");
                    Wheel(-Notch, control: true);
                    AssertOffset(6, "Ctrl+wheel down scrolls right");
                    Wheel(Notch, control: true);
                    AssertOffset(3, "Ctrl+wheel up scrolls left");
                    Wheel(Notch * 2, control: true);
                    AssertOffset(0, "Ctrl+wheel stops at the left edge");
                    AssertEqual($"{label} Ctrl+wheel does not scroll vertically", FirstKey(), first);

                    Wheel(-HalfNotch, control: true);
                    ViewportRowSelectionKey threeRowsDown = ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys[3];
                    Wheel(-Notch, control: false);
                    WaitForTop(threeRowsDown);
                    AssertOffset(0, "ordinary wheel still scrolls vertically");
                    Wheel(Notch, control: false);
                    WaitForTop(first);
                    Wheel(-HalfNotch, control: true);
                    AssertOffset(0, "ordinary wheel interrupts horizontal accumulation");
                    Wheel(HalfNotch, control: true);

                    Press(NativeMethods.VK_RIGHT, alt: true, control: true);
                    Press(NativeMethods.VK_LEFT, alt: true);
                    Wheel(-Notch, control: true);
                    AssertOffset(rightEdge, "Ctrl+wheel stops at the right edge");
                    AssertEqual($"{label} wheel navigation does not change focus", NativeMethods.GetFocus(), originalFocus);
                    AssertEqual($"{label} wheel navigation does not activate results", activations, beforeWheel);
                    AssertFirstSelection();
                    Press(NativeMethods.VK_LEFT, alt: true, control: true);

                    void AssertOffset(int expected, string message) =>
                        AssertEqual($"{label} {message}", pane.CaptureSessionView()!.HorizontalOffset, expected);
                }

                void AssertEdgeScroll(Action assertSelection, bool altAsKeyDown = false)
                {
                    int beforeJump = activations;
                    string message = altAsKeyDown ? "WM_KEYDOWN" : "WM_SYSKEYDOWN";
                    Press(NativeMethods.VK_DOWN, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(endTop);
                    assertSelection();
                    Press(NativeMethods.VK_UP, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(first);
                    assertSelection();
                    Press(NativeMethods.VK_RIGHT, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    AssertEqual($"{label} {message} Alt+Ctrl+Right goes to the right edge", pane.CaptureSessionView()!.HorizontalOffset, rightEdge);
                    assertSelection();
                    Press(NativeMethods.VK_LEFT, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    AssertEqual($"{label} {message} Alt+Ctrl+Left goes to the left edge", pane.CaptureSessionView()!.HorizontalOffset, 0);
                    assertSelection();
                    AssertEqual($"{label} {message} Alt+Ctrl scroll does not activate results", activations, beforeJump);
                }

                ViewportRowSelectionKey PageDownTop()
                {
                    using IViewportReader page = pane.Reader!.CloneForWorker();
                    page.ReadNext(pane.VisibleDataLineCount);
                    return ((ISelectableViewportReader)page).CurrentRowSelectionKeys[0];
                }

                void AssertPageScroll(Action assertSelection, bool altAsKeyDown = false)
                {
                    IntPtr focus = NativeMethods.GetFocus();
                    int beforeScroll = activations;
                    int horizontalOffset = pane.CaptureSessionView()!.HorizontalOffset;
                    ViewportRowSelectionKey pageTop = PageDownTop();
                    AssertEqual($"{label} can scroll down by a page", pageTop.CompareTo(first) > 0, true);
                    Press(NativeMethods.VK_NEXT, alt: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(pageTop);
                    assertSelection();

                    Press(NativeMethods.VK_PRIOR, control: true);
                    AssertEqual($"{label} Ctrl+PgUp does not queue a scroll", IsViewportWorkerRunning(), false);
                    Press(NativeMethods.VK_NEXT, control: true);
                    AssertEqual($"{label} Ctrl+PgDown does not queue a scroll", IsViewportWorkerRunning(), false);
                    AssertEqual($"{label} Ctrl+PgUp/PgDown leave the viewport alone", FirstKey(), pageTop);
                    assertSelection();

                    Press(NativeMethods.VK_PRIOR, alt: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(first);
                    assertSelection();
                    AssertEqual($"{label} Alt+PgUp/PgDown do not change focus", NativeMethods.GetFocus(), focus);
                    AssertEqual($"{label} Alt+PgUp/PgDown do not scroll horizontally", pane.CaptureSessionView()!.HorizontalOffset, horizontalOffset);
                    AssertEqual($"{label} Alt+PgUp/PgDown do not activate results", activations, beforeScroll);
                }

                void AssertPageBoundaries()
                {
                    Press(NativeMethods.VK_PRIOR, alt: true);
                    WaitForTop(first);
                    Press(NativeMethods.VK_DOWN, alt: true, control: true);
                    WaitForTop(endTop);
                    ViewportRowSelectionKey lastPageTop = PageDownTop();
                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForTop(lastPageTop);
                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForTop(lastPageTop);
                    Press(NativeMethods.VK_UP, alt: true, control: true);
                    WaitForTop(first);
                    AssertFirstSelection();
                }

                void AssertPlainPages()
                {
                    int page = pane.VisibleDataLineCount;
                    int middle = page / 2;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;
                    for (int i = 0; i < middle; i++)
                    {
                        Press(NativeMethods.VK_DOWN);
                    }

                    if (grid)
                    {
                        Press(NativeMethods.VK_RIGHT, control: true);
                        AssertEqual("paging starts in the capture column", SelectedColumn(), 2);
                    }

                    int beforePaging = activations;
                    Press(NativeMethods.VK_NEXT);
                    WaitForTop(keys[page]);
                    AssertEqual($"{label} plain PgDown moves the cursor exactly one page", SelectedKey(), keys[page + middle]);
                    if (grid)
                    {
                        AssertEqual("plain PgDown keeps the selected grid column", SelectedColumn(), 2);
                    }

                    Press(NativeMethods.VK_PRIOR);
                    WaitForTop(first);
                    AssertEqual($"{label} plain PgUp returns to the original row", SelectedKey(), keys[middle]);
                    AssertEqual($"{label} plain paging keeps the usual synchronization behavior",
                        activations, beforePaging + (grid ? 2 : 0));

                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForTop(keys[page]);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual($"{label} plain PgDown starts from the offscreen selection", SelectedKey(), keys[page + middle]);

                    int lastDestination = Math.Min(2 * page + middle, keys.Count - 1);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual($"{label} plain PgDown clamps a partial page at the end", SelectedKey(), keys[lastDestination]);
                    Press(NativeMethods.VK_DOWN, control: true);
                    WaitForTop(endTop);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual($"{label} plain PgDown does not wrap around", SelectedKey(), keys[^1]);

                    Press(NativeMethods.VK_UP, control: true);
                    WaitForTop(first);
                    for (int i = 1; i < page; i++)
                    {
                        Press(NativeMethods.VK_DOWN);
                    }

                    for (int i = 1; i <= 2; i++)
                    {
                        Press(NativeMethods.VK_DOWN, alt: true);
                        WaitForTop(keys[i]);
                        Press(NativeMethods.VK_DOWN);
                    }

                    AssertEqual($"{label} starts PgUp before a partial page at the top", SelectedKey(), keys[page + 1]);
                    Press(NativeMethods.VK_PRIOR);
                    WaitForTop(first);
                    AssertEqual($"{label} PgUp lands on row 2 without overshooting to row 1", SelectedKey(), keys[1]);
                    Press(NativeMethods.VK_PRIOR);
                    WaitForTop(first);
                    AssertEqual($"{label} a further PgUp stops at the first row", SelectedKey(), first);
                    if (grid)
                    {
                        AssertEqual("paging through the limits keeps the selected grid column", SelectedColumn(), 2);
                        Press(NativeMethods.VK_LEFT, control: true);
                    }

                    AssertFirstSelection();
                }

                void AssertLongLinePaging()
                {
                    int page = pane.VisibleDataLineCount;
                    string longLine = new('x', (page * 3 + 4) * ProjectedViewport.VisibleSegmentChars);
                    var longSource = LogContentSource.FromMemory("long page", Encoding.UTF8.GetBytes(longLine));
                    var longReader = new ProjectedViewport(new LogRecordSource(longSource, Encoding.UTF8, 0), wrapLongLines: true);
                    longReader.ReadFromPercentage(0d, page);
                    pane.SetReader(longReader, page);
                    AssertEqual("long line has no initial selection", pane.HasSelection, false);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual("without a selection, PgDown starts at the first visible segment", FocusSegment(), page);
                    Press(NativeMethods.VK_UP, control: true);
                    WaitForViewportIdle();

                    var point = new IntPtr(12 | ((16 * 3 + 4) << 16));
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                    AssertEqual("click selects the fourth segment of the line", FocusSegment(), 3);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual("PgDown moves one page within the same long line", FocusSegment(), page + 3);
                    AssertEqual("PgDown keeps the segment's height in the pane", TopSegment(), page);
                    Press(NativeMethods.VK_PRIOR);
                    WaitForViewportIdle();
                    AssertEqual("PgUp returns to the original long line segment", FocusSegment(), 3);
                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForViewportIdle();
                    AssertEqual("the selected segment is now offscreen", TopSegment() > 3, true);
                    Press(NativeMethods.VK_NEXT);
                    WaitForViewportIdle();
                    AssertEqual("PgDown seeks back to the offscreen segment before moving", FocusSegment(), page + 3);
                    AssertEqual("paging still selects the entire logical line", SelectedKey().StartOffset, 0L);

                    var replacement = new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
                    replacement.ReadFromPercentage(0d, rows.Length);
                    ViewportRowSelectionKey expected = replacement.CurrentRowSelectionKeys[page + 2];
                    replacement.ReadFromPercentage(0d, page);
                    replacement.ReadNext(2);
                    pane.SetReader(replacement, page, preserveSelection: true);
                    Press(NativeMethods.VK_NEXT);
                    WaitForTop(expected);
                    AssertEqual("when the selected line disappears, PgDown starts from the first visible row", SelectedKey(), expected);

                    int TopSegment() => ((ITextSelectionViewportReader)pane.Reader!).CurrentTextSegmentKeys[0].SegmentIndex;
                    int FocusSegment() => (int)typeof(ViewportPaneWindow)
                        .GetField("_selectionFocusSegment", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .GetValue(pane)!;
                }

                void AssertShiftPages()
                {
                    ViewportRowSelectionKey pageTop = PageDownTop();
                    Press(NativeMethods.VK_NEXT, shift: true);
                    WaitForTop(pageTop);
                    AssertEqual($"{label} Shift+PgDown extends selection from the first row",
                        pane.TryGetSelectedRowKeys(out var selected) && selected.Count > 1 &&
                        selected[0] == first && selected[^1] == pageTop, true);
                    Press(NativeMethods.VK_PRIOR, shift: true);
                    WaitForTop(first);
                    AssertFirstSelection();
                }

                void AssertControlHorizontalArrows()
                {
                    Press(NativeMethods.VK_RIGHT, control: true);
                    if (grid)
                    {
                        AssertEqual("Ctrl+Right selects the last grid column", SelectedColumn(),
                            ((IColumnViewportReader)pane.Reader!).ColumnHeaders.Count - 1);
                    }
                    else
                    {
                        AssertEqual("Ctrl+Right scrolls the log to its right edge", pane.CaptureSessionView()!.HorizontalOffset, rightEdge);
                    }

                    AssertEqual($"{label} Ctrl+Right preserves selected row", SelectedKey(), first);
                    Press(NativeMethods.VK_LEFT, control: true);
                    if (grid)
                    {
                        AssertEqual("Ctrl+Left selects the first grid column", SelectedColumn(), 1);
                    }
                    else
                    {
                        AssertEqual("Ctrl+Left scrolls the log to its left edge", pane.CaptureSessionView()!.HorizontalOffset, 0);
                    }

                    AssertEqual($"{label} Ctrl+Left preserves selected row", SelectedKey(), first);
                }

                void AssertTextSelected()
                {
                    AssertEqual($"{label} preserves text selection", pane.HasSelection, true);
                    AssertEqual($"{label} text selection is not a row selection", pane.TryGetSelectedRowKeys(out _), false);
                }

                ViewportRowSelectionKey FirstKey() => ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys[0];

                ViewportRowSelectionKey SelectedKey()
                {
                    AssertEqual($"{label} has one selected row", pane.TryGetSelectedRowKeys(out var keys) && keys.Count == 1, true);
                    return keys[0];
                }

                int SelectedColumn() => ((IEnumerable<int>)typeof(ViewportPaneWindow)
                    .GetField("_cellSelectionColumns", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(pane)!).Single();

                void Wheel(int delta, bool control) => NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_MOUSEWHEEL,
                    new IntPtr((delta << 16) | (control ? NativeMethods.MK_CONTROL : 0)), IntPtr.Zero);

                void Press(int key, bool alt = false, bool control = false, bool altAsKeyDown = false, bool shift = false)
                {
                    if (!control && !altAsKeyDown && !shift)
                    {
                        SendKey();
                        return;
                    }

                    var keyboardState = new byte[256];
                    AssertEqual("read thread keyboard state", GetKeyboardState(keyboardState), true);
                    byte previousControl = keyboardState[NativeMethods.VK_CONTROL];
                    byte previousAlt = keyboardState[NativeMethods.VK_MENU];
                    byte previousShift = keyboardState[NativeMethods.VK_SHIFT];
                    try
                    {
                        if (control)
                        {
                            keyboardState[NativeMethods.VK_CONTROL] |= 0x80;
                        }

                        if (altAsKeyDown)
                        {
                            keyboardState[NativeMethods.VK_MENU] |= 0x80;
                        }

                        if (shift)
                        {
                            keyboardState[NativeMethods.VK_SHIFT] |= 0x80;
                        }

                        AssertEqual("set thread modifier state", SetKeyboardState(keyboardState), true);
                        SendKey();
                    }
                    finally
                    {
                        keyboardState[NativeMethods.VK_CONTROL] = previousControl;
                        keyboardState[NativeMethods.VK_MENU] = previousAlt;
                        keyboardState[NativeMethods.VK_SHIFT] = previousShift;
                        SetKeyboardState(keyboardState);
                    }

                    void SendKey()
                    {
                        bool systemKey = alt && !altAsKeyDown;
                        NativeMethods.SendMessageW(
                            pane.Hwnd, (uint)(systemKey ? NativeMethods.WM_SYSKEYDOWN : NativeMethods.WM_KEYDOWN), new IntPtr(key),
                            new IntPtr(systemKey ? NativeMethods.KEYDOWN_ALT_CONTEXT : 0));
                    }
                }

                bool IsViewportWorkerRunning() => (bool)typeof(ViewportPaneWindow)
                    .GetField("_viewportWorkerRunning", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(pane)!;

                void WaitForTop(ViewportRowSelectionKey expected)
                {
                    WaitForViewportIdle();
                    AssertEqual($"{label} viewport scroll position", FirstKey(), expected);
                }

                void WaitForViewportIdle()
                {
                    Stopwatch timeout = Stopwatch.StartNew();
                    while (IsViewportWorkerRunning() && timeout.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        if (PeekMessageW(out NativeMethods.MSG message, pane.Hwnd,
                            NativeMethods.WM_APP_VIEWPORT_COMPLETE, NativeMethods.WM_APP_VIEWPORT_COMPLETE, removeMessage: 1))
                        {
                            NativeMethods.DispatchMessageW(ref message);
                        }
                        else
                        {
                            Thread.Sleep(1);
                        }
                    }

                    AssertEqual($"{label} viewport finished scrolling", IsViewportWorkerRunning(), false);
                }
            }
            finally
            {
                NativeMethods.DestroyWindow(host);
            }
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out NativeMethods.MSG message, IntPtr hwnd, uint minimum, uint maximum, uint removeMessage);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] keyState);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] keyState);
}
