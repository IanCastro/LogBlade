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
        AssertUndoRestoresTheCurrentEdit();
        TestPane(grid: false);
        TestPane(grid: true);

        void AssertUndoRestoresTheCurrentEdit()
        {
            const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var viewer = new ViewerWindow(source);
            var applyEdit = typeof(ViewerWindow).GetMethod("TryApplyMemoryEdit", PrivateInstance)!;
            var contentField = typeof(ViewerWindow).GetField("_contentSource", PrivateInstance)!;
            var undoField = typeof(ViewerWindow).GetField("_memoryEditUndo", PrivateInstance)!;

            byte[] previousEdit = MemoryContentEditor.Append(source, LogEncodingDetector.DetectEncoding(source), "more");
            AssertEqual("the viewer records the previous memory edit",
                (bool)applyEdit.Invoke(viewer, [previousEdit, null, default(OpenNavigation), false])!, true);
            var beforeDelete = (LogContentSource)contentField.GetValue(viewer)!;
            AssertEqual("the previous undo points to the original source",
                ((MemoryContentUndoPoint)undoField.GetValue(viewer)!).Source, source);

            using var reader = new ProjectedViewport(new LogRecordSource(beforeDelete, Encoding.UTF8, 0), wrapLongLines: true);
            reader.ReadFromPercentage(0d, 2);
            MemoryContentEditResult deletion = MemoryContentEditor.DeleteRows(beforeDelete,
                LogEncodingDetector.DetectEncoding(beforeDelete), [reader.CurrentRowSelectionKeys[1]], viewportOffset: null);

            AssertEqual("the viewer accepts delete with its queued undo",
                (bool)applyEdit.Invoke(viewer, [deletion.Content, null, default(OpenNavigation), true])!, true);
            AssertEqual("the queued undo restores the source immediately before deletion", contentField.GetValue(viewer), beforeDelete);
            AssertEqual("delete and undo consume the single undo point", undoField.GetValue(viewer), null);
        }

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
                List<string> copied = new();
                List<ViewportRowSelectionKey[]> deleted = new();
                Action<ViewportPaneWindow, bool>? reloadAfterDelete = null;
                Action? onUndo = null;
                using var pane = new ViewportPaneWindow(
                    NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                    onRowActivated: grid ? (_, _, _) => activations++ : null,
                    onDeleteRowsRequested: (target, undoAfterDelete) =>
                    {
                        deleted.Add(target.TryGetSelectedRowKeys(out var selected) ? selected.ToArray() : []);
                        reloadAfterDelete?.Invoke(target, undoAfterDelete);
                    },
                    onUndoMemoryEditRequested: () => onUndo?.Invoke(),
                    clipboardWriter: text =>
                    {
                        copied.Add(text);
                        return true;
                    });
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
                ViewportRowSelectionKey last;
                using (IViewportReader endReader = reader.CloneForWorker())
                {
                    endReader.ReadFromPercentage(100d, pane.VisibleDataLineCount);
                    var endRows = ((ISelectableViewportReader)endReader).CurrentRowSelectionKeys;
                    endTop = endRows[0];
                    last = endRows[^1];
                }

                Press(NativeMethods.VK_END, alt: true);
                int rightEdge = pane.CaptureSessionView()!.HorizontalOffset;
                AssertEqual($"{label} has horizontal scrolling", rightEdge > 1, true);
                Press(NativeMethods.VK_HOME, alt: true);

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
                AssertQueuedPages();
                AssertMixedKeyboardSequences();
                AssertSelectionCommandsUseCompletedNavigation();
                if (!grid)
                {
                    AssertNewestCopyWinsAcrossPanes();
                    AssertLateSynchronizationPreservesNewerCommands();
                }
                AssertQueuedUndo();
                AssertClickCancelsPendingNavigation();
                AssertHorizontalScrollDuringPaging();
                AssertShiftArrowsIgnoreLateControl();
                AssertOffscreenPagePlacement();
                AssertHomeEndNavigation();
                AssertHomeEndScroll(AssertFirstSelection);
                AssertHomeEndScroll(AssertFirstSelection, altAsKeyDown: true);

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
                Press(NativeMethods.VK_HOME, alt: true);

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
                    Press(NativeMethods.VK_END);
                    AssertTextSelected();
                    Press(NativeMethods.VK_HOME);
                    AssertTextSelected();
                }

                AssertEdgeScroll(AssertTextSelected);
                AssertEdgeScroll(AssertTextSelected, altAsKeyDown: true);
                AssertHomeEndScroll(AssertTextSelected);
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

                AssertOffscreenArrowPlacement();
                if (grid)
                {
                    AssertColumnJumpsUseNearestEdge();
                    AssertWideColumnTraversal();
                    AssertHorizontalSelectionReversal();
                    AssertHiddenCaptureCopy();
                }
                else
                {
                    AssertOffscreenLongRecordArrows();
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
                    Press(NativeMethods.VK_DOWN);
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
                    NativeMethods.GetWindowRect(pane.Hwnd, out NativeMethods.RECT bounds);
                    int height = bounds.bottom - bounds.top;

                    (int Key, int OriginIndex, int TopIndex)[] scenarios =
                    [
                        (NativeMethods.VK_PRIOR, 8, 0),
                        (NativeMethods.VK_NEXT, 8, 0),
                        (NativeMethods.VK_PRIOR, 5, 2),
                        (NativeMethods.VK_DOWN, ShortLines - 1, 2)
                    ];
                    foreach (var (key, originIndex, topIndex) in scenarios)
                    {
                        ProjectedViewport fresh = grid
                            ? new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                                new SearchOptions("match (?<group>tag)", UseRegex: true, IgnoreCase: false)))
                            : new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
                        fresh.ReadFromPercentage(0d, TallLines);
                        if (topIndex > 0)
                        {
                            fresh.ReadNext(topIndex);
                        }

                        int delta = key == NativeMethods.VK_DOWN ? 1 : key == NativeMethods.VK_PRIOR ? -ShortLines : ShortLines;
                        int targetIndex = topIndex + originIndex + delta;
                        ViewportRowSelectionKey tallFirst = fresh.CurrentRowSelectionKeys[0];
                        ViewportRowSelectionKey origin = fresh.CurrentRowSelectionKeys[originIndex];
                        ViewportRowSelectionKey expectedTop;
                        ViewportRowSelectionKey expected;
                        using (IViewportReader all = fresh.CloneForWorker())
                        {
                            all.ReadFromPercentage(0d, rows.Length);
                            var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;
                            expectedTop = keys[Math.Max(topIndex, targetIndex - (ShortLines - 1))];
                            expected = keys[targetIndex];
                        }

                        ResizeTo(TallLines);
                        WaitForViewportIdle();
                        pane.SetReader(fresh, TallLines);
                        WaitForTop(tallFirst);
                        for (int i = 0; i <= originIndex; i++)
                        {
                            Press(NativeMethods.VK_DOWN);
                        }

                        AssertEqual($"{label} starts paging from a row that will be clipped", SelectedKey(), origin);
                        ResizeTo(ShortLines);
                        AssertEqual($"{label} reader still has the taller page", pane.Reader!.CurrentRows.Count, TallLines);
                        Press(key);
                        WaitForTop(expectedTop);
                        AssertEqual($"{label} moves {delta} lines from the original selection after shrink", SelectedKey(), expected);
                        AssertEqual($"{label} keeps the destination visible after shrink",
                            ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Take(ShortLines).Contains(expected), true);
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

                    foreach (var (hideRow, below) in new[] { (false, false), (true, false), (true, true) })
                    {
                        if (below)
                        {
                            Press(NativeMethods.VK_NEXT);
                            WaitForViewportIdle();
                            Press(NativeMethods.VK_DOWN);
                            row = SelectedKey();
                        }

                        int beforeTraversal = activations;
                        Press(NativeMethods.VK_RIGHT);
                        AssertCell(2, WideStart, "entering from the left shows the start");
                        Press(NativeMethods.VK_RIGHT, alt: true);
                        AssertCell(2, WideStart + 1, "manual right scroll keeps the selected cell");
                        HideRowIfNeeded(hideRow, below);
                        Press(NativeMethods.VK_RIGHT);
                        WaitForViewportIdle();
                        AssertCell(2, endOffset, "Right shows the row and hidden end without leaving the cell");
                        AssertRestoredEdge(hideRow, below);
                        Press(NativeMethods.VK_RIGHT);
                        AssertEqual("the next Right selects the neighboring column", SelectedColumn(), 3);
                        Press(NativeMethods.VK_LEFT);
                        AssertCell(2, endOffset, "entering from the right still shows the end");
                        Press(NativeMethods.VK_LEFT, alt: true);
                        AssertCell(2, endOffset - 1, "manual left scroll keeps the selected cell");
                        HideRowIfNeeded(hideRow, below);
                        Press(NativeMethods.VK_LEFT);
                        WaitForViewportIdle();
                        AssertCell(2, WideStart, "Left shows the row and hidden start without leaving the cell");
                        AssertRestoredEdge(hideRow, below);
                        Press(NativeMethods.VK_LEFT);
                        AssertCell(1, 0, "the next Left selects the neighboring column");
                        AssertEqual("horizontal navigation does not activate results", activations, beforeTraversal);
                    }

                    HideRowIfNeeded(hide: true, below: true);
                    Press(NativeMethods.VK_RIGHT, shift: true);
                    WaitForViewportIdle();
                    AssertRestoredEdge(restored: true, below: true);
                    AssertEqual("Shift+Right extends the offscreen row's column selection",
                        SelectedColumns().Order().SequenceEqual(new[] { 1, 2 }), true);
                    AssertEqual("Shift+Right keeps the offscreen row", SelectedKey(), row);

                    void AssertRestoredEdge(bool restored, bool below)
                    {
                        if (restored)
                        {
                            var keys = ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys;
                            AssertEqual("wide cell returns to the nearest vertical edge",
                                keys[below ? pane.VisibleDataLineCount - 1 : 0], row);
                        }
                    }

                    void HideRowIfNeeded(bool hide, bool below)
                    {
                        if (!hide)
                        {
                            return;
                        }

                        Press(below ? NativeMethods.VK_HOME : NativeMethods.VK_NEXT, alt: true, control: below);
                        WaitForViewportIdle();
                        AssertEqual("the selected grid row is no longer loaded",
                            ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(row), false);
                    }

                    void AssertCell(int column, int offset, string scenario)
                    {
                        AssertEqual(scenario + ": column", SelectedColumn(), column);
                        AssertEqual(scenario + ": row", SelectedKey(), row);
                        AssertEqual(scenario + ": row is visible again",
                            ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(row), true);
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

                void AssertHomeEndScroll(Action assertSelection, bool altAsKeyDown = false)
                {
                    string message = altAsKeyDown ? "WM_KEYDOWN" : "WM_SYSKEYDOWN";
                    int beforeScroll = activations;
                    Press(NativeMethods.VK_END, alt: true, altAsKeyDown: altAsKeyDown);
                    AssertEqual($"{label} {message} Alt+End scrolls right", pane.CaptureSessionView()!.HorizontalOffset, rightEdge);
                    assertSelection();
                    Press(NativeMethods.VK_HOME, alt: true, altAsKeyDown: altAsKeyDown);
                    AssertEqual($"{label} {message} Alt+Home scrolls left", pane.CaptureSessionView()!.HorizontalOffset, 0);
                    assertSelection();
                    AssertEqual($"{label} Alt+Home/End leave the top row alone", FirstKey(), first);
                    Press(NativeMethods.VK_END, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(endTop);
                    assertSelection();
                    Press(NativeMethods.VK_HOME, alt: true, control: true, altAsKeyDown: altAsKeyDown);
                    WaitForTop(first);
                    assertSelection();
                    AssertEqual($"{label} {message} Alt+Home/End scroll without activating results", activations, beforeScroll);
                }

                void AssertHomeEndNavigation()
                {
                    Press(NativeMethods.VK_DOWN);
                    AssertEqual($"{label} Home/End test starts on the second row", SelectedKey(), second);
                    int beforeHorizontal = activations;
                    if (grid)
                    {
                        Press(NativeMethods.VK_END);
                        AssertEqual("End selects the last data column", SelectedColumn(), 2);
                        AssertEqual("End preserves the selected result row", SelectedKey(), second);
                        Press(NativeMethods.VK_HOME);
                        AssertEqual("Home selects the first data column, not the row number", SelectedColumn(), 1);
                        AssertEqual("Home preserves the selected result row", SelectedKey(), second);
                        Press(NativeMethods.VK_END, shift: true);
                        AssertBothColumns("Shift+End extends to the last data column");
                        Press(NativeMethods.VK_END);
                        Press(NativeMethods.VK_HOME, shift: true);
                        AssertBothColumns("Shift+Home extends to the first data column");

                        foreach (int key in new[] { NativeMethods.VK_HOME, NativeMethods.VK_END })
                        {
                            Press(NativeMethods.VK_END, alt: true, control: true);
                            WaitForTop(endTop);
                            Press(key);
                            WaitForViewportIdle();
                            AssertEqual("horizontal jump finds the offscreen result row", SelectedKey(), second);
                            AssertEqual("horizontal jump selects the required data column", SelectedColumn(),
                                key == NativeMethods.VK_HOME ? 1 : 2);
                        }

                        void AssertBothColumns(string scenario)
                        {
                            AssertEqual(scenario, SelectedColumns().Order().SequenceEqual(new[] { 1, 2 }), true);
                            AssertEqual(scenario + " without changing row", SelectedKey(), second);
                        }
                    }
                    else
                    {
                        Press(NativeMethods.VK_END);
                        AssertEqual("End scrolls the log to the right edge", pane.CaptureSessionView()!.HorizontalOffset, rightEdge);
                        Press(NativeMethods.VK_HOME, shift: true);
                        AssertEqual("Shift+Home does not scroll the log", pane.CaptureSessionView()!.HorizontalOffset, rightEdge);
                        Press(NativeMethods.VK_HOME);
                        AssertEqual("Home scrolls the log to the left edge", pane.CaptureSessionView()!.HorizontalOffset, 0);
                        Press(NativeMethods.VK_END, shift: true);
                        AssertEqual("Shift+End does not scroll the log", pane.CaptureSessionView()!.HorizontalOffset, 0);
                        AssertEqual("horizontal shortcuts leave the selected log row alone", SelectedKey(), second);
                        AssertEqual("horizontal shortcuts do not move the log vertically", FirstKey(), first);
                    }

                    AssertEqual($"{label} horizontal jumps do not activate results", activations, beforeHorizontal);
                    Press(NativeMethods.VK_END, control: true);
                    WaitForTop(endTop);
                    AssertEqual($"{label} Ctrl+End selects the last row", SelectedKey(), last);
                    Press(NativeMethods.VK_HOME, control: true);
                    WaitForTop(first);
                    AssertEqual($"{label} Ctrl+Home selects the first row", SelectedKey(), first);
                    AssertEqual($"{label} vertical jumps use normal result synchronization", activations,
                        beforeHorizontal + (grid ? 2 : 0));
                    if (grid)
                    {
                        AssertEqual("Ctrl+Home/End preserve the capture column", SelectedColumn(), 2);
                    }

                    AssertVerticalSelectionReversal();
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();

                    void AssertVerticalSelectionReversal()
                    {
                        using IViewportReader all = pane.Reader!.CloneForWorker();
                        all.ReadFromPercentage(0d, rows.Length);
                        var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;
                        int middle = keys.Count / 2;
                        (int Up, int Down, string Name)[] shortcuts =
                        [
                            (NativeMethods.VK_UP, NativeMethods.VK_DOWN, "Up/Down"),
                            (NativeMethods.VK_HOME, NativeMethods.VK_END, "Home/End")
                        ];

                        foreach (var (up, down, name) in shortcuts)
                        {
                            foreach (bool holdModifiers in new[] { true, false })
                            {
                                foreach (bool downFirst in new[] { true, false })
                                {
                                    Press(NativeMethods.VK_HOME, control: true);
                                    WaitForTop(first);
                                    for (int index = 0; index < middle; index++)
                                    {
                                        Press(NativeMethods.VK_DOWN);
                                        WaitForViewportIdle();
                                    }

                                    AssertEqual($"{label} selects the middle anchor", SelectedKey(), keys[middle]);
                                    int beforeJump = activations;
                                    Jump(downFirst);
                                    Jump(!downFirst);
                                    AssertEqual($"{label} vertical extensions keep their synchronization behavior",
                                        activations, beforeJump + (grid ? 2 : 0));

                                    void Jump(bool forward)
                                    {
                                        string scenario = $"{label} Ctrl+Shift+{name} ({(forward ? "to end" : "to start")}, modifiers {(holdModifiers ? "held" : "released")})";
                                        Press(forward ? down : up, control: true, shift: true, waitForViewportWithModifiers: holdModifiers);
                                        WaitForTop(forward ? endTop : first);
                                        var expected = forward ? keys.Skip(middle) : keys.Take(middle + 1);
                                        AssertEqual($"{scenario} selects only the range from the original anchor",
                                            pane.TryGetSelectedRowKeys(out var selected) && selected.SequenceEqual(expected), true);
                                        if (grid)
                                        {
                                            AssertEqual($"{scenario} preserves the capture column", SelectedColumn(), 2);
                                        }
                                    }
                                }
                            }
                        }

                        Press(NativeMethods.VK_HOME, control: true);
                        WaitForTop(first);
                    }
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

                    (bool Alt, bool Ctrl, bool Shift)[] blocked =
                    [
                        (false, true, false),
                        (false, true, true),
                        (true, true, false),
                        (true, false, true),
                        (true, true, true)
                    ];
                    foreach (var (alt, control, shift) in blocked)
                    {
                        foreach (int key in new[] { NativeMethods.VK_PRIOR, NativeMethods.VK_NEXT })
                        {
                            Press(key, alt: alt, control: control, altAsKeyDown: alt && altAsKeyDown,
                                shift: shift, systemKeyWithoutAlt: !alt && !altAsKeyDown);
                            string combo = $"{label} page key {key}, Alt={alt}, Ctrl={control}, Shift={shift}";
                            AssertEqual(combo + " does not queue a scroll", IsViewportWorkerRunning(), false);
                            AssertEqual(combo + " leaves the top row alone", FirstKey(), pageTop);
                            AssertEqual(combo + " leaves the horizontal offset alone", pane.CaptureSessionView()!.HorizontalOffset, horizontalOffset);
                            assertSelection();
                        }
                    }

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
                    WaitForTop(keys[page]);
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

                void AssertQueuedPages()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    (int Origin, int First, int Second)[] scenarios =
                    [
                        (1, NativeMethods.VK_NEXT, NativeMethods.VK_NEXT),
                        (keys.Length - 2, NativeMethods.VK_PRIOR, NativeMethods.VK_PRIOR),
                        (1, NativeMethods.VK_PRIOR, NativeMethods.VK_NEXT),
                        (keys.Length - 2, NativeMethods.VK_NEXT, NativeMethods.VK_PRIOR)
                    ];
                    foreach (var (origin, firstKey, secondKey) in scenarios)
                    {
                        foreach (var (firstShift, secondShift) in new[] { (false, false), (true, true), (false, true), (true, false) })
                        {
                            SelectPageOrigin(origin);
                            if (grid)
                            {
                                Press(NativeMethods.VK_END);
                            }

                            int before = activations;
                            Press(firstKey, shift: firstShift);
                            Press(secondKey, shift: secondShift);
                            WaitForViewportIdle();

                            int intermediate = Move(origin, firstKey);
                            int destination = Move(intermediate, secondKey);
                            int anchor = secondShift ? (firstShift ? origin : intermediate) : destination;
                            AssertEqual($"{label} applies rapid pages sequentially from {origin} (Shift: {firstShift}, {secondShift})",
                                pane.TryGetSelectedRowKeys(out var selected) && selected.SequenceEqual(
                                    keys.Skip(Math.Min(anchor, destination)).Take(Math.Abs(anchor - destination) + 1)), true);
                            AssertEqual($"{label} synchronizes each queued page as usual", activations, before + (grid ? 2 : 0));
                            if (grid)
                            {
                                AssertEqual("queued pages preserve the result column", SelectedColumn(), 2);
                            }
                        }
                    }

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_DOWN);
                    WaitForViewportIdle();
                    AssertEqual($"{label} vertical arrow follows the queued pages", SelectedKey(), keys[Math.Min(2 * page + 1, keys.Length - 1)]);

                    IViewportReader replacement = pane.Reader!.CloneForWorker();
                    replacement.ReadFromPercentage(0d, page);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_NEXT);
                    pane.SetReader(replacement, page);
                    Press(NativeMethods.VK_NEXT);
                    WaitForTop(keys[page]);
                    AssertEqual($"{label} only the new reader's page request applies", SelectedKey(), keys[page]);

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();

                    int Move(int origin, int key) => Math.Clamp(origin + (key == NativeMethods.VK_NEXT ? page : -page), 0, keys.Length - 1);
                }

                void AssertMixedKeyboardSequences()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    AssertBurstMatchesWaited("arrows from offscreen", offscreen: true,
                        () => Press(NativeMethods.VK_DOWN),
                        () => Press(NativeMethods.VK_DOWN));
                    AssertEqual($"{label} each offscreen arrow counts", SelectedKey(), keys[2]);

                    AssertBurstMatchesWaited("page before scroll", offscreen: false,
                        () => Press(NativeMethods.VK_NEXT),
                        () => Press(NativeMethods.VK_DOWN, alt: true));
                    AssertEqual($"{label} page selects before Alt scrolls", SelectedKey(), keys[page]);
                    AssertEqual($"{label} Alt scrolls the next line after paging", FirstKey(), keys[page + 1]);

                    AssertBurstMatchesWaited("scroll before page", offscreen: false,
                        () => Press(NativeMethods.VK_DOWN, altAsKeyDown: true),
                        () => Press(NativeMethods.VK_NEXT));

                    AssertBurstMatchesWaited("mixed page, edge jump and Shift arrows", offscreen: false,
                        () => Press(NativeMethods.VK_PRIOR),
                        () => Press(NativeMethods.VK_NEXT, shift: true),
                        () => Press(NativeMethods.VK_END, control: true, shift: true),
                        () => Press(NativeMethods.VK_UP, shift: true),
                        () => Press(NativeMethods.VK_END, shift: true),
                        () => Press(NativeMethods.VK_LEFT, alt: true, control: true));

                    AssertBurstMatchesWaited("select all, copy and delete between movements", offscreen: false,
                        () => Press(NativeMethods.VK_NEXT),
                        () => Press(NativeMethods.VK_A, control: true),
                        () => Press(NativeMethods.VK_C, control: true, shift: true),
                        () => Press(NativeMethods.VK_DELETE),
                        () => Press(NativeMethods.VK_HOME, control: true));
                    AssertEqual($"{label} queued select-all precedes delete", deleted.Single().SequenceEqual(keys), true);

                    copied.Clear();
                    deleted.Clear();
                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_C, control: true);
                    Press(NativeMethods.VK_DELETE);
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_TOP), IntPtr.Zero);
                    WaitForTop(first);
                    AssertEqual($"{label} vertical mouse scroll cancels keyboard selection", SelectedKey(), first);
                    AssertEqual($"{label} vertical mouse scroll drops queued copy", copied.Count, 0);
                    AssertEqual($"{label} vertical mouse scroll drops queued delete", deleted.Count, 0);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();

                    void AssertBurstMatchesWaited(string scenario, bool offscreen, params Action[] presses)
                    {
                        string assertion = $"{label} {scenario}";
                        var expected = Run(waitBetweenKeys: true);
                        var actual = Run(waitBetweenKeys: false);
                        AssertEqual($"{assertion} top row", actual.Top, expected.Top);
                        AssertEqual($"{assertion} horizontal scroll", actual.Horizontal, expected.Horizontal);
                        AssertEqual($"{assertion} selected rows", actual.Rows.SequenceEqual(expected.Rows), true);
                        AssertEqual($"{assertion} selected columns", actual.Columns.SequenceEqual(expected.Columns), true);
                        AssertEqual($"{assertion} synchronizations", actual.Activations, expected.Activations);
                        AssertEqual($"{assertion} copied text", actual.Copied.SequenceEqual(expected.Copied), true);
                        AssertEqual($"{assertion} deleted rows", actual.Deleted.SequenceEqual(expected.Deleted), true);

                        (ViewportRowSelectionKey Top, int Horizontal, ViewportRowSelectionKey[] Rows, int[] Columns,
                            int Activations, string[] Copied, ViewportRowSelectionKey[] Deleted) Run(bool waitBetweenKeys)
                        {
                            SelectPageOrigin(0);
                            Press(NativeMethods.VK_HOME);
                            Press(NativeMethods.VK_HOME, alt: true);
                            if (offscreen)
                            {
                                Press(NativeMethods.VK_NEXT, alt: true);
                                WaitForTop(keys[page]);
                            }

                            copied.Clear();
                            deleted.Clear();
                            int before = activations;
                            foreach (Action press in presses)
                            {
                                press();
                                if (waitBetweenKeys)
                                {
                                    WaitForViewportIdle();
                                }
                            }

                            WaitForViewportIdle();
                            AssertEqual($"{assertion} has a row selection", pane.TryGetSelectedRowKeys(out var selected), true);
                            return (FirstKey(), pane.CaptureSessionView()!.HorizontalOffset, selected.ToArray(),
                                grid ? SelectedColumns().Order().ToArray() : [], activations - before,
                                copied.ToArray(), deleted.SelectMany(selection => selection).ToArray());
                        }
                    }
                }

                void AssertSelectionCommandsUseCompletedNavigation()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_C, control: true);
                    Press(NativeMethods.VK_C, control: true, shift: true);
                    Press(NativeMethods.VK_DELETE);
                    Press(NativeMethods.VK_NEXT);
                    AssertEqual($"{label} does not copy while the first page is loading", copied.Count, 0);
                    AssertEqual($"{label} does not delete while the first page is loading", deleted.Count, 0);
                    WaitForViewportIdle();
                    AssertEqual($"{label} the newer copy cancels the pending plain copy", copied.Count, 1);
                    AssertEqual($"{label} only the newer copy with headers uses the first page destination",
                        copied.Single(), grid ? "Text\r\n" + rows[page] : rows[page]);
                    AssertEqual($"{label} delete targets the first page destination", deleted.Single().Single(), keys[page]);
                    AssertEqual($"{label} the following page runs after the actions", SelectedKey(), keys[Math.Min(2 * page, keys.Length - 1)]);

                    copied.Clear();
                    deleted.Clear();
                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_C, control: true);
                    AssertEqual($"{label} copy without pending navigation is immediate", copied.Single(), rows[0]);
                    Press(NativeMethods.VK_DELETE);
                    AssertEqual($"{label} delete without pending navigation is immediate", deleted.Single().Single(), keys[0]);

                    copied.Clear();
                    deleted.Clear();
                    reloadAfterDelete = (target, undoAfterDelete) =>
                    {
                        AssertEqual("a following copy is not an undo", undoAfterDelete, false);
                        IViewportReader replacement = target.Reader!.CloneForWorker();
                        replacement.ReadFromPercentage(0d, page);
                        target.SetReader(replacement, page);
                    };
                    try
                    {
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_DELETE);
                        Press(NativeMethods.VK_C, control: true);
                        Press(NativeMethods.VK_NEXT);
                        WaitForTop(first);
                        AssertEqual($"{label} delete runs before replacing the reader", deleted.Single().Single(), keys[page]);
                        AssertEqual($"{label} copy queued against the deleted content is discarded", copied.Count, 0);
                        AssertEqual($"{label} the old queue does not select a line in the replacement reader", pane.HasSelection, false);
                    }
                    finally
                    {
                        reloadAfterDelete = null;
                    }

                    copied.Clear();
                    deleted.Clear();
                    SelectPageOrigin(0);
                    IViewportReader nextReader = pane.Reader!.CloneForWorker();
                    nextReader.ReadFromPercentage(0d, page);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_DELETE);
                    Press(NativeMethods.VK_C, control: true);
                    pane.SetReader(nextReader, page);
                    Press(NativeMethods.VK_NEXT);
                    WaitForTop(keys[page]);
                    AssertEqual($"{label} replaced reader cannot trigger the old copy", copied.Count, 0);
                    AssertEqual($"{label} replaced reader cannot trigger the old delete", deleted.Count, 0);
                    SelectPageOrigin(0);
                    AssertFirstSelection();
                }

                void AssertNewestCopyWinsAcrossPanes()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    bool resultsClipboardAvailable = true;
                    List<string> writes = new();
                    using var results = new ViewportPaneWindow(
                        NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                        onRowActivated: (_, _, _) => { },
                        clipboardWriter: text =>
                        {
                            if (resultsClipboardAvailable)
                            {
                                writes.Add(text);
                            }

                            return resultsClipboardAvailable;
                        });
                    results.Create(host, instance);
                    results.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);

                    foreach (var (hasSelection, canWrite) in new[] { (true, true), (false, true), (true, false) })
                    {
                        var resultReader = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                            new SearchOptions(@"match tag (?<index>\d+)", UseRegex: true, IgnoreCase: false)));
                        int resultPage = Math.Max(1, results.VisibleLineCount - 1);
                        resultReader.ReadFromPercentage(0d, resultPage);
                        results.SetReader(resultReader, resultPage);
                        if (hasSelection)
                        {
                            Press(NativeMethods.VK_DOWN, targetHwnd: results.Hwnd);
                            Press(NativeMethods.VK_END, targetHwnd: results.Hwnd);
                        }

                        SelectPageOrigin(0);
                        copied.Clear();
                        resultsClipboardAvailable = canWrite;
                        int previousWrites = writes.Count;
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_C, control: true);
                        Press(NativeMethods.VK_C, control: true, shift: true, targetHwnd: results.Hwnd);
                        AssertEqual("only a successful results copy writes immediately", writes.Count, previousWrites + (hasSelection && canWrite ? 1 : 0));
                        WaitForTop(keys[page]);
                        AssertEqual("the newer copy does not cancel log pagination", SelectedKey(), keys[page]);
                        AssertEqual("an older log copy never writes after a newer request", copied.Count, 0);
                        AssertEqual("a newer empty or failed copy does not replace clipboard text", writes.Last(), "index\r\n0");
                    }

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();
                }

                void AssertLateSynchronizationPreservesNewerCommands()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    ViewportRowSelectionKey synchronizedRow = default;
                    long synchronizationOrder = 0;
                    using var upper = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                        onRowActivated: (_, _, _) => { });
                    using var lower = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                        onRowActivated: (_, row, order) =>
                        {
                            synchronizedRow = row;
                            synchronizationOrder = order;
                            pane.SynchronizeToSourceOffset(row.StartOffset, order);
                            upper.SynchronizeToSearchResult(row, order);
                        });
                    upper.Create(host, instance);
                    lower.Create(host, instance);
                    upper.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);
                    lower.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);
                    LoadResults(upper, new SearchOptions("match", UseRegex: false, IgnoreCase: false));

                    foreach (bool resultsCompleteFirst in new[] { true, false })
                    {
                        SelectPageOrigin(0);
                        copied.Clear();
                        LoadResults(lower, new SearchOptions(@"match tag \d*[13579] ", UseRegex: true, IgnoreCase: false));
                        Press(NativeMethods.VK_NEXT, targetHwnd: lower.Hwnd);
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_C, control: true);

                        WaitForViewportIdle(resultsCompleteFirst ? lower : pane);
                        WaitForViewportIdle(resultsCompleteFirst ? pane : lower);
                        WaitForViewportIdle(pane);
                        WaitForViewportIdle(upper);
                        AssertEqual("the older result selected a different row", synchronizedRow != keys[page], true);
                        AssertEqual("late result synchronization does not move the log", SelectedKey(), keys[page]);
                        AssertEqual("late result synchronization does not cancel the newer copy", copied.Single(), rows[page]);
                        AssertEqual("the upper result with no newer action still synchronizes",
                            upper.TryGetSelectedRowKeys(out var selected) && selected.SequenceEqual(new[] { synchronizedRow }), true);
                    }

                    long oldOrder = synchronizationOrder;
                    ViewportRowSelectionKey oldRow = synchronizedRow;
                    SelectPageOrigin(0);
                    copied.Clear();
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_C, control: true);
                    ViewportRowSelectionKey clickedRow = ((ISelectableViewportReader)lower.Reader!).CurrentRowSelectionKeys[0];
                    var point = new IntPtr(64 | (20 << 16));
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                    WaitForViewportIdle(pane);
                    WaitForViewportIdle(upper);
                    AssertEqual("a newer result click still synchronizes the log", SelectedKey(), clickedRow);
                    AssertEqual("a newer result click replaces the pending log copy", copied.Count, 0);
                    AssertEqual("an older synchronization cannot replace a newer synchronization",
                        upper.SynchronizeToSearchResult(oldRow, oldOrder), false);

                    ViewportRowSelectionKey nextClickedRow = ((ISelectableViewportReader)lower.Reader!).CurrentRowSelectionKeys[1];
                    point = new IntPtr(64 | (36 << 16));
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                    NativeMethods.SendMessageW(lower.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                    AssertEqual("the log accepted synchronization before receiving a copy command", IsViewportWorkerRunning(pane), true);
                    Press(NativeMethods.VK_C, control: true);
                    WaitForViewportIdle(pane);
                    WaitForViewportIdle(upper);
                    AssertEqual("a direct command also supersedes an already accepted synchronization", SelectedKey(), clickedRow);
                    AssertEqual("an already accepted synchronization still applies to an untouched result",
                        upper.TryGetSelectedRowKeys(out var fromSecondClick) && fromSecondClick.SequenceEqual(new[] { nextClickedRow }), true);

                    copied.Clear();
                    SelectPageOrigin(0);
                    AssertFirstSelection();

                    void LoadResults(ViewportPaneWindow target, SearchOptions options)
                    {
                        var filtered = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0, options));
                        int resultPage = Math.Max(1, target.VisibleLineCount - 1);
                        filtered.ReadFromRowOrdinal(0, resultPage);
                        target.SetReader(filtered, resultPage);
                    }
                }

                void AssertQueuedUndo()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    int standaloneUndoCalls = 0;
                    ViewportRowSelectionKey? selectionAtUndo = null;
                    bool undoRequestedForDelete = false;
                    onUndo = () =>
                    {
                        standaloneUndoCalls++;
                        selectionAtUndo = SelectedKey();
                    };
                    reloadAfterDelete = (target, undoAfterDelete) =>
                    {
                        undoRequestedForDelete = undoAfterDelete;
                        IViewportReader replacement = target.Reader!.CloneForWorker();
                        replacement.ReadFromPercentage(0d, page);
                        target.SetReader(replacement, page);
                    };

                    try
                    {
                        SelectPageOrigin(0);
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_Z, control: true);
                        AssertEqual($"{label} standalone undo waits for the pending page", standaloneUndoCalls, 0);
                        WaitForTop(keys[page]);
                        AssertEqual($"{label} standalone undo runs after the page", selectionAtUndo, keys[page]);

                        for (int copyCount = 0; copyCount <= 2; copyCount++)
                        {
                            deleted.Clear();
                            undoRequestedForDelete = false;
                            SelectPageOrigin(0);
                            Press(NativeMethods.VK_NEXT);
                            Press(NativeMethods.VK_DELETE);
                            for (int i = 0; i < copyCount; i++)
                            {
                                Press(NativeMethods.VK_C, control: true, shift: i > 0);
                            }

                            Press(NativeMethods.VK_Z, control: true);
                            WaitForTop(first);
                            AssertEqual($"{label} queued deletion applies to the page destination", deleted.Single().Single(), keys[page]);
                            AssertEqual($"{label} undo is bound to the deletion across {copyCount} pending copies", undoRequestedForDelete, true);
                            AssertEqual($"{label} the paired undo does not call the standalone action", standaloneUndoCalls, 1);
                            AssertEqual($"{label} subsequent copy does not carry into the restored reader", copied.Count, 0);
                        }

                        Action<ViewportPaneWindow, bool>? reload = reloadAfterDelete;
                        reloadAfterDelete = (_, pairedUndo) => undoRequestedForDelete = pairedUndo;
                        SelectPageOrigin(0);
                        Press(NativeMethods.VK_HOME);
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_DELETE);
                        Press(NativeMethods.VK_C, control: true);
                        Press(NativeMethods.VK_Z, control: true);
                        WaitForTop(keys[page]);
                        AssertEqual($"{label} undo is paired even if delete has no effect", undoRequestedForDelete, true);
                        AssertEqual($"{label} a no-op delete cannot undo an earlier edit", standaloneUndoCalls, 1);
                        AssertEqual($"{label} the copy still runs on the unchanged reader", copied.Single(), rows[page]);
                        copied.Clear();
                        reloadAfterDelete = reload;

                        SelectPageOrigin(0);
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_DELETE);
                        Press(NativeMethods.VK_DOWN);
                        Press(NativeMethods.VK_Z, control: true);
                        WaitForTop(first);
                        AssertEqual($"{label} pairing cannot cross a navigation command", undoRequestedForDelete, false);

                        deleted.Clear();
                        undoRequestedForDelete = false;
                        SelectPageOrigin(0);
                        IViewportReader nextReader = pane.Reader!.CloneForWorker();
                        nextReader.ReadFromPercentage(0d, page);
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_DELETE);
                        Press(NativeMethods.VK_Z, control: true);
                        pane.SetReader(nextReader, page);
                        Press(NativeMethods.VK_NEXT);
                        WaitForTop(keys[page]);
                        AssertEqual($"{label} replacing the source drops the pending deletion", deleted.Count, 0);
                        AssertEqual($"{label} replacing the source drops its paired undo", undoRequestedForDelete, false);
                        AssertEqual($"{label} replacing the source does not invoke standalone undo", standaloneUndoCalls, 1);
                    }
                    finally
                    {
                        reloadAfterDelete = null;
                        onUndo = null;
                    }

                    SelectPageOrigin(0);
                    AssertFirstSelection();
                }

                void AssertClickCancelsPendingNavigation()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    var point = new IntPtr(64 | (((grid ? 2 : 1) * 16 + 4) << 16));
                    foreach (bool queueBehindScroll in new[] { false, true })
                    {
                        SelectPageOrigin(0);
                        Press(NativeMethods.VK_HOME, alt: true);
                        Press(NativeMethods.VK_NEXT, alt: true);
                        WaitForTop(keys[page]);
                        AssertEqual($"{label} the arrow starts from an offscreen selection", SelectedKey(), first);
                        if (queueBehindScroll)
                        {
                            Press(NativeMethods.VK_NEXT, alt: true);
                        }

                        Press(NativeMethods.VK_DOWN);
                        Press(NativeMethods.VK_C, control: true);
                        Press(NativeMethods.VK_DELETE);
                        NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                        NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                        AssertEqual($"{label} the click selects the second visible row", SelectedKey(), keys[page + 1]);
                        WaitForTop(keys[page]);
                        AssertEqual($"{label} the old navigation cannot replace the clicked row", SelectedKey(), keys[page + 1]);
                        AssertEqual($"{label} the canceled navigation cannot trigger a copy", copied.Count, 0);
                        AssertEqual($"{label} the canceled navigation cannot trigger a delete", deleted.Count, 0);
                    }

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME);
                    AssertFirstSelection();
                }

                void AssertHorizontalScrollDuringPaging()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    foreach (Action scrollLeft in new Action[]
                    {
                        () => Wheel(120, control: true),
                        () => NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_HSCROLL, new IntPtr(NativeMethods.SB_LEFT), IntPtr.Zero)
                    })
                    {
                        SelectPageOrigin(0);
                        Press(NativeMethods.VK_END);
                        Press(NativeMethods.VK_END, alt: true);
                        int beforeScroll = pane.CaptureSessionView()!.HorizontalOffset;
                        Press(NativeMethods.VK_NEXT);
                        Press(NativeMethods.VK_NEXT);
                        scrollLeft();
                        int scrolledOffset = pane.CaptureSessionView()!.HorizontalOffset;
                        AssertEqual($"{label} the horizontal shortcut actually scrolls left", scrolledOffset < beforeScroll, true);
                        WaitForViewportIdle();
                        AssertEqual($"{label} horizontal scroll does not cancel queued pages", SelectedKey(), keys[Math.Min(2 * page, keys.Length - 1)]);
                        AssertEqual($"{label} queued selection does not undo horizontal scroll", pane.CaptureSessionView()!.HorizontalOffset, scrolledOffset);
                        if (grid)
                        {
                            AssertEqual("queued selection still selects the hidden capture column", SelectedColumn(), 2);
                        }
                    }

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_NEXT);
                    Press(NativeMethods.VK_LEFT, alt: true);
                    WaitForViewportIdle();
                    AssertEqual($"{label} horizontal scroll at the limit does not cancel the page", SelectedKey(), keys[page]);
                    SelectPageOrigin(0);
                    AssertFirstSelection();
                }

                void AssertShiftArrowsIgnoreLateControl()
                {
                    var keys = GetAllViewportKeys();
                    int page = pane.VisibleDataLineCount;
                    Press(NativeMethods.VK_END, control: true);
                    WaitForTop(endTop);
                    Press(NativeMethods.VK_HOME, control: true, shift: true);
                    WaitForTop(first);
                    for (int index = 1; index < page; index++)
                    {
                        Press(NativeMethods.VK_DOWN, shift: true);
                    }

                    Press(NativeMethods.VK_DOWN, shift: true);
                    WaitWithControl();
                    AssertEqual($"{label} late Ctrl does not keep the old range when Shift+Down crosses the page",
                        pane.TryGetSelectedRowKeys(out var acrossBoundary) && acrossBoundary.SequenceEqual(keys.Skip(page)), true);

                    SelectPageOrigin(0);
                    Press(NativeMethods.VK_END, control: true, shift: true);
                    WaitForTop(endTop);
                    Press(NativeMethods.VK_HOME, alt: true, control: true);
                    WaitForTop(first);
                    Press(NativeMethods.VK_UP, shift: true);
                    WaitWithControl();
                    AssertEqual($"{label} late Ctrl does not keep the old range when the origin is offscreen",
                        pane.TryGetSelectedRowKeys(out var offscreen) && offscreen.SequenceEqual(keys.Take(keys.Length - 1)), true);
                    SelectPageOrigin(0);
                    AssertFirstSelection();

                    void WaitWithControl()
                    {
                        AssertEqual("the Shift arrow is still loading", IsViewportWorkerRunning(), true);
                        var state = new byte[256];
                        AssertEqual("read modifier state before worker completion", GetKeyboardState(state), true);
                        byte previousControl = state[NativeMethods.VK_CONTROL];
                        try
                        {
                            state[NativeMethods.VK_CONTROL] |= 0x80;
                            AssertEqual("press Ctrl before dispatching worker completion", SetKeyboardState(state), true);
                            WaitForViewportIdle();
                        }
                        finally
                        {
                            state[NativeMethods.VK_CONTROL] = previousControl;
                            SetKeyboardState(state);
                        }
                    }
                }

                ViewportRowSelectionKey[] GetAllViewportKeys()
                {
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    return ((ISelectableViewportReader)all).CurrentRowSelectionKeys.ToArray();
                }

                void SelectPageOrigin(int index)
                {
                    Press(NativeMethods.VK_HOME, control: true);
                    WaitForTop(first);
                    for (int row = 0; row < index; row++)
                    {
                        Press(NativeMethods.VK_DOWN);
                        WaitForViewportIdle();
                    }
                }

                void AssertOffscreenPagePlacement()
                {
                    int page = pane.VisibleDataLineCount;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;
                    (int Origin, int Top, int Key)[] scenarios =
                    [
                        (2, page, NativeMethods.VK_PRIOR),
                        (2, page, NativeMethods.VK_NEXT),
                        (page, 0, NativeMethods.VK_PRIOR),
                        (page, 0, NativeMethods.VK_NEXT)
                    ];
                    foreach (var (origin, oldTop, key) in scenarios)
                    {
                        int target = Math.Clamp(origin + (key == NativeMethods.VK_PRIOR ? -page : page), 0, keys.Count - 1);
                        int expectedTop = target < oldTop ? target : Math.Max(oldTop, target - (page - 1));
                        foreach (bool shift in new[] { false, true })
                        {
                            Press(NativeMethods.VK_HOME, control: true);
                            WaitForTop(first);
                            if (origin == page)
                            {
                                Press(NativeMethods.VK_NEXT);
                                WaitForTop(keys[page]);
                            }
                            else
                            {
                                for (int i = 0; i < origin; i++)
                                {
                                    Press(NativeMethods.VK_DOWN);
                                }
                            }

                            AssertEqual($"{label} selects the paging origin", SelectedKey(), keys[origin]);
                            if (grid)
                            {
                                Press(NativeMethods.VK_END);
                            }

                            Press(oldTop == 0 ? NativeMethods.VK_HOME : NativeMethods.VK_NEXT, alt: true, control: oldTop == 0);
                            WaitForTop(keys[oldTop]);
                            AssertEqual($"{label} paging origin is now offscreen",
                                ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(keys[origin]), false);

                            Press(key, shift: shift);
                            WaitForTop(keys[expectedTop]);
                            int start = shift ? Math.Min(origin, target) : target;
                            int end = shift ? Math.Max(origin, target) : target;
                            AssertEqual($"{label} paging moves or extends to the requested destination",
                                pane.TryGetSelectedRowKeys(out var selected) &&
                                selected.SequenceEqual(keys.Skip(start).Take(end - start + 1)), true);
                            if (grid)
                            {
                                AssertEqual("paging preserves the capture column", SelectedColumn(), 2);
                            }
                        }
                    }

                    Press(NativeMethods.VK_HOME, control: true);
                    WaitForTop(first);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();
                }

                void AssertOffscreenArrowPlacement()
                {
                    int page = pane.VisibleDataLineCount;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys.ToArray();
                    (int Origin, int Top, int Key)[] scenarios =
                    [
                        (2, page, NativeMethods.VK_UP),
                        (2, page, NativeMethods.VK_DOWN),
                        (page + 2, 0, NativeMethods.VK_UP),
                        (page + 2, 0, NativeMethods.VK_DOWN),
                        (page, 0, NativeMethods.VK_UP),
                        (page - 1, page, NativeMethods.VK_DOWN)
                    ];
                    foreach (var (origin, oldTop, key) in scenarios)
                    {
                        int target = origin + (key == NativeMethods.VK_UP ? -1 : 1);
                        int expectedTop = target < oldTop ? target : Math.Max(oldTop, target - (page - 1));
                        foreach (bool shift in new[] { false, true })
                        {
                            Press(NativeMethods.VK_HOME, control: true);
                            WaitForTop(first);
                            int selectedIndex = 0;
                            if (origin >= page)
                            {
                                Press(NativeMethods.VK_NEXT);
                                WaitForTop(keys[page]);
                                selectedIndex = page;
                            }

                            for (int i = selectedIndex; i < origin; i++)
                            {
                                Press(NativeMethods.VK_DOWN);
                            }

                            AssertEqual($"{label} selects the navigation origin", SelectedKey(), keys[origin]);
                            Press(oldTop == 0 ? NativeMethods.VK_HOME : NativeMethods.VK_NEXT, alt: true, control: oldTop == 0);
                            WaitForTop(keys[oldTop]);
                            AssertEqual($"{label} origin is no longer visible",
                                ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(keys[origin]), false);
                            Press(key, shift: shift);
                            WaitForTop(keys[expectedTop]);
                            int start = shift ? Math.Min(origin, target) : target;
                            int end = shift ? Math.Max(origin, target) : target;
                            AssertEqual($"{label} arrow navigation starts from the offscreen selection",
                                pane.TryGetSelectedRowKeys(out var selected) &&
                                selected.SequenceEqual(keys.Skip(start).Take(end - start + 1)), true);
                        }
                    }

                    if (!grid)
                    {
                        var projection = (ProjectedViewport)all;
                        projection.ReadFromPercentage(0d, page);
                        var missing = keys[2] with { EndOffset = keys[2].StartOffset };
                        int selectedIndex = projection.MoveAdjacentRecordSelection(missing, 0, 1, page);
                        AssertEqual("missing offscreen origin can still move down", selectedIndex, 1);
                        AssertEqual("missing origin moves from the first visible record",
                            projection.CurrentRowSelectionKeys[selectedIndex], keys[1]);
                        AssertEqual("missing origin does not scroll to a target already visible", projection.CurrentRowSelectionKeys[0], keys[0]);
                    }
                }

                void AssertColumnJumpsUseNearestEdge()
                {
                    int page = pane.VisibleDataLineCount;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;
                    (int Origin, int Top)[] scenarios = [(2, page), (page + 2, 0), (2, 0)];
                    (int Key, bool Control, bool ToStart)[] jumps =
                    [
                        (NativeMethods.VK_HOME, false, true),
                        (NativeMethods.VK_END, false, false),
                        (NativeMethods.VK_LEFT, true, true),
                        (NativeMethods.VK_RIGHT, true, false)
                    ];

                    foreach (var (origin, oldTop) in scenarios)
                    {
                        int expectedTop = origin < oldTop ? origin : Math.Max(oldTop, origin - (page - 1));
                        foreach (var (key, control, toStart) in jumps)
                        {
                            foreach (bool shift in new[] { false, true })
                            {
                                Press(NativeMethods.VK_HOME, control: true);
                                WaitForTop(first);
                                int index = 0;
                                if (origin >= page)
                                {
                                    Press(NativeMethods.VK_NEXT);
                                    WaitForTop(keys[page]);
                                    index = page;
                                }

                                for (; index < origin; index++)
                                {
                                    Press(NativeMethods.VK_DOWN);
                                }

                                Press(toStart ? NativeMethods.VK_END : NativeMethods.VK_HOME);
                                Press(oldTop == 0 ? NativeMethods.VK_HOME : NativeMethods.VK_NEXT, alt: true, control: oldTop == 0);
                                WaitForTop(keys[oldTop]);
                                bool wasVisible = origin >= oldTop && origin < oldTop + page;
                                AssertEqual("column jump starts with the expected visibility",
                                    ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys.Contains(keys[origin]), wasVisible);
                                if (toStart)
                                {
                                    ScrollInsideFirstColumn();
                                }

                                int beforeJump = activations;
                                Press(key, control: control, shift: shift);
                                WaitForTop(keys[expectedTop]);
                                AssertEqual("column jump keeps the same selected row", SelectedKey(), keys[origin]);
                                int[] expectedColumns = shift ? [1, 2] : [toStart ? 1 : 2];
                                AssertEqual("column jump selects or extends to the required data column",
                                    SelectedColumns().Order().SequenceEqual(expectedColumns), true);
                                if (toStart)
                                {
                                    AssertEqual("column jump shows the start of the wide first column", pane.CaptureSessionView()!.HorizontalOffset, 0);
                                    if (shift)
                                    {
                                        Press(NativeMethods.VK_END, shift: true);
                                        AssertEqual("column jump preserves the selection anchor", SelectedColumn(), 2);
                                    }
                                }

                                AssertEqual("column jump does not synchronize other panes", activations, beforeJump);
                            }
                        }
                    }

                    Press(NativeMethods.VK_HOME);
                    ViewportRowSelectionKey selectedRow = SelectedKey();
                    ViewportRowSelectionKey visibleTop = FirstKey();
                    foreach (var (key, control, toStart) in jumps)
                    {
                        if (!toStart)
                        {
                            continue;
                        }

                        foreach (bool shift in new[] { false, true })
                        {
                            ScrollInsideFirstColumn();
                            Press(key, control: control, shift: shift);
                            AssertEqual("jump still shows the start when the first column is already selected", pane.CaptureSessionView()!.HorizontalOffset, 0);
                            AssertEqual("jump keeps the first data column selected", SelectedColumn(), 1);
                            AssertEqual("jump in the first column preserves the selected row", SelectedKey(), selectedRow);
                            AssertEqual("jump in a visible row keeps the viewport top", FirstKey(), visibleTop);
                        }
                    }

                    void ScrollInsideFirstColumn()
                    {
                        Press(NativeMethods.VK_HOME, alt: true);
                        Wheel(-480, control: true);
                        AssertEqual("test starts scrolled inside the wide first column", pane.CaptureSessionView()!.HorizontalOffset, 12);
                    }
                }

                void AssertHorizontalSelectionReversal()
                {
                    // The wide-column fixture has three data columns: Text, wide, and tail.
                    int page = pane.VisibleDataLineCount;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;

                    foreach (bool control in new[] { true, false })
                    {
                        foreach (var (hideRow, holdModifiers) in new[] { (false, false), (true, true), (true, false) })
                        {
                            foreach (bool rightFirst in new[] { true, false })
                            {
                                Press(NativeMethods.VK_HOME, control: true);
                                WaitForTop(keys[0]);
                                Press(NativeMethods.VK_DOWN);
                                Press(NativeMethods.VK_DOWN);
                                Press(NativeMethods.VK_HOME);
                                Press(NativeMethods.VK_RIGHT);
                                AssertEqual("column reversal starts on the middle column", SelectedColumn(), 2);
                                AssertEqual("column reversal starts on the third row", SelectedKey(), keys[2]);

                                int beforeJump = activations;
                                Jump(rightFirst);
                                Jump(!rightFirst);
                                AssertEqual("column reversal does not synchronize other panes", activations, beforeJump);

                                void Jump(bool right)
                                {
                                    if (hideRow)
                                    {
                                        Press(NativeMethods.VK_HOME, control: true, alt: true);
                                        WaitForTop(keys[0]);
                                        Press(NativeMethods.VK_NEXT, alt: true);
                                        WaitForTop(keys[page]);
                                    }

                                    int key = control
                                        ? (right ? NativeMethods.VK_RIGHT : NativeMethods.VK_LEFT)
                                        : (right ? NativeMethods.VK_END : NativeMethods.VK_HOME);
                                    Press(key, control: control, shift: true, waitForViewportWithModifiers: holdModifiers);
                                    WaitForTop(keys[hideRow ? 2 : 0]);
                                    int[] expected = right ? [2, 3] : [1, 2];
                                    string shortcuts = control ? "Ctrl+Shift+Left/Right" : "Shift+Home/End";
                                    string scenario = $"{shortcuts} (right={right}, offscreen={hideRow}, held={holdModifiers})";
                                    AssertEqual($"{scenario} selects only columns from the original anchor",
                                        SelectedColumns().Order().SequenceEqual(expected), true);
                                    AssertEqual($"{scenario} keeps the original row", SelectedKey(), keys[2]);
                                    if (!right)
                                    {
                                        AssertEqual($"{scenario} shows the start of the first column", pane.CaptureSessionView()!.HorizontalOffset, 0);
                                    }
                                }
                            }
                        }
                    }
                }

                void AssertOffscreenLongRecordArrows()
                {
                    int page = pane.VisibleDataLineCount;
                    const string Before = "before\r\n";
                    string longLine = new('x', (page * 2 + 4) * ProjectedViewport.VisibleSegmentChars);
                    string text = Before + longLine + "\r\n" + string.Join("\r\n", Enumerable.Repeat("after", page + 1));
                    var longSource = LogContentSource.FromMemory("long record arrows", Encoding.UTF8.GetBytes(text));
                    var longReader = new ProjectedViewport(new LogRecordSource(longSource, Encoding.UTF8, 0), wrapLongLines: true);
                    longReader.ReadFromPercentage(0d, page);
                    ViewportRowSelectionKey longKey = longReader.CurrentRowSelectionKeys[4];
                    pane.SetReader(longReader, page);
                    Press(NativeMethods.VK_DOWN);
                    Press(NativeMethods.VK_DOWN);
                    AssertEqual("visible long record is selected", SelectedKey(), longKey);
                    Press(NativeMethods.VK_DOWN);
                    WaitForTop(longKey);
                    AssertEqual("Down scrolls by a segment when the visible record fills the page", SelectedKey(), longKey);

                    foreach (int key in new[] { NativeMethods.VK_UP, NativeMethods.VK_DOWN })
                    {
                        Press(NativeMethods.VK_HOME, control: true);
                        WaitForViewportIdle();
                        var point = new IntPtr(12 | ((16 * 4 + 4) << 16));
                        NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                        NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                        AssertEqual("select a record through an interior segment", SelectedKey(), longKey);
                        Press(NativeMethods.VK_END, alt: true, control: true);
                        WaitForViewportIdle();
                        AssertEqual("no segment of the selected record remains visible", FirstKey().CompareTo(longKey) > 0, true);

                        Press(key);
                        WaitForViewportIdle();
                        long targetOffset = key == NativeMethods.VK_UP ? 0L : Before.Length + longLine.Length + 2L;
                        AssertEqual("vertical arrow skips all segments of the selected record", SelectedKey().StartOffset, targetOffset);
                        AssertEqual("vertical arrow brings the neighboring record into view", FirstKey().StartOffset, targetOffset);
                    }

                    Press(NativeMethods.VK_HOME, alt: true, control: true);
                    WaitForViewportIdle();
                    ViewportRowSelectionKey top = FirstKey();
                    Press(NativeMethods.VK_UP);
                    WaitForTop(top);
                    AssertEqual("returning to a partially visible long record keeps the old viewport", SelectedKey(), longKey);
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
                    AssertEqual("PgDown keeps the viewport when the exact destination segment is visible", TopSegment(), page);

                    Press(NativeMethods.VK_HOME, alt: true, control: true);
                    WaitForViewportIdle();
                    Press(NativeMethods.VK_NEXT, shift: true);
                    WaitForViewportIdle();
                    AssertEqual("Shift+PgDown moves another exact page inside the long line", FocusSegment(), 2 * page + 3);
                    AssertEqual("a segment below the viewport goes to its bottom edge", TopSegment(), page + 4);

                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForViewportIdle();
                    Press(NativeMethods.VK_PRIOR, shift: true);
                    WaitForViewportIdle();
                    AssertEqual("Shift+PgUp moves back by one exact page", FocusSegment(), page + 3);
                    AssertEqual("a segment above the viewport goes to its top edge", TopSegment(), page + 3);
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
                    int page = pane.VisibleDataLineCount;
                    int middle = page / 2;
                    using IViewportReader all = pane.Reader!.CloneForWorker();
                    all.ReadFromPercentage(0d, rows.Length);
                    var keys = ((ISelectableViewportReader)all).CurrentRowSelectionKeys;

                    MoveToAnchor();
                    if (grid)
                    {
                        Press(NativeMethods.VK_END);
                        AssertEqual("Shift paging starts in the capture column", SelectedColumn(), 2);
                    }

                    Press(NativeMethods.VK_NEXT, shift: true);
                    WaitForTop(keys[page]);
                    AssertRange(middle, middle + page, "Shift+PgDown extends exactly a page from the middle");
                    Press(NativeMethods.VK_PRIOR, shift: true);
                    WaitForTop(first);
                    AssertRange(middle, middle, "Shift+PgUp shrinks back to the anchor");

                    Press(NativeMethods.VK_NEXT, alt: true);
                    WaitForTop(keys[page]);
                    AssertEqual("the anchor is offscreen before extending", FirstKey().CompareTo(keys[middle]) > 0, true);
                    int target = middle + page;
                    Press(NativeMethods.VK_NEXT, shift: true);
                    WaitForTop(keys[page]);
                    AssertRange(middle, target, "Shift+PgDown extends from an offscreen selection");
                    while (target < keys.Count - 1)
                    {
                        target = Math.Min(target + page, keys.Count - 1);
                        Press(NativeMethods.VK_NEXT, shift: true);
                        WaitForViewportIdle();
                        AssertRange(middle, target, "Shift+PgDown clamps at the end of the content");
                    }

                    Press(NativeMethods.VK_NEXT, shift: true);
                    WaitForViewportIdle();
                    AssertRange(middle, target, "Shift+PgDown does not wrap at the end");

                    MoveToAnchor();
                    for (int i = 0; i < 2; i++)
                    {
                        Press(NativeMethods.VK_PRIOR, shift: true);
                        WaitForTop(first);
                        AssertRange(0, middle, "Shift+PgUp stops at the first row");
                    }

                    Press(NativeMethods.VK_HOME, control: true);
                    WaitForTop(first);
                    Press(NativeMethods.VK_HOME);
                    Press(NativeMethods.VK_HOME, alt: true);
                    AssertFirstSelection();

                    void MoveToAnchor()
                    {
                        Press(NativeMethods.VK_HOME, control: true);
                        WaitForTop(first);
                        for (int i = 0; i < middle; i++)
                        {
                            Press(NativeMethods.VK_DOWN);
                        }

                        AssertEqual($"{label} starts extending from the middle", SelectedKey(), keys[middle]);
                    }

                    void AssertRange(int start, int end, string message)
                    {
                        AssertEqual($"{label} {message}", pane.TryGetSelectedRowKeys(out var selected) &&
                            selected.SequenceEqual(keys.Skip(start).Take(end - start + 1)), true);
                        if (grid)
                        {
                            AssertEqual("Shift paging keeps only the capture column", SelectedColumn(), 2);
                        }
                    }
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

                int SelectedColumn() => SelectedColumns().Single();

                IEnumerable<int> SelectedColumns() => (IEnumerable<int>)typeof(ViewportPaneWindow)
                    .GetField("_cellSelectionColumns", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(pane)!;

                void Wheel(int delta, bool control) => NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_MOUSEWHEEL,
                    new IntPtr((delta << 16) | (control ? NativeMethods.MK_CONTROL : 0)), IntPtr.Zero);

                void Press(int key, bool alt = false, bool control = false, bool altAsKeyDown = false, bool shift = false,
                    bool systemKeyWithoutAlt = false, bool waitForViewportWithModifiers = false, IntPtr? targetHwnd = null)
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
                        bool systemKey = systemKeyWithoutAlt || (alt && !altAsKeyDown);
                        NativeMethods.SendMessageW(
                            targetHwnd ?? pane.Hwnd, (uint)(systemKey ? NativeMethods.WM_SYSKEYDOWN : NativeMethods.WM_KEYDOWN), new IntPtr(key),
                            new IntPtr(systemKey && alt ? NativeMethods.KEYDOWN_ALT_CONTEXT : 0));
                        if (waitForViewportWithModifiers)
                        {
                            WaitForViewportIdle();
                        }
                    }
                }

                bool IsViewportWorkerRunning(ViewportPaneWindow? target = null) => (bool)typeof(ViewportPaneWindow)
                    .GetProperty("ViewportWorkerRunning", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(target ?? pane)!;

                void WaitForTop(ViewportRowSelectionKey expected)
                {
                    WaitForViewportIdle();
                    AssertEqual($"{label} viewport scroll position", FirstKey(), expected);
                }

                void WaitForViewportIdle(ViewportPaneWindow? target = null)
                {
                    target ??= pane;
                    Stopwatch timeout = Stopwatch.StartNew();
                    while (IsViewportWorkerRunning(target) && timeout.Elapsed < TimeSpan.FromSeconds(5))
                    {
                        if (PeekMessageW(out NativeMethods.MSG message, target.Hwnd,
                            NativeMethods.WM_APP_VIEWPORT_COMPLETE, NativeMethods.WM_APP_VIEWPORT_COMPLETE, removeMessage: 1))
                        {
                            NativeMethods.DispatchMessageW(ref message);
                        }
                        else
                        {
                            Thread.Sleep(1);
                        }
                    }

                    AssertEqual($"{label} viewport finished scrolling", IsViewportWorkerRunning(target), false);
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
