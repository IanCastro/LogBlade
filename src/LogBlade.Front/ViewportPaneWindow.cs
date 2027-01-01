using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal enum ViewportRequestKind
{
    LoadAtPercentage,
    LoadAtRowOrdinal,
    LoadAtOffset,
    ScrollByLines,
    MovePageSelection,
    MoveAdjacentRecordSelection,
    JumpHome,
    JumpEnd,
    RefreshTailIfAtEnd,
    ReloadAfterFileChange,
    RefreshHighlighting
}

internal readonly record struct ViewportRequest(
    long Id, ViewportRequestKind Kind, int DeltaLines, double RequestedPercentage, long RequestedOffset,
    long RequestedRowOrdinal, int VisibleLines, bool SelectRowAfterLoad, ViewportRowSelectionKey? SelectionFocus,
    int SelectionFocusSegment, long KeyboardOrder, long SynchronizationOrder);

internal sealed class ViewportWorkerResult
{
    public long RequestId { get; set; }
    public long KeyboardOrder { get; set; }
    public long SynchronizationOrder { get; set; }
    public bool Success { get; set; }
    public bool IsStale { get; set; }
    public string? Message { get; set; }
    public IViewportReader? Reader { get; set; }
    public bool IsFileReload { get; set; }
    public int VisibleLines { get; set; }
    public bool SelectRowAfterLoad { get; set; }
    public long SelectedOffset { get; set; }
    public int SelectionIndex { get; set; } = -1;
    public Dictionary<ViewportHighlightGroupKey, HighlightStyle?>? HighlightStyleCache { get; set; }
}

internal sealed class ViewportPaneWindow : IDisposable
{
    private enum PendingSearchKeyboardSelection
    {
        None,
        FirstVisibleRow,
        LastVisibleRow,
        ComputedRow,
        SpecificRowOrdinal,
        SynchronizedRowOrdinal,
        RevealGridColumnStart,
        RevealGridColumnEnd
    }

    private readonly record struct KeyboardCommand(int Key, bool Control, bool Shift, bool Alt, long InteractionOrder = 0,
        ViewportCopyRequest? Copy = null, MemoryDocumentEdits.Request? Edit = null);

    private enum GridAxisSelectionKind
    {
        None,
        Row,
        Column
    }

    private enum TextSelectionGranularity
    {
        Character,
        Word
    }

    private readonly record struct GridCellKey(ViewportRowSelectionKey RowKey, int ColumnIndex);

    private const int WheelLinesPerNotch = 3;
    private const int WheelCharsPerNotch = 3;
    private const int ScrollRange = 1_000_000;
    private const int VerticalScrollVirtualRows = 4000;
    private const int ColumnResizeHitSlopPx = 4;
    private const int DefaultTextColumnWidthPx = 900;
    private const int DefaultGroupColumnWidthPx = 200;
    private const int GridCellPaddingPx = 4;
    private const int GridDividerThicknessPx = 1;
    private const int MaximumHighlightStyleCacheEntries = 2048;
    private const int WindowStyle =
        NativeMethods.WS_CHILD |
        NativeMethods.WS_VISIBLE |
        NativeMethods.WS_TABSTOP |
        NativeMethods.WS_BORDER |
        NativeMethods.WS_VSCROLL |
        NativeMethods.WS_HSCROLL;
    private const string WindowClassName = "LogBladeViewportPaneWindow";

    private static readonly object s_registrationSync = new();
    private static bool s_registered;
    private static ViewportCopyRequest? s_pendingCopy;
    private static long s_nextInteractionOrder;
    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static readonly string[] s_textOnlyGridHeaders = ["Text"];
    private readonly IntPtr _font;
    private readonly IntPtr _boldFont;
    private readonly IntPtr _italicFont;
    private readonly IntPtr _boldItalicFont;
    private readonly int _lineHeight;
    private readonly int _charWidth;
    private readonly Action<ViewportPaneWindow>? _onUsefulPaint;
    private readonly Action<ViewportPaneWindow>? _onStale;
    private readonly Action<ViewportPaneWindow, ViewportRowSelectionKey, long>? _onRowActivated;
    private readonly Action? _onPasteRequested;
    private readonly Action? _onRowDetailsRequested;
    private readonly Func<MemoryEditKind, IntPtr, MemoryDocumentEdits.Request?>? _reserveMemoryEdit;
    private readonly Func<string, uint, bool>? _clipboardWriter;
    private readonly Func<uint> _getClipboardSequence;
    private readonly Func<ViewportPaneWindow, int, bool>? _onHostVerticalResizeHit;
    private readonly Func<ViewportPaneWindow, int, bool>? _onHostVerticalResizeBegin;

    private IntPtr _hwnd;
    private readonly Dictionary<int, IntPtr> _highlightBrushes = new();
    private readonly Dictionary<ViewportHighlightGroupKey, HighlightStyle?> _highlightStyleCache = new();
    private IReadOnlyList<CompiledHighlightRule> _highlightRules = Array.Empty<CompiledHighlightRule>();
    private GCHandle _selfHandle;
    private int _visibleColumnCount = 1;
    private int _visibleLineCount = 1;
    private int _xOffsetChars;
    private int _horizontalWheelRemainder;
    private bool _isVisible = true;
    private bool _hasAppliedBounds;
    private NativeMethods.RECT _appliedBounds;
    private bool _disposed;
    private bool _usefulPaintNotified;
    private bool _hasFocus;
    private string _statusText = string.Empty;
    private IViewportReader? _reader;
    private long _nextViewportRequestId;
    private long _latestViewportRequestId;
    private long _activeViewportRequestId;
    private long _keyboardViewportRequestId;
    private long _latestInteractionOrder;
    private long _keyboardActivationOrder;
    private long _mouseSelectionOrder;
    private bool ViewportWorkerRunning => _activeViewportRequestId != 0;
    private bool _tailRefreshPending;
    private bool _fileSizeRefreshPending;
    private bool _tailFollowSuspended;
    private ViewportRequest? _pendingViewportRequest;
    private int[]? _manualColumnWidths;
    private int _hoverResizeColumnIndex = -1;
    private int _resizingColumnIndex = -1;
    private int _resizeStartX;
    private int _resizeStartWidth;
    private bool _isColumnResizing;
    private readonly List<ViewportRowSelectionRange> _selectionRanges = new();
    private readonly HashSet<ViewportRowSelectionKey> _selectionExcludedRows = new();
    private List<ViewportRowSelectionRange>? _selectionDragBaseRanges;
    private HashSet<ViewportRowSelectionKey>? _selectionDragBaseExcludedRows;
    private bool _selectionSelectAllRows;
    private bool _selectionDragBaseSelectAllRows;
    private bool _isSelectingRows;
    private bool _isSelectingText;
    private bool _selectionDragMoved;
    private bool _selectionMouseStartedWithControl;
    private bool _selectionMouseStartedWithShift;
    private readonly Queue<KeyboardCommand> _queuedKeyboardCommands = new();
    private ViewportCopyRequest? _pendingCopy;
    private MemoryDocumentEdits.Request? _waitingMemoryEdit;
    private bool _dispatchingKeyboardCommands;
    private bool _keepListSelectionVisible;
    private bool _keepKeyboardHorizontalOffset;
    private PendingSearchKeyboardSelection _pendingSearchKeyboardSelection;
    private long _pendingSearchKeyboardSelectionRequestId;
    private int _pendingSearchKeyboardSelectionColumn = -1;
    private long _pendingSearchKeyboardSelectionRowOrdinal = -1;
    private bool _pendingSearchKeyboardSelectionExtend;
    private bool _pendingSearchKeyboardSelectionActivate = true;
    private bool _pendingSearchKeyboardSelectionAlignFirstColumnStart;
    private int _selectionMouseDownX;
    private int _selectionMouseDownY;
    private int _selectionAnchorDataIndex = -1;
    private int _selectionFocusDataIndex = -1;
    private ViewportRowSelectionKey? _selectionAnchorKey;
    private ViewportRowSelectionKey? _selectionFocusKey;
    private int _selectionFocusSegment;
    private ViewportRowSelectionKey? _textSelectionRowKey;
    private ViewportTextSegmentKey? _textSelectionSegmentKey;
    private ViewportTextSelectionContext? _textSelectionContext;
    private (string Text, string Header)? _textSelectionCell;
    private int _textSelectionDataIndex = -1;
    private int _textSelectionColumnIndex = -1;
    private int _textSelectionAnchorChar = -1;
    private int _textSelectionFocusChar = -1;
    private TextSelectionGranularity _textSelectionGranularity;
    private int _textSelectionWordStart = -1;
    private int _textSelectionWordEnd = -1;
    private bool _textSelectionDragThresholdArmed;
    private int _textSelectionDragStartX;
    private int _textSelectionDragStartY;
    private readonly HashSet<int> _cellSelectionColumns = new();
    private HashSet<int>? _cellSelectionDragBaseColumns;
    private List<ViewportRowSelectionRange>? _cellSelectionDragBaseRanges;
    private HashSet<ViewportRowSelectionKey>? _cellSelectionDragBaseExcludedRows;
    private bool _cellSelectionDragBaseSelectAllRows;
    private bool _isSelectingCells;
    private bool _isSelectingGridAxis;
    private GridAxisSelectionKind _gridAxisSelectionKind;
    private bool _cellSelectionDragMoved;
    private bool _cellSelectionDragStartedOnSelected;
    private bool _gridAxisDragStartedOnSelected;
    private bool _cellSelectionMouseStartedWithControl;
    private bool _cellSelectionMouseStartedWithShift;
    private int _cellSelectionMouseDownX;
    private int _cellSelectionMouseDownY;
    private int _cellSelectionAnchorDataIndex = -1;
    private int _cellSelectionFocusDataIndex = -1;
    private int _gridAxisAnchorColumn = -1;
    private int _gridAxisFocusColumn = -1;
    private GridCellKey? _cellSelectionAnchorKey;
    private bool _rowChosen = true;
    private GridCellKey? _cellSelectionFocusKey
    {
        get;
        set
        {
            field = value;
            _rowChosen = true;
        }
    }

    public ViewportPaneWindow(
        IntPtr font,
        int lineHeight,
        int charWidth,
        IntPtr boldFont = default,
        IntPtr italicFont = default,
        IntPtr boldItalicFont = default,
        Action<ViewportPaneWindow>? onUsefulPaint = null,
        Action<ViewportPaneWindow>? onStale = null,
        Action<ViewportPaneWindow, ViewportRowSelectionKey, long>? onRowActivated = null,
        Action? onPasteRequested = null,
        Func<MemoryEditKind, IntPtr, MemoryDocumentEdits.Request?>? reserveMemoryEdit = null,
        Func<ViewportPaneWindow, int, bool>? onHostVerticalResizeHit = null,
        Func<ViewportPaneWindow, int, bool>? onHostVerticalResizeBegin = null,
        Func<string, uint, bool>? clipboardWriter = null,
        Func<uint>? getClipboardSequence = null,
        Action? onRowDetailsRequested = null)
    {
        _font = font;
        _boldFont = boldFont != IntPtr.Zero ? boldFont : font;
        _italicFont = italicFont != IntPtr.Zero ? italicFont : font;
        _boldItalicFont = boldItalicFont != IntPtr.Zero ? boldItalicFont : font;
        _lineHeight = Math.Max(1, lineHeight);
        _charWidth = Math.Max(1, charWidth);
        _onUsefulPaint = onUsefulPaint;
        _onStale = onStale;
        _onRowActivated = onRowActivated;
        _onPasteRequested = onPasteRequested;
        _onRowDetailsRequested = onRowDetailsRequested;
        _reserveMemoryEdit = reserveMemoryEdit;
        _clipboardWriter = clipboardWriter;
        _getClipboardSequence = getClipboardSequence ?? NativeMethods.GetClipboardSequenceNumber;
        _onHostVerticalResizeHit = onHostVerticalResizeHit;
        _onHostVerticalResizeBegin = onHostVerticalResizeBegin;
    }

    public IntPtr Hwnd => _hwnd;
    public IViewportReader? Reader => _reader;
    public int VisibleLineCount => Math.Max(1, _visibleLineCount);
    public int VisibleDataLineCount => GetVisibleDataLineCount(_reader);
    public bool IsVisible => _isVisible;
    public bool HasSelection => HasTextSelection || _selectionSelectAllRows || _selectionRanges.Count > 0 || _cellSelectionColumns.Count > 0;

    /// <summary>Runs after each message, when the reader and the selection already have their new values.</summary>
    public Action? MessageProcessed { get; set; }

    /// <summary>Changes when the pane shows the content of a changed file.</summary>
    public int FileVersion { get; private set; }

    /// <summary>False when the focus is on a visible row only because a column or everything was selected.</summary>
    public bool FocusedRowChosen => HasTextSelection || (_rowChosen && _cellSelectionFocusKey is not null);

    /// <summary>The row of the last click or key, or a visible row when only columns were chosen. Null without a selection.</summary>
    public ViewportRowSelectionKey? FocusedRow
    {
        get
        {
            if (HasTextSelection)
            {
                return _textSelectionRowKey ?? (_textSelectionSegmentKey is { } segment
                    ? new ViewportRowSelectionKey(segment.GroupKey.StartOffset, segment.GroupKey.EndOffset, 0)
                    : null);
            }

            if (!HasSelection)
            {
                return null;
            }

            return _cellSelectionFocusKey?.RowKey ?? _selectionFocusKey ??
                (TryGetCurrentRowSelection(0, out ViewportRowSelectionKey first, out _) ? first : null);
        }
    }

    public int MinimumHeightForOneDataLine
    {
        get
        {
            int requiredClientHeight = CalculateRequiredClientHeightForOneDataLine(
                _lineHeight,
                GetHeaderLineCount(_reader) > 0);
            // The horizontal bar of a list is only there when it is needed. The current size below already has it then.
            int fallbackChromeHeight =
                (_reader is IRowListViewportReader ? 0 : NativeMethods.GetSystemMetrics(NativeMethods.SM_CYHSCROLL)) +
                (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CYBORDER));
            if (_hwnd != IntPtr.Zero &&
                _hasAppliedBounds &&
                NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect))
            {
                return CalculateMinimumOuterHeight(
                    requiredClientHeight,
                    GetRectHeight(_appliedBounds),
                    GetRectHeight(clientRect),
                    fallbackChromeHeight);
            }

            return requiredClientHeight + Math.Max(0, fallbackChromeHeight);
        }
    }

    internal static int CalculateMinimumOuterHeight(
        int requiredClientHeight,
        int currentOuterHeight,
        int currentClientHeight,
        int fallbackChromeHeight = 0) =>
        Math.Max(1, requiredClientHeight) +
        Math.Max(
            Math.Max(0, fallbackChromeHeight),
            Math.Max(0, currentOuterHeight - currentClientHeight));

    internal static int CalculateRequiredClientHeightForOneDataLine(
        int lineHeight,
        bool hasHeader) =>
        Math.Max(1, lineHeight) * (hasHeader ? 2 : 1);

    public void Create(IntPtr parentHwnd, IntPtr hInstance)
    {
        EnsureWindowClassRegistered(hInstance);
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            WindowClassName,
            string.Empty,
            WindowStyle,
            0,
            0,
            1,
            1,
            parentHwnd,
            IntPtr.Zero,
            hInstance,
            GCHandle.ToIntPtr(_selfHandle));

        if (_hwnd == IntPtr.Zero)
        {
            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            throw new InvalidOperationException("CreateWindowExW failed for viewport pane.");
        }

        AppTheme.ApplyControl(_hwnd);
    }

    public void SetBounds(NativeMethods.RECT rect, bool visible)
    {
        int width = GetRectWidth(rect);
        int height = GetRectHeight(rect);
        bool nextVisible = visible && width > 0 && height > 0;
        bool hadAppliedBounds = _hasAppliedBounds;
        bool boundsChanged = !_hasAppliedBounds || !RectEquals(_appliedBounds, rect);
        bool visibilityChanged = !hadAppliedBounds || _isVisible != nextVisible;
        if (!boundsChanged && !visibilityChanged)
        {
            return;
        }

        if (boundsChanged)
        {
            NativeMethods.MoveWindow(_hwnd, rect.left, rect.top, width, height, false);
        }

        if (visibilityChanged)
        {
            NativeMethods.ShowWindow(_hwnd, nextVisible ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        _hasAppliedBounds = true;
        _appliedBounds = rect;
        _isVisible = nextVisible;
    }

    public void Reparent(IntPtr parentHwnd)
    {
        if (_hwnd == IntPtr.Zero || NativeMethods.GetParent(_hwnd) == parentHwnd)
        {
            return;
        }

        NativeMethods.SetParent(_hwnd, parentHwnd);
        _hasAppliedBounds = false;
    }

    public void SetHighlightRules(IReadOnlyList<CompiledHighlightRule> rules)
    {
        _highlightRules = rules;
        _highlightStyleCache.Clear();
        ClearHighlightBrushes();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
            if (_reader is not null)
            {
                QueueViewportRequest(ViewportRequestKind.RefreshHighlighting, visibleLines: VisibleDataLineCount);
            }
        }
    }

    public int GetVisibleDataLineCount(IViewportReader? reader) => Math.Max(1, _visibleLineCount - GetHeaderLineCount(reader));

    public void SetStatus(string statusText, bool disposeReader = true, bool preserveColumnWidths = false)
    {
        if (!disposeReader && _reader is null && _statusText == statusText)
        {
            return;
        }

        ResetColumnResizeState(clearManualWidths: !preserveColumnWidths);
        ClearSelection(invalidate: false);
        if (disposeReader)
        {
            _reader?.Dispose();
            _reader = null;
            _highlightStyleCache.Clear();
        }

        _statusText = statusText;
        ResetViewportAsyncState();
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        ReportNewContent();
    }

    public void SetReader(
        IViewportReader reader,
        int preloadedVisibleLines,
        bool preserveColumnWidths = false,
        bool preserveSelection = false,
        long? resizeSourceOffset = null)
    {
        bool canPreserveColumnState = CanPreserveColumnState(reader, preserveColumnWidths);
        if (!_isColumnResizing || !canPreserveColumnState)
        {
            ResetColumnResizeState(clearManualWidths: !canPreserveColumnState);
        }

        if (!preserveSelection)
        {
            ClearSelection(invalidate: false);
        }
        else if (!canPreserveColumnState && (reader is IColumnViewportReader || _reader is IColumnViewportReader))
        {
            // The selected text belongs to a column that may no longer exist.
            ClearTextSelection(invalidate: false);
        }

        if (preserveSelection && (reader is TableProjectedViewport || _reader is TableProjectedViewport))
        {
            MoveSelectionToColumns(reader as TableProjectedViewport);
        }

        _reader?.Dispose();
        _reader = reader;
        _highlightStyleCache.Clear();
        _statusText = string.Empty;
        ResetViewportAsyncState();
        UpdateScrollBar();
        bool viewportRequestQueued = false;
        if (VisibleDataLineCount != Math.Max(1, preloadedVisibleLines))
        {
            QueueViewportRequest(
                resizeSourceOffset.HasValue ? ViewportRequestKind.LoadAtOffset : ViewportRequestKind.LoadAtPercentage,
                requestedPercentage: _reader.ScrollPercentage,
                requestedOffset: resizeSourceOffset.GetValueOrDefault(),
                visibleLines: VisibleDataLineCount);
            viewportRequestQueued = true;
        }

        if (!viewportRequestQueued && _highlightRules.Count > 0)
        {
            QueueViewportRequest(ViewportRequestKind.RefreshHighlighting, visibleLines: VisibleDataLineCount);
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        ReportNewContent();
    }

    // A hidden pane is not painted, so a new reader or status would not be followed by any message.
    private void ReportNewContent()
    {
        if (MessageProcessed is not null)
        {
            NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
    }

    // A row has the same key with and without a table. Cells keep their meaning only while the columns are the same.
    private void MoveSelectionToColumns(TableProjectedViewport? table)
    {
        if (table is not null && _reader is TableProjectedViewport previous &&
            previous.ColumnHeaders.SequenceEqual(table.ColumnHeaders))
        {
            return;
        }

        bool selectAllRows = _selectionSelectAllRows;
        ViewportRowSelectionRange[] ranges = [.. _selectionRanges];
        ViewportRowSelectionKey[] excluded = [.. _selectionExcludedRows];
        ViewportRowSelectionKey? anchor = _cellSelectionAnchorKey?.RowKey ?? _selectionAnchorKey;
        ViewportRowSelectionKey? focus = _cellSelectionFocusKey?.RowKey ?? _selectionFocusKey;
        bool rowChosen = _rowChosen;
        ClearSelection(invalidate: false);
        if (!selectAllRows && ranges.Length == 0)
        {
            return;
        }

        _selectionSelectAllRows = selectAllRows;
        _selectionRanges.AddRange(ranges);
        _selectionExcludedRows.UnionWith(excluded);
        if (table is null)
        {
            _selectionAnchorKey = anchor;
            _selectionFocusKey = focus;
            return;
        }

        AddAllCopyableColumns(_cellSelectionColumns, table);
        _cellSelectionAnchorKey = anchor is { } anchorRow ? new GridCellKey(anchorRow, 1) : null;
        _cellSelectionFocusKey = focus is { } focusRow ? new GridCellKey(focusRow, 1) : null;
        _rowChosen = rowChosen;
    }

    public void RefreshReaderDisplayState()
    {
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    public void MarkReaderObservedZero()
    {
        if (_reader is ProjectedViewport projected)
        {
            projected.MarkObservedZeroFileSize();
        }

        _statusText = string.Empty;
        InvalidatePendingViewportRequests();
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    public void ClearReaderObservedZero()
    {
        if (_reader is ProjectedViewport projected)
        {
            projected.ClearObservedZeroFileSize();
        }

        _statusText = string.Empty;
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    public void Focus()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetFocus(_hwnd);
        }
    }

    public bool TryGetSelectedRowKeys(out IReadOnlyList<ViewportRowSelectionKey> selectedKeys)
    {
        selectedKeys = Array.Empty<ViewportRowSelectionKey>();
        if (_reader is not ISelectableViewportReader selectableReader ||
            (!_selectionSelectAllRows && _selectionRanges.Count == 0))
        {
            return false;
        }

        ViewportRowSelectionKey[] excluded = new ViewportRowSelectionKey[_selectionExcludedRows.Count];
        _selectionExcludedRows.CopyTo(excluded);
        try
        {
            selectedKeys = selectableReader.ReadSelectedRowKeys(
                _selectionSelectAllRows,
                _selectionRanges,
                excluded);
        }
        catch (FilteredLineStaleException)
        {
            _onStale?.Invoke(this);
            return false;
        }

        return selectedKeys.Count > 0;
    }

    /// <summary>Returns the screen position of the focused row while it is visible.</summary>
    public bool TryGetFocusedRowBounds(out NativeMethods.RECT bounds)
    {
        bounds = default;
        if (!TryFindCurrentRowIndex(FocusedRow, out int rowIndex))
        {
            return false;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        NativeMethods.POINT origin = default;
        NativeMethods.ClientToScreen(_hwnd, ref origin);
        int top = origin.y + ((GetHeaderLineCount(_reader) + rowIndex) * _lineHeight);
        bounds = new NativeMethods.RECT { left = origin.x, top = top, right = origin.x + client.right, bottom = top + _lineHeight };
        return true;
    }

    public bool TryGetFirstVisibleSourceOffset(out long sourceOffset)
    {
        sourceOffset = 0;
        return _reader is ProjectedViewport projected &&
            projected.TryGetFirstVisibleSourceOffset(out sourceOffset);
    }

    public SavedViewportState? CaptureSessionView()
    {
        if (_reader is not ProjectedViewport projected)
        {
            return null;
        }

        bool isResult = projected is IRowOrdinalViewportReader;
        string[]? headers = null;
        int[]? widths = null;
        if (projected is IColumnViewportReader columns && _manualColumnWidths is not null)
        {
            headers = [.. GetGridHeaders(columns)];
            widths = (int[])_manualColumnWidths.Clone();
        }

        return new SavedViewportState
        {
            SourceOffset = !isResult && projected.TryGetFirstVisibleSourceOffset(out long offset) ? offset : null,
            TopResult = isResult && projected.CurrentRowSelectionKeys.Count > 0 ? projected.CurrentRowSelectionKeys[0] : null,
            HorizontalOffset = _xOffsetChars,
            ColumnHeaders = headers,
            ColumnWidths = widths
        };
    }

    public void RestoreSessionPresentation(SavedViewportState view)
    {
        if (_reader is IColumnViewportReader columns &&
            view.GetMatchingColumnWidths(GetGridHeaders(columns), (int.MaxValue / Math.Max(1, _charWidth)) / 2) is int[] widths)
        {
            _manualColumnWidths = widths;
            UpdateScrollBar();
        }

        SetHorizontalOffset(view.HorizontalOffset);
    }

    public void SelectRowByOffset(long offset)
    {
        SelectLoadedRowByOffset(offset);
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    public void SynchronizeToSourceOffset(long offset, long interactionOrder)
    {
        if (_reader is null || interactionOrder == 0 || interactionOrder < _latestInteractionOrder)
        {
            return;
        }

        SuspendTailFollow();
        QueueViewportRequest(ViewportRequestKind.LoadAtOffset, requestedOffset: offset, visibleLines: VisibleDataLineCount,
            selectRowAfterLoad: true, synchronizationOrder: interactionOrder);
    }

    public bool SynchronizeToSearchResult(ViewportRowSelectionKey rowKey, long interactionOrder)
    {
        if (interactionOrder == 0 || interactionOrder < _latestInteractionOrder || _reader is not IRowOrdinalViewportReader ordinalReader ||
            !ordinalReader.TryGetRowOrdinal(rowKey, out long rowOrdinal))
        {
            return false;
        }

        return QueueSearchKeyboardSelectionAtRowOrdinal(
            rowOrdinal,
            selectedColumn: -1,
            extendSelection: false,
            activate: false,
            synchronizationOrder: interactionOrder);
    }

    public void QueueTailRefreshIfAtEnd()
    {
        if (_reader is not ProjectedViewport { Source: LogRecordSource } visualReader || _hwnd == IntPtr.Zero)
        {
            _tailRefreshPending = false;
            _fileSizeRefreshPending = false;
            return;
        }

        if (!visualReader.IsAtEnd || _tailFollowSuspended)
        {
            _tailRefreshPending = false;
            if (ViewportWorkerRunning || _pendingViewportRequest is not null)
            {
                _fileSizeRefreshPending = true;
                return;
            }

            QueueViewportRequest(ViewportRequestKind.ReloadAfterFileChange, visibleLines: VisibleDataLineCount);
            return;
        }

        if (_pendingViewportRequest is ViewportRequest { Kind: ViewportRequestKind.RefreshTailIfAtEnd })
        {
            return;
        }

        if (ViewportWorkerRunning ||
            _pendingViewportRequest is ViewportRequest { Kind: not ViewportRequestKind.RefreshTailIfAtEnd })
        {
            _tailRefreshPending = true;
            return;
        }

        _tailRefreshPending = false;
        QueueViewportRequest(ViewportRequestKind.RefreshTailIfAtEnd, visibleLines: VisibleDataLineCount);
    }

    public void QueueReloadAfterFileChange()
    {
        if (_reader is not ProjectedViewport || _hwnd == IntPtr.Zero)
        {
            _fileSizeRefreshPending = false;
            return;
        }

        _tailRefreshPending = false;
        if (ViewportWorkerRunning || _pendingViewportRequest is not null)
        {
            _fileSizeRefreshPending = true;
            return;
        }

        QueueViewportRequest(ViewportRequestKind.ReloadAfterFileChange, visibleLines: VisibleDataLineCount);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        if (_hwnd != IntPtr.Zero && NativeMethods.DestroyWindow(_hwnd))
        {
            return;
        }

        DisposeWindowResources();
    }

    private void DisposeWindowResources()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ResetColumnResizeState(clearManualWidths: true);
        ClearSelection(invalidate: false);
        _reader?.Dispose();
        _reader = null;
        ResetViewportAsyncState();
        ClearHighlightBrushes();
        _highlightStyleCache.Clear();
    }

    private static void EnsureWindowClassRegistered(IntPtr hInstance)
    {
        lock (s_registrationSync)
        {
            if (s_registered)
            {
                return;
            }

            NativeMethods.WNDCLASSEXW wc = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW | NativeMethods.CS_DBLCLKS,
                lpfnWndProc = s_wndProc,
                hInstance = hInstance,
                hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
                hbrBackground = IntPtr.Zero,
                lpszClassName = WindowClassName
            };

            ushort atom = NativeMethods.RegisterClassExW(ref wc);
            if (atom == 0)
            {
                throw new InvalidOperationException("RegisterClassExW failed for viewport pane.");
            }

            s_registered = true;
        }
    }

    private void ResetViewportAsyncState()
    {
        _latestViewportRequestId = ++_nextViewportRequestId;
        _activeViewportRequestId = 0;
        _tailRefreshPending = false;
        _fileSizeRefreshPending = false;
        _tailFollowSuspended = false;
        _pendingViewportRequest = null;
        CancelKeyboardCommands();
    }

    private void InvalidatePendingViewportRequests()
    {
        _latestViewportRequestId = ++_nextViewportRequestId;
        _pendingViewportRequest = null;
        _tailRefreshPending = false;
        _fileSizeRefreshPending = false;
        CancelKeyboardCommands();
    }

    private void QueuePendingTailRefreshIfReady()
    {
        if (!_tailRefreshPending || ViewportWorkerRunning || _pendingViewportRequest is not null)
        {
            return;
        }

        if (_reader is not ProjectedViewport { Source: LogRecordSource })
        {
            _tailRefreshPending = false;
            return;
        }

        _tailRefreshPending = false;
        QueueViewportRequest(ViewportRequestKind.RefreshTailIfAtEnd, visibleLines: VisibleDataLineCount);
    }

    private void RefreshPendingFileSizeIfReady()
    {
        if (!_fileSizeRefreshPending || ViewportWorkerRunning || _pendingViewportRequest is not null)
        {
            return;
        }

        _fileSizeRefreshPending = false;
        QueueViewportRequest(ViewportRequestKind.ReloadAfterFileChange, visibleLines: VisibleDataLineCount);
    }

    private void SuspendTailFollow()
    {
        _tailRefreshPending = false;
        _tailFollowSuspended = true;
    }

    private void ResumeTailFollowIfAtEnd()
    {
        if (_reader is ProjectedViewport { Source: LogRecordSource, IsAtEnd: true })
        {
            _tailFollowSuspended = false;
        }
    }

    private long QueueViewportRequest(ViewportRequestKind kind, int deltaLines = 0, double requestedPercentage = 0d, long requestedOffset = 0L, long requestedRowOrdinal = 0L, int? visibleLines = null, bool selectRowAfterLoad = false, bool preserveTextSelection = false, ViewportRowSelectionKey? selectionFocus = null, int selectionFocusSegment = 0, bool fromKeyboard = false, long synchronizationOrder = 0)
    {
        if (_reader is null || _hwnd == IntPtr.Zero || (synchronizationOrder != 0 && synchronizationOrder < _latestInteractionOrder))
        {
            return 0L;
        }

        if (fromKeyboard)
        {
            ClearPendingSearchKeyboardSelection();
        }
        else
        {
            CancelKeyboardCommands();
            if (synchronizationOrder != 0)
            {
                _latestInteractionOrder = synchronizationOrder;
            }
        }

        if (kind != ViewportRequestKind.RefreshHighlighting && !preserveTextSelection)
        {
            ClearTextSelection(invalidate: false);
        }
        if (kind is ViewportRequestKind.RefreshTailIfAtEnd or ViewportRequestKind.ReloadAfterFileChange)
        {
            _highlightStyleCache.Clear();
        }
        int effectiveVisible = Math.Max(1, visibleLines ?? VisibleDataLineCount);
        var request = new ViewportRequest(
            Id: ++_nextViewportRequestId,
            Kind: kind,
            DeltaLines: deltaLines,
            RequestedPercentage: requestedPercentage,
            RequestedOffset: requestedOffset,
            RequestedRowOrdinal: requestedRowOrdinal,
            VisibleLines: effectiveVisible,
            SelectRowAfterLoad: selectRowAfterLoad,
            SelectionFocus: selectionFocus,
            SelectionFocusSegment: selectionFocusSegment,
            KeyboardOrder: fromKeyboard ? _keyboardActivationOrder : 0,
            SynchronizationOrder: synchronizationOrder);

        _latestViewportRequestId = request.Id;
        if (fromKeyboard)
        {
            _keyboardViewportRequestId = request.Id;
        }
        _pendingViewportRequest = request;
        if (!ViewportWorkerRunning)
        {
            DispatchViewportRequest();
        }

        return request.Id;
    }

    private void DispatchViewportRequest()
    {
        if (_reader is null || _pendingViewportRequest is null || ViewportWorkerRunning)
        {
            return;
        }

        ViewportRequest request = _pendingViewportRequest.Value;
        _pendingViewportRequest = null;
        _activeViewportRequestId = request.Id;

        IViewportReader workerReader = _reader.CloneForWorker();
        IReadOnlyList<CompiledHighlightRule> highlightRules = _highlightRules;
        Dictionary<ViewportHighlightGroupKey, HighlightStyle?> highlightStyleCache = new(_highlightStyleCache);
        IntPtr hwnd = _hwnd;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var result = new ViewportWorkerResult
            {
                RequestId = request.Id,
                KeyboardOrder = request.KeyboardOrder,
                SynchronizationOrder = request.SynchronizationOrder,
                IsFileReload = request.Kind is ViewportRequestKind.RefreshTailIfAtEnd or ViewportRequestKind.ReloadAfterFileChange,
                VisibleLines = request.VisibleLines,
                SelectRowAfterLoad = request.SelectRowAfterLoad,
                SelectedOffset = request.RequestedOffset
            };
            try
            {
                switch (request.Kind)
                {
                    case ViewportRequestKind.LoadAtPercentage:
                        workerReader.ReadFromPercentage(request.RequestedPercentage, request.VisibleLines);
                        break;
                    case ViewportRequestKind.LoadAtRowOrdinal:
                        if (workerReader is ProjectedViewport filteredReader)
                        {
                            filteredReader.ReadFromRowOrdinal(request.RequestedRowOrdinal, request.VisibleLines);
                        }
                        else
                        {
                            workerReader.ReadFromPercentage(request.RequestedPercentage, request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.LoadAtOffset:
                        if (workerReader is ProjectedViewport offsetReader)
                        {
                            offsetReader.ReadFromOffset(request.RequestedOffset, request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.ScrollByLines:
                        if (workerReader is ProjectedViewport scrollReader)
                        {
                            scrollReader.ScrollByLines(request.DeltaLines, request.VisibleLines);
                        }
                        else if (request.DeltaLines >= 0)
                        {
                            workerReader.ReadNext(request.DeltaLines);
                        }
                        else
                        {
                            workerReader.ReadPrevious(-request.DeltaLines);
                        }
                        break;
                    case ViewportRequestKind.MovePageSelection:
                        if (workerReader is ProjectedViewport pageReader)
                        {
                            result.SelectionIndex = pageReader.MovePageSelection(
                                request.SelectionFocus, request.SelectionFocusSegment, request.DeltaLines, request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.MoveAdjacentRecordSelection:
                        if (workerReader is ProjectedViewport recordReader && request.SelectionFocus is { } focus)
                        {
                            result.SelectionIndex = recordReader.MoveAdjacentRecordSelection(
                                focus, request.SelectionFocusSegment, request.DeltaLines, request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.JumpHome:
                        workerReader.ReadFromPercentage(0d, request.VisibleLines);
                        break;
                    case ViewportRequestKind.JumpEnd:
                        if (workerReader is ProjectedViewport endReader)
                        {
                            // The selection must reach the end that the file has now.
                            endReader.RefreshFileSize();
                        }

                        workerReader.ReadFromPercentage(100d, request.VisibleLines);
                        break;
                    case ViewportRequestKind.RefreshTailIfAtEnd:
                        if (workerReader is ProjectedViewport visualReader)
                        {
                            visualReader.RefreshTail(request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.ReloadAfterFileChange:
                        if (workerReader is ProjectedViewport changedReader)
                        {
                            changedReader.ReloadAfterFileChange(request.VisibleLines);
                        }

                        break;
                    case ViewportRequestKind.RefreshHighlighting:
                        break;
                }

                result.HighlightStyleCache = PrepareHighlightStyleCache(
                    workerReader,
                    highlightRules,
                    highlightStyleCache);
                result.Success = true;
                result.Reader = workerReader;
            }
            catch (FilteredLineStaleException ex)
            {
                result.Success = false;
                result.IsStale = true;
                result.Message = ex.Message;
                workerReader.Dispose();
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = ex.Message;
                workerReader.Dispose();
            }

            GCHandle handle = GCHandle.Alloc(result);
            if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_VIEWPORT_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
            {
                result.Reader?.Dispose();
                handle.Free();
            }
        });
    }

    private void OnViewportComplete(IntPtr lParam)
    {
        GCHandle handle = GCHandle.FromIntPtr(lParam);
        var result = (ViewportWorkerResult?)handle.Target;
        handle.Free();
        if (result is null)
        {
            return;
        }

        if (result.RequestId != _activeViewportRequestId)
        {
            result.Reader?.Dispose();
            return;
        }

        _activeViewportRequestId = 0;
        bool isCurrentRequest = result.RequestId == _latestViewportRequestId &&
            (result.SynchronizationOrder == 0 || result.SynchronizationOrder >= _latestInteractionOrder);
        bool completedKeyboardRequest = isCurrentRequest && result.RequestId == _keyboardViewportRequestId;
        bool expectSelection = _pendingSearchKeyboardSelectionRequestId == result.RequestId &&
            _pendingSearchKeyboardSelection is not (PendingSearchKeyboardSelection.None or
                PendingSearchKeyboardSelection.RevealGridColumnStart or PendingSearchKeyboardSelection.RevealGridColumnEnd);
        bool appliedViewport = isCurrentRequest && result.Success && result.Reader is not null;
        bool appliedSelection = false;

        if (result.IsFileReload && !isCurrentRequest)
        {
            // The newer request keeps the rows that were already loaded, so the file still has to be read.
            _fileSizeRefreshPending = true;
        }

        if (appliedViewport)
        {
            _reader?.Dispose();
            _reader = result.Reader!;
            if (result.IsFileReload)
            {
                FileVersion++;
            }

            ReplaceHighlightStyleCache(result.HighlightStyleCache);
            ResumeTailFollowIfAtEnd();
            UpdateScrollBar();
            if (result.SelectRowAfterLoad)
            {
                SelectLoadedRowByOffset(result.SelectedOffset);
            }

            long previousOrder = _keyboardActivationOrder;
            _keyboardActivationOrder = result.KeyboardOrder;
            try
            {
                appliedSelection = ApplyPendingSearchKeyboardSelection(result.RequestId, result.SelectionIndex);
            }
            finally
            {
                _keyboardActivationOrder = previousOrder;
            }

            if (_reader is IRowListViewportReader list)
            {
                SettleList(list, result.VisibleLines, appliedSelection);
            }

            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
        else
        {
            if (completedKeyboardRequest || result.RequestId == _pendingSearchKeyboardSelectionRequestId)
            {
                CancelKeyboardCommands();
            }

            if (isCurrentRequest && result.IsStale)
            {
                _onStale?.Invoke(this);
            }

            result.Reader?.Dispose();
        }

        if (completedKeyboardRequest && _keyboardViewportRequestId == result.RequestId)
        {
            _keyboardViewportRequestId = 0;
            if (appliedViewport && (!expectSelection || appliedSelection))
            {
                DispatchKeyboardCommands();
            }
            else
            {
                CancelKeyboardCommands();
            }
        }

        if (_pendingViewportRequest is not null)
        {
            DispatchViewportRequest();
            return;
        }

        RefreshPendingFileSizeIfReady();
        QueuePendingTailRefreshIfReady();
    }

    // The next key that waits needs the final columns, bars and number of lines.
    private void SettleList(IRowListViewportReader list, int requestedLines, bool selected)
    {
        _keepListSelectionVisible = selected;
        if (requestedLines != VisibleDataLineCount)
        {
            ReadListRows(list, requestedLines);
            UpdateScrollBar();
        }

        MessageProcessed?.Invoke();
        _keepListSelectionVisible = false;

        // A column that became wider moves the next ones to the side.
        if (selected && !_keepKeyboardHorizontalOffset && _cellSelectionFocusKey is { } cell)
        {
            EnsureGridColumnVisible(cell.ColumnIndex);
        }
    }

    // A list is in memory. Another request would cancel the keys that wait.
    private void ReadListRows(IRowListViewportReader list, int previousLines)
    {
        int lines = VisibleDataLineCount;
        long top = list.TopRow;
        if (top > 0 && top + previousLines >= list.RowCount)
        {
            top = Math.Max(0, list.RowCount - lines);
        }

        if (_keepListSelectionVisible && TryFindCurrentRowIndex(_cellSelectionFocusKey?.RowKey, out int index))
        {
            top = ProjectedViewport.GetNearestTopRowOrdinal(top, list.TopRow + index, lines);
        }

        list.ReadFromPercentage(list.GetRowPercentage((int)top), lines);
    }

    private void OnSize()
    {
        int previousVisibleDataLineCount = VisibleDataLineCount;
        UpdateScrollBar();
        if (_reader is not null and not IRowListViewportReader &&
            _reader.HasContent &&
            VisibleDataLineCount != previousVisibleDataLineCount)
        {
            if (_reader is ProjectedViewport { Source: FilteredLogRecordSource filteredReader })
            {
                if (filteredReader.IsAtEnd)
                {
                    QueueViewportRequest(
                        ViewportRequestKind.LoadAtPercentage,
                        requestedPercentage: 100d,
                        visibleLines: VisibleDataLineCount);
                }
                else
                {
                    QueueViewportRequest(
                        ViewportRequestKind.LoadAtRowOrdinal,
                        requestedPercentage: _reader.ScrollPercentage,
                        requestedRowOrdinal: filteredReader.TopRecordOrdinal,
                        visibleLines: VisibleDataLineCount);
                }
            }
            else
            {
                QueueViewportRequest(
                    ViewportRequestKind.LoadAtPercentage,
                    requestedPercentage: _reader.ScrollPercentage,
                    visibleLines: VisibleDataLineCount);
            }
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private void OnHScroll(IntPtr wParam)
    {
        int command = NativeMethods.LowWord(wParam);
        int trackPos = NativeMethods.HighWord(wParam);
        if (command is NativeMethods.SB_THUMBPOSITION or NativeMethods.SB_THUMBTRACK)
        {
            NativeMethods.SCROLLINFO si = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_TRACKPOS
            };
            if (NativeMethods.GetScrollInfo(_hwnd, NativeMethods.SB_HORZ, ref si))
            {
                trackPos = si.nTrackPos;
            }
        }

        int visibleColumns = GetHorizontalVisibleColumnCount();
        int maxOffset = Math.Max(0, GetContentWidthChars() - visibleColumns);
        int nextOffset = _xOffsetChars;
        switch (command)
        {
            case NativeMethods.SB_LINELEFT:
                nextOffset--;
                break;
            case NativeMethods.SB_LINERIGHT:
                nextOffset++;
                break;
            case NativeMethods.SB_PAGELEFT:
                nextOffset -= visibleColumns;
                break;
            case NativeMethods.SB_PAGERIGHT:
                nextOffset += visibleColumns;
                break;
            case NativeMethods.SB_LEFT:
                nextOffset = 0;
                break;
            case NativeMethods.SB_RIGHT:
                nextOffset = maxOffset;
                break;
            case NativeMethods.SB_THUMBPOSITION:
            case NativeMethods.SB_THUMBTRACK:
                nextOffset = trackPos;
                break;
            default:
                return;
        }

        ScrollHorizontally(nextOffset);
    }

    private void OnVScroll(IntPtr wParam)
    {
        int command = NativeMethods.LowWord(wParam);
        int trackPos = NativeMethods.HighWord(wParam);
        double trackPercentage = (Math.Clamp(trackPos, 0, ScrollRange) * 100d) / ScrollRange;
        if (command is NativeMethods.SB_THUMBPOSITION or NativeMethods.SB_THUMBTRACK)
        {
            NativeMethods.SCROLLINFO si = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_TRACKPOS | NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE
            };
            if (NativeMethods.GetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref si))
            {
                trackPos = si.nTrackPos;
                trackPercentage = _reader is IRowListViewportReader list
                    ? list.GetRowPercentage(trackPos)
                    : ScrollTrackPositionToPercentage(trackPos, si);
            }
        }

        Scroll(command, trackPercentage);
    }

    private void OnMouseWheel(IntPtr wParam)
    {
        int delta = NativeMethods.HighWord(wParam);
        if ((NativeMethods.LowWord(wParam) & NativeMethods.MK_CONTROL) != 0)
        {
            int accumulated = _horizontalWheelRemainder + delta;
            int notches = accumulated / NativeMethods.WHEEL_DELTA;
            _horizontalWheelRemainder = accumulated % NativeMethods.WHEEL_DELTA;
            if (notches != 0)
            {
                ScrollHorizontally(_xOffsetChars - notches * WheelCharsPerNotch, preserveTextSelection: true);
            }

            return;
        }

        _horizontalWheelRemainder = 0;
        int steps = (delta / NativeMethods.WHEEL_DELTA) * WheelLinesPerNotch;
        if (steps != 0)
        {
            ScrollByLines(-steps);
        }
    }

    private void OnMouseMove(IntPtr lParam)
    {
        int x = NativeMethods.LowWord(lParam);
        int y = NativeMethods.HighWord(lParam);
        if (_isColumnResizing)
        {
            UpdateColumnResize(x);
            SetResizeCursor();
            return;
        }

        if (_isSelectingText)
        {
            UpdateTextSelection(x, y);
            return;
        }

        if (_isSelectingRows)
        {
            UpdateRowSelection(x, y);
            return;
        }

        if (_isSelectingCells)
        {
            UpdateCellSelection(x, y);
            return;
        }

        if (_isSelectingGridAxis)
        {
            UpdateGridAxisSelection(x, y);
            return;
        }

        if (IsHostVerticalResizeHit(y))
        {
            _hoverResizeColumnIndex = -1;
            SetVerticalResizeCursor();
            return;
        }

        int nextHover = HitTestColumnResize(x, y);
        if (_hoverResizeColumnIndex != nextHover)
        {
            _hoverResizeColumnIndex = nextHover;
        }

        if (_hoverResizeColumnIndex >= 0)
        {
            SetResizeCursor();
        }
    }

    private void OnLButtonDown(IntPtr lParam)
    {
        int x = NativeMethods.LowWord(lParam);
        int y = NativeMethods.HighWord(lParam);
        if (TryBeginHostVerticalResize(y))
        {
            return;
        }

        _mouseSelectionOrder = RecordDirectInteraction();
        Focus();
        CancelKeyboardCommands();
        if (TryBeginArmedTextSelection(x, y))
        {
            return;
        }

        ClearTextSelection(invalidate: true);

        int resizeColumn = HitTestColumnResize(x, y);
        if (resizeColumn >= 0)
        {
            BeginColumnResize(resizeColumn, x);
            return;
        }

        if (IsCellSelectionMode)
        {
            if (!TryHandleGridAxisClick(x, y) && !BeginCellSelection(x, y))
            {
                ClearSelection(invalidate: true);
            }

            return;
        }

        if (!BeginRowSelection(x, y))
        {
            ClearSelection(invalidate: true);
        }
    }

    private void OnLButtonUp()
    {
        if (_isColumnResizing)
        {
            EndColumnResize();
            return;
        }

        if (_isSelectingText)
        {
            EndTextSelection();
            return;
        }

        if (_isSelectingRows)
        {
            EndRowSelection();
            return;
        }

        if (_isSelectingCells)
        {
            EndCellSelection();
            return;
        }

        if (_isSelectingGridAxis)
        {
            EndGridAxisSelection();
        }
    }

    private void OnLButtonDoubleClick(IntPtr lParam)
    {
        RecordDirectInteraction();
        Focus();
        int x = NativeMethods.LowWord(lParam);
        int y = NativeMethods.HighWord(lParam);
        int resizeColumn = HitTestColumnResize(x, y);
        if (resizeColumn >= 0)
        {
            AutoFitColumn(resizeColumn);
            return;
        }

        if (TryRequestRowDetails(x, y) || BeginTextSelectionFromDoubleClick(x, y))
        {
            return;
        }
    }

    // In Text, a double click still selects a word.
    private bool TryRequestRowDetails(int x, int y)
    {
        int rowIndex = GetDataRowIndexFromY(y, clamp: false);
        if (_onRowDetailsRequested is null || _reader is not TableProjectedViewport || IsControlKeyDown() || IsShiftKeyDown() ||
            !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        if (IsFixedColumnHit(x))
        {
            ClearTextSelection(invalidate: true);
            SelectSingleGridRow(rowIndex, rowKey);
        }
        else if (TryHitTestGridCell(x, y, out _, out int column) && !IsTextColumn(column))
        {
            ClearTextSelection(invalidate: true);
            SelectSingleGridCell(rowIndex, column, activate: false, ensureColumnVisible: false);
        }
        else
        {
            return false;
        }

        _onRowDetailsRequested();
        return true;
    }

    private void OnFocusChanged(bool hasFocus)
    {
        if (_hasFocus == hasFocus)
        {
            return;
        }

        _hasFocus = hasFocus;
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    public void SelectFirstVisibleRowIfUnselected()
    {
        if (HasSelection || !TryGetCurrentRowSelection(0, out ViewportRowSelectionKey key, out _))
        {
            return;
        }

        int dataTop = GetHeaderLineCount(_reader) * _lineHeight;
        NativeMethods.POINT firstRow = new() { y = dataTop };
        IntPtr parent = NativeMethods.GetParent(_hwnd);
        if (!NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client) ||
            client.right <= 0 || dataTop >= client.bottom ||
            !NativeMethods.ClientToScreen(_hwnd, ref firstRow) ||
            !NativeMethods.ScreenToClient(parent, ref firstRow) ||
            !NativeMethods.GetClientRect(parent, out NativeMethods.RECT parentClient) ||
            firstRow.x >= parentClient.right || firstRow.y >= parentClient.bottom)
        {
            return;
        }

        if (IsCellSelectionMode)
        {
            SelectSingleGridRow(0, key);
        }
        else
        {
            SelectSingleCurrentRow(0, activate: false);
        }
    }

    private bool OnSetCursor()
    {
        if (TryGetClientCursorY(out int y) && IsHostVerticalResizeHit(y))
        {
            SetVerticalResizeCursor();
            return true;
        }

        if (_isColumnResizing || _hoverResizeColumnIndex >= 0)
        {
            SetResizeCursor();
            return true;
        }

        return false;
    }

    private bool IsHostVerticalResizeHit(int y) =>
        !_isColumnResizing &&
        !_isSelectingText &&
        !_isSelectingRows &&
        !_isSelectingCells &&
        !_isSelectingGridAxis &&
        (_onHostVerticalResizeHit?.Invoke(this, y) ?? false);

    private bool TryBeginHostVerticalResize(int y) =>
        _onHostVerticalResizeBegin?.Invoke(this, y) ?? false;

    private bool TryGetClientCursorY(out int y)
    {
        y = int.MinValue;
        if (!NativeMethods.GetCursorPos(out NativeMethods.POINT point))
        {
            return false;
        }

        if (!NativeMethods.ScreenToClient(_hwnd, ref point))
        {
            return false;
        }

        y = point.y;
        return true;
    }

    private bool BeginTextSelectionFromDoubleClick(int x, int y)
    {
        if (_reader is IColumnViewportReader)
        {
            return BeginGridTextSelectionFromDoubleClick(x, y);
        }

        if (!TryHitTestMainTextRow(x, y, out int rowIndex, out ViewportRowSelectionKey rowKey, out string text))
        {
            return false;
        }

        if (!TryGetTextWordCharIndexFromX(x, text, out int localCharIndex))
        {
            return false;
        }

        ClearSelection(invalidate: false);
        if (TryGetTextSelectionContext(rowIndex, out ViewportTextSegmentKey segmentKey, out ViewportTextSelectionContext context, out ViewportTextSegmentRange segmentRange))
        {
            int globalCharIndex = Math.Clamp(segmentRange.Start + localCharIndex, segmentRange.Start, segmentRange.Start + segmentRange.Length);
            if (TryGetWordSelection(context.Text, globalCharIndex, out int wordStart, out int wordEnd))
            {
                StartLogicalTextSelection(
                    rowIndex,
                    segmentKey,
                    context,
                    wordStart,
                    wordEnd,
                    captureMouse: true,
                    columnIndex: -1,
                    TextSelectionGranularity.Word,
                    wordStart,
                    wordEnd);
            }
            else
            {
                GetSingleCharacterSelectionRange(context.Text, globalCharIndex, out int charStart, out int charEnd);
                StartLogicalTextSelection(
                    rowIndex,
                    segmentKey,
                    context,
                    charStart,
                    charEnd,
                    captureMouse: true,
                    columnIndex: -1,
                    TextSelectionGranularity.Word,
                    charStart,
                    charEnd);
            }
        }
        else
        {
            if (TryGetWordSelection(text, localCharIndex, out int wordStart, out int wordEnd))
            {
                StartTextSelection(
                    rowIndex,
                    rowKey,
                    wordStart,
                    wordEnd,
                    captureMouse: true,
                    columnIndex: -1,
                    TextSelectionGranularity.Word,
                    wordStart,
                    wordEnd);
            }
            else
            {
                GetSingleCharacterSelectionRange(text, localCharIndex, out int charStart, out int charEnd);
                StartTextSelection(
                    rowIndex,
                    rowKey,
                    charStart,
                    charEnd,
                    captureMouse: true,
                    columnIndex: -1,
                    TextSelectionGranularity.Word,
                    charStart,
                    charEnd);
            }
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        ArmTextSelectionDragThreshold(x, y);
        return true;
    }

    private bool BeginGridTextSelectionFromDoubleClick(int x, int y)
    {
        if (!TryHitTestGridTextCell(
                x,
                y,
                out int rowIndex,
                out ViewportRowSelectionKey rowKey,
                out int columnIndex,
                out string text,
                out NativeMethods.RECT cellRect,
                out int widthChars))
        {
            return false;
        }

        if (!TryGetGridCellWordCharIndexFromX(x, cellRect, widthChars, text, out int localCharIndex))
        {
            return false;
        }

        ClearSelection(invalidate: false);
        if (IsTextColumn(columnIndex) &&
            TryGetTextSelectionContext(rowIndex, out ViewportTextSegmentKey segmentKey, out ViewportTextSelectionContext context, out ViewportTextSegmentRange segmentRange))
        {
            int globalCharIndex = Math.Clamp(segmentRange.Start + localCharIndex, segmentRange.Start, segmentRange.Start + segmentRange.Length);
            if (TryGetWordSelection(context.Text, globalCharIndex, out int wordStart, out int wordEnd))
            {
                StartLogicalTextSelection(
                    rowIndex,
                    segmentKey,
                    context,
                    wordStart,
                    wordEnd,
                    captureMouse: true,
                    columnIndex: columnIndex,
                    TextSelectionGranularity.Word,
                    wordStart,
                    wordEnd);
            }
            else
            {
                GetSingleCharacterSelectionRange(context.Text, globalCharIndex, out int charStart, out int charEnd);
                StartLogicalTextSelection(
                    rowIndex,
                    segmentKey,
                    context,
                    charStart,
                    charEnd,
                    captureMouse: true,
                    columnIndex: columnIndex,
                    TextSelectionGranularity.Word,
                    charStart,
                    charEnd);
            }
        }
        else
        {
            if (TryGetWordSelection(text, localCharIndex, out int wordStart, out int wordEnd))
            {
                StartTextSelection(
                    rowIndex,
                    rowKey,
                    wordStart,
                    wordEnd,
                    captureMouse: true,
                    columnIndex: columnIndex,
                    TextSelectionGranularity.Word,
                    wordStart,
                    wordEnd);
            }
            else
            {
                GetSingleCharacterSelectionRange(text, localCharIndex, out int charStart, out int charEnd);
                StartTextSelection(
                    rowIndex,
                    rowKey,
                    charStart,
                    charEnd,
                    captureMouse: true,
                    columnIndex: columnIndex,
                    TextSelectionGranularity.Word,
                    charStart,
                    charEnd);
            }
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        ArmTextSelectionDragThreshold(x, y);
        return true;
    }

    private bool IsTextColumn(int columnIndex) =>
        _reader is IColumnViewportReader columns && columnIndex == columns.TextColumnIndex;

    private bool TryBeginArmedTextSelection(int x, int y)
    {
        if (!HasTextSelection)
        {
            return false;
        }

        if (_textSelectionSegmentKey is ViewportTextSegmentKey selectedSegment &&
            _textSelectionContext is ViewportTextSelectionContext selectedContext)
        {
            if (IsTextColumn(_textSelectionColumnIndex))
            {
                if (!TryHitTestGridTextCell(
                        x,
                        y,
                        out int gridRowIndex,
                        out _,
                        out int columnIndex,
                        out string gridText,
                        out NativeMethods.RECT cellRect,
                        out int widthChars) ||
                    columnIndex != _textSelectionColumnIndex ||
                    !TryGetTextSelectionContext(gridRowIndex, out ViewportTextSegmentKey gridSegment, out ViewportTextSelectionContext gridContext, out ViewportTextSegmentRange gridRange) ||
                    gridSegment.GroupKey != selectedSegment.GroupKey)
                {
                    return false;
                }

                int localCharIndex = GetGridCellTextCharIndexFromX(x, cellRect, widthChars, gridText);
                int globalCharIndex = Math.Clamp(gridRange.Start + localCharIndex, gridRange.Start, gridRange.Start + gridRange.Length);
                StartLogicalTextSelection(gridRowIndex, gridSegment, gridContext, globalCharIndex, globalCharIndex, captureMouse: true, columnIndex: columnIndex);
                NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
                return true;
            }

            if (_textSelectionColumnIndex == -1 &&
                TryHitTestMainTextRow(x, y, out int logicalMainRowIndex, out _, out string logicalMainText) &&
                TryGetTextSelectionContext(logicalMainRowIndex, out ViewportTextSegmentKey mainSegment, out ViewportTextSelectionContext mainContext, out ViewportTextSegmentRange mainRange) &&
                mainSegment.GroupKey == selectedContext.GroupKey)
            {
                int localCharIndex = GetTextCharIndexFromX(x, logicalMainText);
                int globalCharIndex = Math.Clamp(mainRange.Start + localCharIndex, mainRange.Start, mainRange.Start + mainRange.Length);
                StartLogicalTextSelection(logicalMainRowIndex, mainSegment, mainContext, globalCharIndex, globalCharIndex, captureMouse: true, columnIndex: -1);
                NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
                return true;
            }

            return false;
        }

        if (_textSelectionRowKey is not ViewportRowSelectionKey selectedRowKey)
        {
            return false;
        }

        if (_textSelectionColumnIndex > 0)
        {
            if (!TryHitTestGridTextCell(
                    x,
                    y,
                    out int gridRowIndex,
                    out ViewportRowSelectionKey gridRowKey,
                    out int columnIndex,
                    out string gridText,
                    out NativeMethods.RECT cellRect,
                    out int widthChars) ||
                gridRowKey != selectedRowKey ||
                columnIndex != _textSelectionColumnIndex)
            {
                return false;
            }

            StartTextSelection(
                gridRowIndex,
                gridRowKey,
                GetGridCellTextCharIndexFromX(x, cellRect, widthChars, gridText),
                captureMouse: true,
                columnIndex: columnIndex);
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
            return true;
        }

        if (!TryHitTestMainTextRow(x, y, out int mainRowIndex, out ViewportRowSelectionKey mainRowKey, out string mainText) ||
            mainRowKey != selectedRowKey)
        {
            return false;
        }

        StartTextSelection(mainRowIndex, mainRowKey, GetTextCharIndexFromX(x, mainText), captureMouse: true, columnIndex: -1);
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        return true;
    }

    private void StartTextSelection(int rowIndex, ViewportRowSelectionKey rowKey, int charIndex, bool captureMouse, int columnIndex)
    {
        StartTextSelection(rowIndex, rowKey, charIndex, charIndex, captureMouse, columnIndex);
    }

    private void StartTextSelection(
        int rowIndex,
        ViewportRowSelectionKey rowKey,
        int anchorChar,
        int focusChar,
        bool captureMouse,
        int columnIndex,
        TextSelectionGranularity granularity = TextSelectionGranularity.Character,
        int wordStart = -1,
        int wordEnd = -1)
    {
        _textSelectionDragThresholdArmed = false;
        _isSelectingText = true;
        _textSelectionDataIndex = rowIndex;
        _textSelectionColumnIndex = columnIndex;
        _textSelectionRowKey = rowKey;
        _textSelectionSegmentKey = null;
        _textSelectionContext = null;
        _textSelectionCell = _reader is IColumnViewportReader columns &&
            TryReadGridCellText(columns, rowIndex, columnIndex, out string cellText)
            ? (cellText, columns.ColumnHeaders[columnIndex])
            : null;
        _textSelectionAnchorChar = anchorChar;
        _textSelectionFocusChar = focusChar;
        SetTextSelectionGranularity(granularity, wordStart, wordEnd);
        if (captureMouse)
        {
            NativeMethods.SetCapture(_hwnd);
        }
    }

    private void StartLogicalTextSelection(
        int rowIndex,
        ViewportTextSegmentKey segmentKey,
        ViewportTextSelectionContext context,
        int anchorChar,
        int focusChar,
        bool captureMouse,
        int columnIndex,
        TextSelectionGranularity granularity = TextSelectionGranularity.Character,
        int wordStart = -1,
        int wordEnd = -1)
    {
        _textSelectionDragThresholdArmed = false;
        _isSelectingText = true;
        _textSelectionDataIndex = rowIndex;
        _textSelectionColumnIndex = columnIndex;
        _textSelectionRowKey = null;
        _textSelectionSegmentKey = segmentKey;
        _textSelectionContext = context;
        _textSelectionCell = null;
        _textSelectionAnchorChar = anchorChar;
        _textSelectionFocusChar = focusChar;
        SetTextSelectionGranularity(granularity, wordStart, wordEnd);
        if (captureMouse)
        {
            NativeMethods.SetCapture(_hwnd);
        }
    }

    private void SetTextSelectionGranularity(TextSelectionGranularity granularity, int wordStart = -1, int wordEnd = -1)
    {
        _textSelectionGranularity = granularity;
        _textSelectionWordStart = granularity == TextSelectionGranularity.Word ? wordStart : -1;
        _textSelectionWordEnd = granularity == TextSelectionGranularity.Word ? wordEnd : -1;
    }

    internal static bool TryGetWordSelection(string text, int charIndex, out int start, out int end)
    {
        start = 0;
        end = 0;
        if (string.IsNullOrEmpty(text) ||
            charIndex < 0 ||
            charIndex >= text.Length ||
            !IsLogTokenCharacter(text[charIndex]))
        {
            return false;
        }

        start = charIndex;
        while (start > 0 && IsLogTokenCharacter(text[start - 1]))
        {
            start--;
        }

        end = charIndex + 1;
        while (end < text.Length && IsLogTokenCharacter(text[end]))
        {
            end++;
        }

        return end > start;
    }

    private static bool IsLogTokenCharacter(char value) =>
        char.IsLetterOrDigit(value) ||
        value is '_' or '.' or '-' or '/' or '\\' or ':' or '@';

    internal static bool TryGetSingleCharacterSelection(string text, int charIndex, out int start, out int end)
    {
        start = 0;
        end = 0;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        start = Math.Clamp(charIndex, 0, text.Length - 1);
        end = start + 1;
        return true;
    }

    private static void GetSingleCharacterSelectionRange(string text, int charIndex, out int start, out int end)
    {
        if (!TryGetSingleCharacterSelection(text, charIndex, out start, out end))
        {
            start = 0;
            end = 0;
        }
    }

    internal static void SnapWordSelectionForDrag(
        string text,
        int wordStart,
        int wordEnd,
        int rawFocus,
        out int anchor,
        out int focus)
    {
        int length = text.Length;
        int start = Math.Clamp(wordStart, 0, length);
        int end = Math.Clamp(wordEnd, start, length);
        int raw = Math.Clamp(rawFocus, 0, length);
        if (start >= end)
        {
            anchor = raw;
            focus = raw;
            return;
        }

        if (raw < start)
        {
            anchor = end;
            focus = SnapWordDragBoundary(text, raw, movingLeft: true);
            return;
        }

        if (raw > end || (raw == end && raw < length))
        {
            anchor = start;
            focus = SnapWordDragBoundary(text, raw, movingLeft: false);
            return;
        }

        anchor = start;
        focus = end;
    }

    private static int SnapWordDragBoundary(string text, int rawFocus, bool movingLeft)
    {
        int raw = Math.Clamp(rawFocus, 0, text.Length);
        if (raw >= text.Length)
        {
            return text.Length;
        }

        return TryGetWordSelection(text, raw, out int wordStart, out int wordEnd)
            ? movingLeft ? wordStart : wordEnd
            : movingLeft ? raw : Math.Min(text.Length, raw + 1);
    }

    private int ApplyTextSelectionGranularity(string text, int rawFocus)
    {
        if (_textSelectionGranularity != TextSelectionGranularity.Word)
        {
            return rawFocus;
        }

        SnapWordSelectionForDrag(text, _textSelectionWordStart, _textSelectionWordEnd, rawFocus, out int anchor, out int focus);
        _textSelectionAnchorChar = anchor;
        return focus;
    }

    private void UpdateTextSelection(int x, int y)
    {
        if (IsTextSelectionMouseMoveInsideDragThreshold(x, y))
        {
            return;
        }

        if (_textSelectionSegmentKey is not null &&
            _textSelectionContext is ViewportTextSelectionContext context)
        {
            if (!TryGetLogicalTextSelectionFocus(
                    x,
                    y,
                    context,
                    out int logicalRowIndex,
                    out ViewportTextSegmentKey focusSegment,
                    out ViewportTextSegmentRange segmentRange,
                    out int localCharIndex))
            {
                return;
            }

            _textSelectionDataIndex = logicalRowIndex;
            _textSelectionSegmentKey = focusSegment;
            int rawFocusChar = Math.Clamp(
                segmentRange.Start + localCharIndex,
                segmentRange.Start,
                segmentRange.Start + segmentRange.Length);
            _textSelectionFocusChar = ApplyTextSelectionGranularity(context.Text, rawFocusChar);
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
            return;
        }

        if (_textSelectionRowKey is null || !TryFindCurrentRowIndex(_textSelectionRowKey, out int rowIndex))
        {
            ClearTextSelection(invalidate: true);
            return;
        }

        IReadOnlyList<string> rows = _reader?.CurrentRows ?? Array.Empty<string>();
        if (rowIndex < 0 || rowIndex >= rows.Count)
        {
            ClearTextSelection(invalidate: true);
            return;
        }

        _textSelectionDataIndex = rowIndex;
        if (_textSelectionColumnIndex > 0)
        {
            if (!TryGetGridCellTextAndRect(
                    rowIndex,
                    _textSelectionColumnIndex,
                    out string cellText,
                    out NativeMethods.RECT cellRect,
                    out _,
                    out int widthChars))
            {
                ClearTextSelection(invalidate: true);
                return;
            }

            int rawFocusChar = GetGridCellTextCharIndexFromX(x, cellRect, widthChars, cellText);
            _textSelectionFocusChar = ApplyTextSelectionGranularity(cellText, rawFocusChar);
        }
        else
        {
            int rawFocusChar = GetTextCharIndexFromX(x, rows[rowIndex]);
            _textSelectionFocusChar = ApplyTextSelectionGranularity(rows[rowIndex], rawFocusChar);
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private bool TryGetLogicalTextSelectionFocus(
        int x,
        int y,
        ViewportTextSelectionContext context,
        out int rowIndex,
        out ViewportTextSegmentKey segmentKey,
        out ViewportTextSegmentRange segmentRange,
        out int localCharIndex)
    {
        rowIndex = -1;
        segmentKey = default;
        segmentRange = default;
        localCharIndex = 0;

        int targetRow = GetDataRowIndexFromY(y, clamp: true);
        if (targetRow < 0 ||
            !TryGetTextSelectionContext(targetRow, out segmentKey, out _, out segmentRange) ||
            segmentKey.GroupKey != context.GroupKey)
        {
            return false;
        }

        if (IsTextColumn(_textSelectionColumnIndex))
        {
            if (!TryGetGridCellTextAndRect(
                    targetRow,
                    _textSelectionColumnIndex,
                    out string cellText,
                    out NativeMethods.RECT cellRect,
                    out _,
                    out int widthChars))
            {
                return false;
            }

            localCharIndex = GetGridCellTextCharIndexFromX(x, cellRect, widthChars, cellText);
        }
        else
        {
            IReadOnlyList<string> logicalRows = _reader?.CurrentRows ?? Array.Empty<string>();
            if (targetRow < 0 || targetRow >= logicalRows.Count)
            {
                return false;
            }

            localCharIndex = GetTextCharIndexFromX(x, logicalRows[targetRow]);
        }

        rowIndex = targetRow;
        return true;
    }

    private void EndTextSelection()
    {
        _textSelectionDragThresholdArmed = false;
        _isSelectingText = false;
        NativeMethods.ReleaseCapture();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private void ArmTextSelectionDragThreshold(int x, int y)
    {
        _textSelectionDragThresholdArmed = true;
        _textSelectionDragStartX = x;
        _textSelectionDragStartY = y;
    }

    private bool IsTextSelectionMouseMoveInsideDragThreshold(int x, int y)
    {
        if (!_textSelectionDragThresholdArmed)
        {
            return false;
        }

        int dragWidth = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDRAG));
        int dragHeight = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDRAG));
        if (Math.Abs(x - _textSelectionDragStartX) <= dragWidth &&
            Math.Abs(y - _textSelectionDragStartY) <= dragHeight)
        {
            return true;
        }

        _textSelectionDragThresholdArmed = false;
        return false;
    }

    private bool TryHitTestMainTextRow(int x, int y, out int rowIndex, out ViewportRowSelectionKey rowKey, out string text)
    {
        rowIndex = -1;
        rowKey = default;
        text = string.Empty;
        if (IsCellSelectionMode)
        {
            return false;
        }

        rowIndex = GetDataRowIndexFromY(y, clamp: false);
        return rowIndex >= 0 && TryGetCurrentRowSelection(rowIndex, out rowKey, out text);
    }

    private int GetTextCharIndexFromX(int x, string text)
    {
        int visibleChar = x <= 0 ? 0 : x / Math.Max(1, _charWidth);
        return Math.Clamp(_xOffsetChars + visibleChar, 0, text.Length);
    }

    private bool TryGetTextWordCharIndexFromX(int x, string text, out int charIndex)
    {
        charIndex = -1;
        if (text.Length == 0)
        {
            return false;
        }

        int visibleChar = x <= 0 ? 0 : x / Math.Max(1, _charWidth);
        int candidate = _xOffsetChars + visibleChar;
        if (candidate < 0 || candidate >= text.Length)
        {
            return false;
        }

        charIndex = candidate;
        return true;
    }

    private int GetGridCellTextCharIndexFromX(int x, NativeMethods.RECT cellRect, int widthChars, string text)
    {
        int textLeft = cellRect.left + GridCellPaddingPx;
        int visibleChar = x <= textLeft ? 0 : (x - textLeft) / Math.Max(1, _charWidth);
        int visibleCapacity = Math.Min(text.Length, GetGridTextCapacityChars(widthChars));
        return Math.Clamp(visibleChar, 0, visibleCapacity);
    }

    private bool TryGetGridCellWordCharIndexFromX(
        int x,
        NativeMethods.RECT cellRect,
        int widthChars,
        string text,
        out int charIndex)
    {
        charIndex = -1;
        if (text.Length == 0)
        {
            return false;
        }

        int textLeft = cellRect.left + GridCellPaddingPx;
        int visibleChar = x <= textLeft ? 0 : (x - textLeft) / Math.Max(1, _charWidth);
        int visibleCapacity = Math.Min(text.Length, GetGridTextCapacityChars(widthChars));
        if (visibleChar < 0 || visibleChar >= visibleCapacity)
        {
            return false;
        }

        charIndex = visibleChar;
        return true;
    }

    private bool BeginRowSelection(int x, int y)
    {
        int rowIndex = GetDataRowIndexFromY(y, clamp: false);
        if (rowIndex < 0 || !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        bool control = IsControlKeyDown();
        bool shift = IsShiftKeyDown();
        _isSelectingRows = true;
        _selectionDragMoved = false;
        _selectionMouseStartedWithControl = control;
        _selectionMouseStartedWithShift = shift;
        _selectionMouseDownX = x;
        _selectionMouseDownY = y;
        _selectionDragBaseRanges = new List<ViewportRowSelectionRange>(_selectionRanges);
        _selectionDragBaseExcludedRows = new HashSet<ViewportRowSelectionKey>(_selectionExcludedRows);
        _selectionDragBaseSelectAllRows = _selectionSelectAllRows;
        if (!shift || _selectionAnchorKey is null)
        {
            _selectionAnchorDataIndex = rowIndex;
            _selectionAnchorKey = rowKey;
        }
        else
        {
            TryFindCurrentRowIndex(_selectionAnchorKey, out _selectionAnchorDataIndex);
        }

        SetRowSelectionFocus(rowIndex, rowKey);
        ApplyMouseSelection(rowIndex, isDrag: false);
        NativeMethods.SetCapture(_hwnd);
        return true;
    }

    private void UpdateRowSelection(int x, int y)
    {
        int rowIndex = GetDataRowIndexFromY(y, clamp: true);
        if (rowIndex < 0)
        {
            return;
        }

        if (Math.Abs(x - _selectionMouseDownX) > 2 || Math.Abs(y - _selectionMouseDownY) > 2)
        {
            _selectionDragMoved = true;
        }

        if (rowIndex == _selectionFocusDataIndex)
        {
            return;
        }

        SetRowSelectionFocus(rowIndex, GetCurrentRowSelectionKey(rowIndex));
        ApplyMouseSelection(rowIndex, isDrag: true);
    }

    private void EndRowSelection()
    {
        int activatedRowIndex = _selectionFocusDataIndex;
        bool shouldActivate = !_selectionDragMoved &&
            !_selectionMouseStartedWithControl &&
            !_selectionMouseStartedWithShift &&
            activatedRowIndex >= 0;

        _isSelectingRows = false;
        _selectionDragBaseRanges = null;
        _selectionDragBaseExcludedRows = null;
        _selectionDragBaseSelectAllRows = false;
        _selectionMouseStartedWithControl = false;
        _selectionMouseStartedWithShift = false;
        NativeMethods.ReleaseCapture();

        if (shouldActivate)
        {
            ActivateRowAt(activatedRowIndex, _mouseSelectionOrder);
        }
    }

    private bool BeginCellSelection(int x, int y)
    {
        if (!TryHitTestGridCell(x, y, out int rowIndex, out int columnIndex) ||
            !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        bool control = IsControlKeyDown();
        bool shift = IsShiftKeyDown();
        var key = new GridCellKey(rowKey, columnIndex);
        _isSelectingCells = true;
        _cellSelectionDragMoved = false;
        _cellSelectionDragStartedOnSelected = IsGridCellSelected(key);
        _cellSelectionMouseStartedWithControl = control;
        _cellSelectionMouseStartedWithShift = shift;
        _cellSelectionMouseDownX = x;
        _cellSelectionMouseDownY = y;
        _cellSelectionDragBaseRanges = new List<ViewportRowSelectionRange>(_selectionRanges);
        _cellSelectionDragBaseExcludedRows = new HashSet<ViewportRowSelectionKey>(_selectionExcludedRows);
        _cellSelectionDragBaseSelectAllRows = _selectionSelectAllRows;
        _cellSelectionDragBaseColumns = new HashSet<int>(_cellSelectionColumns);
        if (!shift || _cellSelectionAnchorKey is null)
        {
            _cellSelectionAnchorDataIndex = rowIndex;
            _cellSelectionAnchorKey = key;
        }
        else
        {
            TryFindCurrentRowIndex(_cellSelectionAnchorKey.Value.RowKey, out _cellSelectionAnchorDataIndex);
        }

        _cellSelectionFocusDataIndex = rowIndex;
        _cellSelectionFocusKey = key;
        ApplyMouseCellSelection(key, isDrag: false);
        NativeMethods.SetCapture(_hwnd);
        return true;
    }

    private void UpdateCellSelection(int x, int y)
    {
        if (!TryHitTestGridCell(x, y, out int rowIndex, out int columnIndex, clampRow: true) ||
            !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return;
        }

        if (Math.Abs(x - _cellSelectionMouseDownX) > 2 || Math.Abs(y - _cellSelectionMouseDownY) > 2)
        {
            _cellSelectionDragMoved = true;
        }

        var key = new GridCellKey(rowKey, columnIndex);
        if (_cellSelectionFocusKey == key)
        {
            return;
        }

        _cellSelectionFocusDataIndex = rowIndex;
        _cellSelectionFocusKey = key;
        ApplyMouseCellSelection(key, isDrag: true);
    }

    private void EndCellSelection()
    {
        int activatedRowIndex = _cellSelectionFocusDataIndex;
        bool shouldActivate = !_cellSelectionDragMoved && activatedRowIndex >= 0;

        _isSelectingCells = false;
        _cellSelectionDragBaseRanges = null;
        _cellSelectionDragBaseExcludedRows = null;
        _cellSelectionDragBaseSelectAllRows = false;
        _cellSelectionDragBaseColumns = null;
        _cellSelectionDragStartedOnSelected = false;
        _cellSelectionMouseStartedWithControl = false;
        _cellSelectionMouseStartedWithShift = false;
        NativeMethods.ReleaseCapture();

        if (shouldActivate)
        {
            ActivateRowAt(activatedRowIndex, _mouseSelectionOrder);
        }
    }

    private void UpdateGridAxisSelection(int x, int y)
    {
        if (Math.Abs(x - _cellSelectionMouseDownX) > 2 || Math.Abs(y - _cellSelectionMouseDownY) > 2)
        {
            _cellSelectionDragMoved = true;
        }

        if (_gridAxisSelectionKind == GridAxisSelectionKind.Column)
        {
            if (!TryHitTestGridColumn(x, out int columnIndex))
            {
                return;
            }

            if (_gridAxisFocusColumn == columnIndex)
            {
                return;
            }

            _gridAxisFocusColumn = columnIndex;
            ApplyGridColumnSelection(_gridAxisAnchorColumn > 0 ? _gridAxisAnchorColumn : columnIndex, columnIndex, isDrag: true);
            return;
        }

        if (_gridAxisSelectionKind == GridAxisSelectionKind.Row)
        {
            int rowIndex = GetDataRowIndexFromY(y, clamp: true);
            if (rowIndex < 0 || !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
            {
                return;
            }

            if (_cellSelectionFocusKey is GridCellKey focusKey && focusKey.RowKey == rowKey)
            {
                return;
            }

            _cellSelectionFocusDataIndex = rowIndex;
            _cellSelectionFocusKey = new GridCellKey(rowKey, _cellSelectionAnchorKey?.ColumnIndex ?? GetFirstSelectedColumnOrDefault());
            ApplyGridRowSelection(_cellSelectionAnchorKey?.RowKey ?? rowKey, rowKey, isDrag: true);
        }
    }

    private void EndGridAxisSelection()
    {
        _isSelectingGridAxis = false;
        _gridAxisSelectionKind = GridAxisSelectionKind.None;
        _gridAxisDragStartedOnSelected = false;
        _cellSelectionDragBaseRanges = null;
        _cellSelectionDragBaseExcludedRows = null;
        _cellSelectionDragBaseSelectAllRows = false;
        _cellSelectionDragBaseColumns = null;
        _cellSelectionMouseStartedWithControl = false;
        _cellSelectionMouseStartedWithShift = false;
        NativeMethods.ReleaseCapture();
    }

    private int GetDataRowIndexFromY(int y, bool clamp)
    {
        if (_reader is null || !_reader.HasContent || _reader.CurrentRows.Count == 0)
        {
            return -1;
        }

        int headerLines = GetHeaderLineCount(_reader);
        int dataTop = headerLines * _lineHeight;
        if (!clamp && (y < dataTop || y < 0))
        {
            return -1;
        }

        int rowIndex = (y / _lineHeight) - headerLines;
        if (clamp)
        {
            return Math.Clamp(rowIndex, 0, _reader.CurrentRows.Count - 1);
        }

        return rowIndex >= 0 && rowIndex < _reader.CurrentRows.Count ? rowIndex : -1;
    }

    private bool TryHitTestGridCell(int x, int y, out int rowIndex, out int columnIndex, bool clampRow = false)
    {
        rowIndex = GetDataRowIndexFromY(y, clamp: clampRow);
        columnIndex = -1;
        if (rowIndex < 0 || _reader is not IColumnViewportReader columnReader || x < 0)
        {
            return false;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        if (widths.Length <= 1)
        {
            return false;
        }

        int fixedWidthPx = Math.Max(1, widths[0]) * _charWidth;
        if (x < fixedWidthPx)
        {
            return false;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        int startChars = 0;
        for (int i = 1; i < widths.Length; i++)
        {
            int widthChars = Math.Max(1, widths[i]);
            int left = fixedWidthPx + ((startChars - _xOffsetChars) * _charWidth);
            int right = fixedWidthPx + ((startChars + widthChars - _xOffsetChars) * _charWidth);
            int visibleLeft = Math.Max(left, fixedWidthPx);
            int visibleRight = Math.Min(right, clientRect.right);
            if (x >= visibleLeft && x < visibleRight)
            {
                columnIndex = i;
                return true;
            }

            startChars += widthChars;
        }

        return false;
    }

    private bool TryHitTestGridTextCell(
        int x,
        int y,
        out int rowIndex,
        out ViewportRowSelectionKey rowKey,
        out int columnIndex,
        out string text,
        out NativeMethods.RECT cellRect,
        out int widthChars)
    {
        rowKey = default;
        text = string.Empty;
        cellRect = default;
        widthChars = 0;
        if (!TryHitTestGridCell(x, y, out rowIndex, out columnIndex) ||
            columnIndex <= 0 ||
            !TryGetCurrentRowSelection(rowIndex, out rowKey, out _) ||
            !TryGetGridCellTextAndRect(rowIndex, columnIndex, out text, out cellRect, out _, out widthChars))
        {
            return false;
        }

        return true;
    }

    private bool TryGetGridCellTextAndRect(
        int rowIndex,
        int columnIndex,
        out string text,
        out NativeMethods.RECT cellRect,
        out NativeMethods.RECT visibleRect,
        out int widthChars)
    {
        text = string.Empty;
        cellRect = default;
        visibleRect = default;
        widthChars = 0;
        if (_reader is not IColumnViewportReader columnReader ||
            !TryReadGridCellText(columnReader, rowIndex, columnIndex, out text))
        {
            return false;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        int firstWidthPx = Math.Max(1, widths[0]) * _charWidth;
        int startChars = 0;
        for (int i = 1; i < widths.Length; i++)
        {
            int currentWidthChars = Math.Max(1, widths[i]);
            if (i == columnIndex)
            {
                widthChars = currentWidthChars;
                cellRect = new NativeMethods.RECT
                {
                    left = firstWidthPx + ((startChars - _xOffsetChars) * _charWidth),
                    top = (GetHeaderLineCount(_reader) + rowIndex) * _lineHeight,
                    right = firstWidthPx + ((startChars + currentWidthChars - _xOffsetChars) * _charWidth),
                    bottom = (GetHeaderLineCount(_reader) + rowIndex + 1) * _lineHeight
                };

                NativeMethods.RECT scrollRect = clientRect;
                scrollRect.left = Math.Max(scrollRect.left, firstWidthPx);
                visibleRect = Intersect(cellRect, scrollRect);
                return visibleRect.right > visibleRect.left && visibleRect.bottom > visibleRect.top;
            }

            startChars += currentWidthChars;
        }

        return false;
    }

    private static bool TryReadGridCellText(IColumnViewportReader reader, int rowIndex, int columnIndex, out string text)
    {
        text = string.Empty;
        if (rowIndex < 0 || rowIndex >= reader.CurrentCells.Count ||
            columnIndex <= 0 || columnIndex >= reader.ColumnHeaders.Count)
        {
            return false;
        }

        IReadOnlyList<string> cells = reader.CurrentCells[rowIndex];
        text = columnIndex < cells.Count ? cells[columnIndex] : string.Empty;
        return true;
    }

    private bool TryHitTestGridColumn(int x, out int columnIndex)
    {
        columnIndex = -1;
        if (_reader is not IColumnViewportReader columnReader || x < 0)
        {
            return false;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        if (widths.Length <= 1)
        {
            return false;
        }

        int fixedWidthPx = Math.Max(1, widths[0]) * _charWidth;
        if (x < fixedWidthPx)
        {
            return false;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        int startChars = 0;
        for (int i = 1; i < widths.Length; i++)
        {
            int widthChars = Math.Max(1, widths[i]);
            int left = fixedWidthPx + ((startChars - _xOffsetChars) * _charWidth);
            int right = fixedWidthPx + ((startChars + widthChars - _xOffsetChars) * _charWidth);
            int visibleLeft = Math.Max(left, fixedWidthPx);
            int visibleRight = Math.Min(right, clientRect.right);
            if (x >= visibleLeft && x < visibleRight)
            {
                columnIndex = i;
                return true;
            }

            startChars += widthChars;
        }

        return false;
    }

    private bool TryHandleGridAxisClick(int x, int y)
    {
        if (_reader is not IColumnViewportReader)
        {
            return false;
        }

        if (y >= 0 && y < _lineHeight)
        {
            if (IsFixedColumnHit(x))
            {
                ToggleAllGridCellsFromHeader();
                return true;
            }

            if (TryHitTestGridColumn(x, out int columnIndex))
            {
                BeginGridColumnSelection(columnIndex, x, y);
            }

            return columnIndex >= 0;
        }

        if (!IsFixedColumnHit(x))
        {
            return false;
        }

        int rowIndex = GetDataRowIndexFromY(y, clamp: false);
        if (rowIndex >= 0 && TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            BeginGridRowSelection(rowIndex, rowKey, x, y);
        }

        return true;
    }

    private void BeginGridColumnSelection(int columnIndex, int x, int y)
    {
        bool control = IsControlKeyDown();
        bool shift = IsShiftKeyDown();
        _isSelectingGridAxis = true;
        _gridAxisSelectionKind = GridAxisSelectionKind.Column;
        _cellSelectionDragMoved = false;
        _gridAxisDragStartedOnSelected = _cellSelectionColumns.Contains(columnIndex);
        _cellSelectionMouseStartedWithControl = control;
        _cellSelectionMouseStartedWithShift = shift;
        _cellSelectionMouseDownX = x;
        _cellSelectionMouseDownY = y;
        CaptureGridAxisSelectionBase();

        int anchorColumn = columnIndex;
        if (shift)
        {
            if (_gridAxisAnchorColumn > 0)
            {
                anchorColumn = _gridAxisAnchorColumn;
            }
            else if (_cellSelectionAnchorKey is GridCellKey anchorKey && anchorKey.ColumnIndex > 0)
            {
                anchorColumn = anchorKey.ColumnIndex;
            }
        }
        else if (_reader?.CurrentRows.Count > 0 && TryGetCurrentRowSelection(0, out ViewportRowSelectionKey rowKey, out _))
        {
            _cellSelectionAnchorDataIndex = 0;
            _cellSelectionFocusDataIndex = 0;
            _cellSelectionAnchorKey = new GridCellKey(rowKey, columnIndex);
            _cellSelectionFocusKey = new GridCellKey(rowKey, columnIndex);
            _rowChosen = false;
        }

        _gridAxisAnchorColumn = anchorColumn;
        _gridAxisFocusColumn = columnIndex;
        ApplyGridColumnSelection(anchorColumn, columnIndex, isDrag: false);
        NativeMethods.SetCapture(_hwnd);
    }

    private void BeginGridRowSelection(int rowIndex, ViewportRowSelectionKey rowKey, int x, int y)
    {
        bool control = IsControlKeyDown();
        bool shift = IsShiftKeyDown();
        _isSelectingGridAxis = true;
        _gridAxisSelectionKind = GridAxisSelectionKind.Row;
        _cellSelectionDragMoved = false;
        _gridAxisDragStartedOnSelected = IsSelectionKeySelected(rowKey);
        _cellSelectionMouseStartedWithControl = control;
        _cellSelectionMouseStartedWithShift = shift;
        _cellSelectionMouseDownX = x;
        _cellSelectionMouseDownY = y;
        CaptureGridAxisSelectionBase();

        if (!shift || _cellSelectionAnchorKey is null)
        {
            _cellSelectionAnchorDataIndex = rowIndex;
            _cellSelectionAnchorKey = new GridCellKey(rowKey, GetFirstSelectedColumnOrDefault());
        }
        else
        {
            TryFindCurrentRowIndex(_cellSelectionAnchorKey.Value.RowKey, out _cellSelectionAnchorDataIndex);
        }

        _cellSelectionFocusDataIndex = rowIndex;
        GridCellKey anchorKey = _cellSelectionAnchorKey ?? new GridCellKey(rowKey, GetFirstSelectedColumnOrDefault());
        _cellSelectionFocusKey = new GridCellKey(rowKey, anchorKey.ColumnIndex);
        ApplyGridRowSelection(anchorKey.RowKey, rowKey, isDrag: false);
        NativeMethods.SetCapture(_hwnd);
    }

    private void CaptureGridAxisSelectionBase()
    {
        _cellSelectionDragBaseRanges = new List<ViewportRowSelectionRange>(_selectionRanges);
        _cellSelectionDragBaseExcludedRows = new HashSet<ViewportRowSelectionKey>(_selectionExcludedRows);
        _cellSelectionDragBaseSelectAllRows = _selectionSelectAllRows;
        _cellSelectionDragBaseColumns = new HashSet<int>(_cellSelectionColumns);
    }

    private void ApplyMouseSelection(int rowIndex, bool isDrag)
    {
        if (!TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return;
        }

        List<ViewportRowSelectionRange> nextRanges = _selectionDragBaseRanges is null
            ? new List<ViewportRowSelectionRange>()
            : new List<ViewportRowSelectionRange>(_selectionDragBaseRanges);
        HashSet<ViewportRowSelectionKey> nextExcluded = _selectionDragBaseExcludedRows is null
            ? new HashSet<ViewportRowSelectionKey>()
            : new HashSet<ViewportRowSelectionKey>(_selectionDragBaseExcludedRows);
        bool nextSelectAll = _selectionDragBaseSelectAllRows;
        ViewportRowSelectionKey anchorKey = _selectionAnchorKey ?? rowKey;

        if (_selectionMouseStartedWithControl && _selectionMouseStartedWithShift)
        {
            AddRangeSelection(nextRanges, nextExcluded, anchorKey, rowKey);
        }
        else if (_selectionMouseStartedWithShift)
        {
            nextSelectAll = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            AddRangeSelection(nextRanges, nextExcluded, anchorKey, rowKey);
        }
        else if (_selectionMouseStartedWithControl)
        {
            if (isDrag)
            {
                AddRangeSelection(nextRanges, nextExcluded, anchorKey, rowKey);
            }
            else
            {
                ToggleRowSelection(ref nextSelectAll, nextRanges, nextExcluded, rowKey);
            }
        }
        else
        {
            nextSelectAll = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            AddRangeSelection(nextRanges, nextExcluded, anchorKey, rowKey);
        }

        ReplaceSelection(nextSelectAll, nextRanges, nextExcluded);
    }

    private void ApplyMouseCellSelection(GridCellKey key, bool isDrag)
    {
        bool nextSelectAllRows = _cellSelectionDragBaseSelectAllRows;
        List<ViewportRowSelectionRange> nextRanges = _cellSelectionDragBaseRanges is null
            ? new List<ViewportRowSelectionRange>()
            : new List<ViewportRowSelectionRange>(_cellSelectionDragBaseRanges);
        HashSet<ViewportRowSelectionKey> nextExcluded = _cellSelectionDragBaseExcludedRows is null
            ? new HashSet<ViewportRowSelectionKey>()
            : new HashSet<ViewportRowSelectionKey>(_cellSelectionDragBaseExcludedRows);
        HashSet<int> nextColumns = _cellSelectionDragBaseColumns is null
            ? new HashSet<int>()
            : new HashSet<int>(_cellSelectionDragBaseColumns);
        GridCellKey anchorKey = _cellSelectionAnchorKey ?? key;

        if (_cellSelectionMouseStartedWithControl && _cellSelectionMouseStartedWithShift)
        {
            AddCellAxisRange(nextRanges, nextExcluded, nextColumns, anchorKey, key);
        }
        else if (_cellSelectionMouseStartedWithShift)
        {
            nextSelectAllRows = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            nextColumns.Clear();
            AddCellAxisRange(nextRanges, nextExcluded, nextColumns, anchorKey, key);
        }
        else if (_cellSelectionMouseStartedWithControl)
        {
            if (isDrag && _cellSelectionDragStartedOnSelected)
            {
                RemoveCellAxisRows(nextSelectAllRows, nextRanges, nextExcluded, anchorKey, key);
            }
            else if (isDrag)
            {
                AddCellAxisRange(nextRanges, nextExcluded, nextColumns, anchorKey, key);
            }
            else
            {
                ToggleCellAxisSelection(ref nextSelectAllRows, nextRanges, nextExcluded, nextColumns, key);
            }
        }
        else
        {
            nextSelectAllRows = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            nextColumns.Clear();
            AddCellAxisRange(nextRanges, nextExcluded, nextColumns, anchorKey, key);
        }

        ReplaceCellSelection(nextSelectAllRows, nextRanges, nextExcluded, nextColumns);
    }

    private void ReplaceCellSelection(bool selectAllRows, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, HashSet<int> columns)
    {
        ClearTextSelection(invalidate: false);
        if (columns.Count == 0)
        {
            // Without a column no cell is selected, so the rows cannot stay selected for Delete.
            selectAllRows = false;
            ranges = [];
            excluded = [];
        }

        if (CellSelectionEqual(selectAllRows, ranges, excluded, columns))
        {
            return;
        }

        _selectionSelectAllRows = selectAllRows;
        _selectionRanges.Clear();
        _selectionRanges.AddRange(ranges);
        _selectionExcludedRows.Clear();
        foreach (ViewportRowSelectionKey key in excluded)
        {
            _selectionExcludedRows.Add(key);
        }

        _selectionAnchorDataIndex = -1;
        _selectionAnchorKey = null;
        SetRowSelectionFocus(-1, null);
        _cellSelectionColumns.Clear();
        foreach (int column in columns)
        {
            if (column > 0)
            {
                _cellSelectionColumns.Add(column);
            }
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private bool CellSelectionEqual(bool selectAllRows, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, HashSet<int> columns)
    {
        if (_selectionSelectAllRows != selectAllRows ||
            _selectionRanges.Count != ranges.Count ||
            _selectionExcludedRows.Count != excluded.Count ||
            _cellSelectionColumns.Count != columns.Count)
        {
            return false;
        }

        for (int i = 0; i < ranges.Count; i++)
        {
            if (!_selectionRanges[i].Equals(ranges[i]))
            {
                return false;
            }
        }

        foreach (ViewportRowSelectionKey key in excluded)
        {
            if (!_selectionExcludedRows.Contains(key))
            {
                return false;
            }
        }

        foreach (int column in columns)
        {
            if (!_cellSelectionColumns.Contains(column))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddCellAxisRange(List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, HashSet<int> columns, GridCellKey first, GridCellKey last)
    {
        AddRangeSelection(ranges, excluded, first.RowKey, last.RowKey);
        int startColumn = Math.Min(first.ColumnIndex, last.ColumnIndex);
        int endColumn = Math.Max(first.ColumnIndex, last.ColumnIndex);
        for (int column = startColumn; column <= endColumn; column++)
        {
            if (column > 0)
            {
                columns.Add(column);
            }
        }
    }

    private static void ToggleCellAxisSelection(ref bool selectAllRows, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, HashSet<int> columns, GridCellKey key)
    {
        if (IsSelectionKeySelected(selectAllRows, ranges, excluded, key.RowKey) && columns.Contains(key.ColumnIndex))
        {
            excluded.Add(key.RowKey);
            return;
        }

        excluded.Remove(key.RowKey);
        ranges.Add(new ViewportRowSelectionRange(key.RowKey, key.RowKey));
        if (key.ColumnIndex > 0)
        {
            columns.Add(key.ColumnIndex);
        }
    }

    private void SelectSingleGridRow(int rowIndex, ViewportRowSelectionKey rowKey, bool preserveColumns = false)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        HashSet<int> columns = preserveColumns
            ? new HashSet<int>(_cellSelectionColumns)
            : new HashSet<int>();
        int columnCount = GetGridColumnCount(columnReader);
        columns.RemoveWhere(column => column >= columnCount);
        if (columns.Count == 0)
        {
            AddAllCopyableColumns(columns, columnReader);
        }

        int focusColumn = preserveColumns && _cellSelectionFocusKey is GridCellKey focus && columns.Contains(focus.ColumnIndex)
            ? focus.ColumnIndex
            : GetFirstSelectedColumn(columns);
        _cellSelectionAnchorDataIndex = rowIndex;
        _cellSelectionFocusDataIndex = rowIndex;
        _cellSelectionAnchorKey = new GridCellKey(rowKey, focusColumn);
        _cellSelectionFocusKey = new GridCellKey(rowKey, focusColumn);
        ReplaceCellSelection(false, [new(rowKey, rowKey)], [], columns);
    }

    private void ToggleGridColumnSelection(int columnIndex, bool preserveExisting)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnIndex <= 0 || columnIndex >= columnCount)
        {
            return;
        }

        bool nextSelectAllRows = preserveExisting && _selectionSelectAllRows;
        List<ViewportRowSelectionRange> nextRanges = preserveExisting
            ? new List<ViewportRowSelectionRange>(_selectionRanges)
            : new List<ViewportRowSelectionRange>();
        HashSet<ViewportRowSelectionKey> nextExcluded = preserveExisting
            ? new HashSet<ViewportRowSelectionKey>(_selectionExcludedRows)
            : new HashSet<ViewportRowSelectionKey>();
        HashSet<int> nextColumns = preserveExisting
            ? new HashSet<int>(_cellSelectionColumns)
            : new HashSet<int>();

        if (preserveExisting && nextColumns.Contains(columnIndex))
        {
            nextColumns.Remove(columnIndex);
        }
        else
        {
            nextColumns.Add(columnIndex);
            if (!HasAnySelectedRows(nextSelectAllRows, nextRanges))
            {
                nextSelectAllRows = true;
                nextRanges.Clear();
                nextExcluded.Clear();
            }
        }

        if (_reader.CurrentRows.Count > 0 && TryGetCurrentRowSelection(0, out ViewportRowSelectionKey rowKey, out _))
        {
            _cellSelectionAnchorDataIndex = 0;
            _cellSelectionFocusDataIndex = 0;
            _cellSelectionAnchorKey = new GridCellKey(rowKey, columnIndex);
            _cellSelectionFocusKey = new GridCellKey(rowKey, columnIndex);
        }

        ReplaceCellSelection(nextSelectAllRows, nextRanges, nextExcluded, nextColumns);
    }

    private void ApplyGridColumnSelection(int anchorColumn, int focusColumn, bool isDrag)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        int columnCount = GetGridColumnCount(columnReader);
        int startColumn = Math.Clamp(Math.Min(anchorColumn, focusColumn), 1, Math.Max(1, columnCount - 1));
        int endColumn = Math.Clamp(Math.Max(anchorColumn, focusColumn), 1, Math.Max(1, columnCount - 1));
        bool nextSelectAllRows = _cellSelectionDragBaseSelectAllRows;
        List<ViewportRowSelectionRange> nextRanges = _cellSelectionDragBaseRanges is null
            ? new List<ViewportRowSelectionRange>()
            : new List<ViewportRowSelectionRange>(_cellSelectionDragBaseRanges);
        HashSet<ViewportRowSelectionKey> nextExcluded = _cellSelectionDragBaseExcludedRows is null
            ? new HashSet<ViewportRowSelectionKey>()
            : new HashSet<ViewportRowSelectionKey>(_cellSelectionDragBaseExcludedRows);
        HashSet<int> nextColumns = _cellSelectionDragBaseColumns is null
            ? new HashSet<int>()
            : new HashSet<int>(_cellSelectionDragBaseColumns);

        if (_cellSelectionMouseStartedWithControl && _gridAxisDragStartedOnSelected)
        {
            for (int column = startColumn; column <= endColumn; column++)
            {
                nextColumns.Remove(column);
            }
        }
        else if (_cellSelectionMouseStartedWithControl)
        {
            for (int column = startColumn; column <= endColumn; column++)
            {
                nextColumns.Add(column);
            }
        }
        else if (_cellSelectionMouseStartedWithShift)
        {
            nextColumns.Clear();
            for (int column = startColumn; column <= endColumn; column++)
            {
                nextColumns.Add(column);
            }
        }
        else
        {
            nextSelectAllRows = true;
            nextRanges.Clear();
            nextExcluded.Clear();
            nextColumns.Clear();
            for (int column = startColumn; column <= endColumn; column++)
            {
                nextColumns.Add(column);
            }
        }

        if (nextColumns.Count > 0 && !HasAnySelectedRows(nextSelectAllRows, nextRanges))
        {
            nextSelectAllRows = true;
            nextRanges.Clear();
            nextExcluded.Clear();
        }

        ReplaceCellSelection(nextSelectAllRows, nextRanges, nextExcluded, nextColumns);
    }

    private void ApplyGridRowSelection(ViewportRowSelectionKey anchorRow, ViewportRowSelectionKey focusRow, bool isDrag)
    {
        bool nextSelectAllRows = _cellSelectionDragBaseSelectAllRows;
        List<ViewportRowSelectionRange> nextRanges = _cellSelectionDragBaseRanges is null
            ? new List<ViewportRowSelectionRange>()
            : new List<ViewportRowSelectionRange>(_cellSelectionDragBaseRanges);
        HashSet<ViewportRowSelectionKey> nextExcluded = _cellSelectionDragBaseExcludedRows is null
            ? new HashSet<ViewportRowSelectionKey>()
            : new HashSet<ViewportRowSelectionKey>(_cellSelectionDragBaseExcludedRows);
        HashSet<int> nextColumns = _cellSelectionDragBaseColumns is null
            ? new HashSet<int>()
            : new HashSet<int>(_cellSelectionDragBaseColumns);

        if (_cellSelectionMouseStartedWithControl && _gridAxisDragStartedOnSelected)
        {
            RemoveCellAxisRows(nextSelectAllRows, nextRanges, nextExcluded, new GridCellKey(anchorRow, 1), new GridCellKey(focusRow, 1));
        }
        else if (_cellSelectionMouseStartedWithControl)
        {
            AddRangeSelection(nextRanges, nextExcluded, anchorRow, focusRow);
        }
        else if (_cellSelectionMouseStartedWithShift)
        {
            nextSelectAllRows = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            AddRangeSelection(nextRanges, nextExcluded, anchorRow, focusRow);
        }
        else
        {
            nextSelectAllRows = false;
            nextRanges.Clear();
            nextExcluded.Clear();
            nextColumns.Clear();
            AddRangeSelection(nextRanges, nextExcluded, anchorRow, focusRow);
        }

        if (nextColumns.Count == 0 && _reader is IColumnViewportReader columnReader)
        {
            AddAllCopyableColumns(nextColumns, columnReader);
        }

        ReplaceCellSelection(nextSelectAllRows, nextRanges, nextExcluded, nextColumns);
    }

    private void ToggleAllGridCellsFromHeader()
    {
        if (IsControlKeyDown() && IsAllGridCellsSelected())
        {
            ClearSelection(invalidate: true);
            return;
        }

        SelectAllGridCells();
    }

    private void RemoveCellAxisRows(bool selectAllRows, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, GridCellKey first, GridCellKey last)
    {
        if (_reader is not ISelectableViewportReader selectableReader)
        {
            excluded.Add(last.RowKey);
            return;
        }

        ViewportRowSelectionRange removeRange = new(first.RowKey, last.RowKey);
        IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
        bool removedAny = false;
        for (int i = 0; i < keys.Count; i++)
        {
            if (removeRange.Contains(keys[i]) && IsSelectionKeySelected(selectAllRows, ranges, excluded, keys[i]))
            {
                excluded.Add(keys[i]);
                removedAny = true;
            }
        }

        if (!removedAny)
        {
            excluded.Add(last.RowKey);
        }
    }

    private static bool HasAnySelectedRows(bool selectAllRows, List<ViewportRowSelectionRange> ranges) =>
        selectAllRows || ranges.Count > 0;

    private static int GetFirstSelectedColumn(HashSet<int> columns)
    {
        int firstColumn = int.MaxValue;
        foreach (int column in columns)
        {
            if (column > 0 && column < firstColumn)
            {
                firstColumn = column;
            }
        }

        return firstColumn == int.MaxValue ? 1 : firstColumn;
    }

    private int GetFirstSelectedColumnOrDefault() => GetFirstSelectedColumn(_cellSelectionColumns);

    private static void AddAllCopyableColumns(HashSet<int> columns, IColumnViewportReader columnReader)
    {
        int columnCount = GetGridColumnCount(columnReader);
        for (int column = 1; column < columnCount; column++)
        {
            columns.Add(column);
        }
    }

    private void ReplaceSelection(bool selectAll, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded)
    {
        ClearTextSelection(invalidate: false);
        if (SelectionEqual(selectAll, ranges, excluded))
        {
            return;
        }

        _selectionSelectAllRows = selectAll;
        _selectionRanges.Clear();
        _selectionRanges.AddRange(ranges);
        _selectionExcludedRows.Clear();
        foreach (ViewportRowSelectionKey key in excluded)
        {
            _selectionExcludedRows.Add(key);
        }

        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private void SelectLoadedRowByOffset(long offset)
    {
        if (_reader is not ISelectableViewportReader selectableReader)
        {
            ClearSelection(invalidate: false);
            return;
        }

        IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
        if (keys.Count == 0)
        {
            ClearSelection(invalidate: false);
            return;
        }

        int selectedIndex = 0;
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].StartOffset <= offset && offset <= Math.Max(keys[i].StartOffset, keys[i].EndOffset))
            {
                selectedIndex = i;
                break;
            }
        }

        ViewportRowSelectionKey rowKey = keys[selectedIndex];
        if (IsCellSelectionMode)
        {
            SelectSingleGridRow(selectedIndex, rowKey, preserveColumns: true);
            return;
        }

        _selectionSelectAllRows = false;
        _selectionRanges.Clear();
        _selectionRanges.Add(new ViewportRowSelectionRange(rowKey, rowKey));
        _selectionExcludedRows.Clear();
        _selectionAnchorDataIndex = selectedIndex;
        _selectionAnchorKey = rowKey;
        SetRowSelectionFocus(selectedIndex, rowKey);
        _isSelectingRows = false;
        _selectionDragMoved = false;
        _selectionDragBaseRanges = null;
        _selectionDragBaseExcludedRows = null;
        _selectionDragBaseSelectAllRows = false;
    }

    private bool SelectionEqual(bool selectAll, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded)
    {
        if (_selectionSelectAllRows != selectAll ||
            _selectionRanges.Count != ranges.Count ||
            _selectionExcludedRows.Count != excluded.Count)
        {
            return false;
        }

        for (int i = 0; i < ranges.Count; i++)
        {
            if (!_selectionRanges[i].Equals(ranges[i]))
            {
                return false;
            }
        }

        foreach (ViewportRowSelectionKey key in excluded)
        {
            if (!_selectionExcludedRows.Contains(key))
            {
                return false;
            }
        }

        return true;
    }

    private static void AddRangeSelection(List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, ViewportRowSelectionKey first, ViewportRowSelectionKey last)
    {
        ViewportRowSelectionRange range = new(first, last);
        ranges.Add(range);
        RemoveExcludedRowsInRange(excluded, range);
    }

    private static void ToggleRowSelection(ref bool selectAll, List<ViewportRowSelectionRange> ranges, HashSet<ViewportRowSelectionKey> excluded, ViewportRowSelectionKey key)
    {
        if (IsSelectionKeySelected(selectAll, ranges, excluded, key))
        {
            excluded.Add(key);
            return;
        }

        excluded.Remove(key);
        ranges.Add(new ViewportRowSelectionRange(key, key));
    }

    private static void RemoveExcludedRowsInRange(HashSet<ViewportRowSelectionKey> excluded, ViewportRowSelectionRange range)
    {
        if (excluded.Count == 0)
        {
            return;
        }

        List<ViewportRowSelectionKey> toRemove = new();
        foreach (ViewportRowSelectionKey key in excluded)
        {
            if (range.Contains(key))
            {
                toRemove.Add(key);
            }
        }

        for (int i = 0; i < toRemove.Count; i++)
        {
            excluded.Remove(toRemove[i]);
        }
    }

    private void ClearSelection(bool invalidate)
    {
        bool hadSelection = _isSelectingRows || _isSelectingText || _isSelectingCells || _isSelectingGridAxis || HasSelection;
        if (_isSelectingRows)
        {
            NativeMethods.ReleaseCapture();
        }

        if (_isSelectingText)
        {
            NativeMethods.ReleaseCapture();
        }

        if (_isSelectingCells)
        {
            NativeMethods.ReleaseCapture();
        }

        if (_isSelectingGridAxis)
        {
            NativeMethods.ReleaseCapture();
        }

        _isSelectingRows = false;
        _isSelectingText = false;
        _isSelectingCells = false;
        _isSelectingGridAxis = false;
        _gridAxisSelectionKind = GridAxisSelectionKind.None;
        _selectionDragMoved = false;
        _cellSelectionDragMoved = false;
        _cellSelectionDragStartedOnSelected = false;
        _gridAxisDragStartedOnSelected = false;
        _selectionMouseStartedWithControl = false;
        _selectionMouseStartedWithShift = false;
        _cellSelectionMouseStartedWithControl = false;
        _cellSelectionMouseStartedWithShift = false;
        _textSelectionDragThresholdArmed = false;
        _selectionDragBaseRanges = null;
        _selectionDragBaseExcludedRows = null;
        _selectionDragBaseSelectAllRows = false;
        _cellSelectionDragBaseRanges = null;
        _cellSelectionDragBaseExcludedRows = null;
        _cellSelectionDragBaseSelectAllRows = false;
        _cellSelectionDragBaseColumns = null;
        _selectionMouseDownX = 0;
        _selectionMouseDownY = 0;
        _cellSelectionMouseDownX = 0;
        _cellSelectionMouseDownY = 0;
        _selectionAnchorDataIndex = -1;
        _textSelectionDataIndex = -1;
        _textSelectionColumnIndex = -1;
        _textSelectionAnchorChar = -1;
        _textSelectionFocusChar = -1;
        SetTextSelectionGranularity(TextSelectionGranularity.Character);
        _cellSelectionAnchorDataIndex = -1;
        _cellSelectionFocusDataIndex = -1;
        _gridAxisAnchorColumn = -1;
        _gridAxisFocusColumn = -1;
        _selectionAnchorKey = null;
        SetRowSelectionFocus(-1, null);
        _textSelectionRowKey = null;
        _textSelectionSegmentKey = null;
        _textSelectionContext = null;
        _textSelectionCell = null;
        _cellSelectionAnchorKey = null;
        _cellSelectionFocusKey = null;
        _selectionSelectAllRows = false;
        _selectionRanges.Clear();
        _selectionExcludedRows.Clear();
        _cellSelectionColumns.Clear();

        if (hadSelection && invalidate && _hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private void ClearTextSelection(bool invalidate)
    {
        bool hadSelection = _isSelectingText || HasTextSelection;
        if (_isSelectingText)
        {
            NativeMethods.ReleaseCapture();
        }

        _isSelectingText = false;
        _textSelectionDragThresholdArmed = false;
        _textSelectionRowKey = null;
        _textSelectionSegmentKey = null;
        _textSelectionContext = null;
        _textSelectionCell = null;
        _textSelectionDataIndex = -1;
        _textSelectionColumnIndex = -1;
        _textSelectionAnchorChar = -1;
        _textSelectionFocusChar = -1;
        SetTextSelectionGranularity(TextSelectionGranularity.Character);
        if (hadSelection && invalidate && _hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private bool IsDataRowSelected(int dataRowIndex) =>
        !IsCellSelectionMode &&
        TryGetCurrentRowSelection(dataRowIndex, out ViewportRowSelectionKey key, out _) &&
        IsSelectionKeySelected(key);

    private bool IsSelectionKeySelected(ViewportRowSelectionKey key) =>
        IsSelectionKeySelected(_selectionSelectAllRows, _selectionRanges, _selectionExcludedRows, key);

    private static IntPtr GetInactiveSelectionBrush() => AppTheme.InactiveSelectionBrush;

    private HighlightStyle? TryGetGridRowHighlight(IReadOnlyList<string> rows, int dataRowIndex)
    {
        if (dataRowIndex < 0 || dataRowIndex >= rows.Count)
        {
            return null;
        }

        return TryGetHighlightStyle(dataRowIndex, NormalizeDisplayText(rows[dataRowIndex]), out HighlightStyle style)
            ? style
            : null;
    }

    private bool TryGetHighlightStyle(int rowIndex, string fallbackText, out HighlightStyle style)
    {
        if (_reader is IHighlightGroupViewportReader highlightReader)
        {
            IReadOnlyList<ViewportHighlightGroupKey> keys = highlightReader.CurrentHighlightGroupKeys;
            if (rowIndex >= 0 && rowIndex < keys.Count &&
                _highlightStyleCache.TryGetValue(keys[rowIndex], out HighlightStyle? cachedStyle) &&
                cachedStyle is HighlightStyle matchedStyle)
            {
                style = matchedStyle;
                return true;
            }

            style = default;
            return false;
        }

        if (_highlightRules.Count > 0)
        {
            return HighlightRuleCompiler.TryMatch(_highlightRules, fallbackText, out style);
        }

        style = default;
        return false;
    }

    private static Dictionary<ViewportHighlightGroupKey, HighlightStyle?> PrepareHighlightStyleCache(
        IViewportReader reader,
        IReadOnlyList<CompiledHighlightRule> rules,
        Dictionary<ViewportHighlightGroupKey, HighlightStyle?> cache)
    {
        if (rules.Count == 0 || reader is not IHighlightGroupViewportReader highlightReader)
        {
            return new Dictionary<ViewportHighlightGroupKey, HighlightStyle?>();
        }

        IReadOnlyList<ViewportHighlightGroup> groups = highlightReader.ReadCurrentHighlightGroups();
        if (cache.Count + groups.Count > MaximumHighlightStyleCacheEntries)
        {
            cache.Clear();
        }

        for (int i = 0; i < groups.Count; i++)
        {
            ViewportHighlightGroup group = groups[i];
            if (cache.ContainsKey(group.Key))
            {
                continue;
            }

            string displayText = NormalizeDisplayText(group.Text);
            cache[group.Key] = HighlightRuleCompiler.TryMatch(rules, displayText, out HighlightStyle style)
                ? style
                : null;
        }

        return cache;
    }

    private void ReplaceHighlightStyleCache(Dictionary<ViewportHighlightGroupKey, HighlightStyle?>? cache)
    {
        _highlightStyleCache.Clear();
        if (cache is null)
        {
            return;
        }

        foreach ((ViewportHighlightGroupKey key, HighlightStyle? style) in cache)
        {
            _highlightStyleCache[key] = style;
        }
    }

    private IntPtr GetHighlightFont(HighlightStyle? highlight, bool selected)
    {
        if (selected || highlight is not HighlightStyle style)
        {
            return _font;
        }

        if (style.Bold && style.Italic)
        {
            return _boldItalicFont;
        }

        if (style.Bold)
        {
            return _boldFont;
        }

        return style.Italic ? _italicFont : _font;
    }

    private IntPtr GetHighlightBrush(int color)
    {
        if (_highlightBrushes.TryGetValue(color, out IntPtr brush))
        {
            return brush;
        }

        brush = NativeMethods.CreateSolidBrush(color);
        if (brush == IntPtr.Zero)
        {
            return AppTheme.BackgroundBrush;
        }

        _highlightBrushes.Add(color, brush);
        return brush;
    }

    private void ClearHighlightBrushes()
    {
        foreach (IntPtr brush in _highlightBrushes.Values)
        {
            if (brush != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(brush);
            }
        }

        _highlightBrushes.Clear();
    }

    private static bool IsSelectionKeySelected(
        bool selectAll,
        IReadOnlyList<ViewportRowSelectionRange> ranges,
        HashSet<ViewportRowSelectionKey> excluded,
        ViewportRowSelectionKey key)
    {
        if (excluded.Contains(key))
        {
            return false;
        }

        if (selectAll)
        {
            return true;
        }

        for (int i = 0; i < ranges.Count; i++)
        {
            if (ranges[i].Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    private bool HasTextSelection => _textSelectionRowKey is not null || (_textSelectionSegmentKey is not null && _textSelectionContext is not null);

    private bool HasTextSelectionRange => HasTextSelection && _textSelectionAnchorChar != _textSelectionFocusChar;

    private bool IsCellSelectionMode => _reader is IColumnViewportReader;

    private bool IsGridCellSelected(int dataRowIndex, int columnIndex)
    {
        if (!IsCellSelectionMode ||
            columnIndex <= 0 ||
            !TryGetCurrentRowSelection(dataRowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        return IsGridCellSelected(new GridCellKey(rowKey, columnIndex));
    }

    private bool IsGridCellSelected(GridCellKey key)
    {
        if (key.ColumnIndex <= 0)
        {
            return false;
        }

        return _cellSelectionColumns.Contains(key.ColumnIndex) && IsSelectionKeySelected(key.RowKey);
    }

    private bool IsSearchColumnAxisSelected(int columnIndex) =>
        IsCellSelectionMode &&
        columnIndex > 0 &&
        _cellSelectionColumns.Contains(columnIndex);

    private bool IsSearchRowAxisSelected(int dataRowIndex) =>
        IsCellSelectionMode &&
        dataRowIndex >= 0 &&
        TryGetCurrentRowSelection(dataRowIndex, out ViewportRowSelectionKey rowKey, out _) &&
        IsSelectionKeySelected(rowKey);

    private bool IsAllGridCellsSelected()
    {
        if (_reader is not IColumnViewportReader columnReader ||
            !_selectionSelectAllRows ||
            _selectionExcludedRows.Count > 0)
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return false;
        }

        for (int column = 1; column < columnCount; column++)
        {
            if (!_cellSelectionColumns.Contains(column))
            {
                return false;
            }
        }

        return true;
    }

    private bool TryGetCurrentRowSelection(int rowIndex, out ViewportRowSelectionKey key, out string text)
    {
        key = default;
        text = string.Empty;
        if (_reader is not ISelectableViewportReader selectableReader)
        {
            return false;
        }

        IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
        IReadOnlyList<string> rows = _reader.CurrentRows;
        if (rowIndex < 0 || rowIndex >= keys.Count || rowIndex >= rows.Count)
        {
            return false;
        }

        key = keys[rowIndex];
        text = rows[rowIndex];
        return true;
    }

    private bool TryGetTextSelectionContext(
        int rowIndex,
        out ViewportTextSegmentKey segmentKey,
        out ViewportTextSelectionContext context,
        out ViewportTextSegmentRange segmentRange)
    {
        segmentKey = default;
        context = default;
        segmentRange = default;
        if (_reader is not ITextSelectionViewportReader textReader)
        {
            return false;
        }

        IReadOnlyList<ViewportTextSegmentKey> keys = textReader.CurrentTextSegmentKeys;
        if (rowIndex < 0 || rowIndex >= keys.Count)
        {
            return false;
        }

        segmentKey = keys[rowIndex];
        try
        {
            return textReader.TryReadTextSelectionContext(segmentKey, out context) &&
                TryGetTextSegmentRange(context, segmentKey, out segmentRange);
        }
        catch (FilteredLineStaleException)
        {
            _onStale?.Invoke(this);
            return false;
        }
    }

    private static bool TryGetTextSegmentRange(
        ViewportTextSelectionContext context,
        ViewportTextSegmentKey key,
        out ViewportTextSegmentRange segmentRange)
    {
        for (int i = 0; i < context.Segments.Count; i++)
        {
            if (context.Segments[i].Key == key)
            {
                segmentRange = context.Segments[i];
                return true;
            }
        }

        segmentRange = default;
        return false;
    }

    private bool TryGetLogicalTextSelectionPaintRange(
        int rowIndex,
        out int selectionStart,
        out int selectionEnd,
        out bool showIndicator)
    {
        selectionStart = 0;
        selectionEnd = 0;
        showIndicator = false;
        if (_textSelectionSegmentKey is null ||
            _textSelectionContext is not ViewportTextSelectionContext context ||
            _reader is not ITextSelectionViewportReader textReader)
        {
            return false;
        }

        IReadOnlyList<ViewportTextSegmentKey> keys = textReader.CurrentTextSegmentKeys;
        if (rowIndex < 0 || rowIndex >= keys.Count)
        {
            return false;
        }

        ViewportTextSegmentKey currentSegment = keys[rowIndex];
        if (currentSegment.GroupKey != context.GroupKey ||
            !TryGetTextSegmentRange(context, currentSegment, out ViewportTextSegmentRange segmentRange))
        {
            return false;
        }

        showIndicator = true;
        if (!HasTextSelectionRange)
        {
            return true;
        }

        int globalStart = Math.Clamp(Math.Min(_textSelectionAnchorChar, _textSelectionFocusChar), 0, context.Text.Length);
        int globalEnd = Math.Clamp(Math.Max(_textSelectionAnchorChar, _textSelectionFocusChar), 0, context.Text.Length);
        int segmentEnd = segmentRange.Start + segmentRange.Length;
        int intersectionStart = Math.Max(globalStart, segmentRange.Start);
        int intersectionEnd = Math.Min(globalEnd, segmentEnd);
        if (intersectionEnd <= intersectionStart)
        {
            return true;
        }

        selectionStart = intersectionStart - segmentRange.Start;
        selectionEnd = intersectionEnd - segmentRange.Start;
        return true;
    }

    private ViewportRowSelectionKey? GetCurrentRowSelectionKey(int rowIndex) =>
        TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey key, out _) ? key : null;

    private bool TryFindCurrentRowIndex(ViewportRowSelectionKey? key, out int rowIndex)
    {
        rowIndex = -1;
        if (key is null || _reader is not ISelectableViewportReader selectableReader)
        {
            return false;
        }

        IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].Equals(key.Value))
            {
                rowIndex = i;
                return true;
            }
        }

        return false;
    }

    private bool TryFindCurrentTextSegmentIndex(ViewportTextSegmentKey key, out int rowIndex)
    {
        rowIndex = -1;
        if (_reader is not ITextSelectionViewportReader textReader)
        {
            return false;
        }

        IReadOnlyList<ViewportTextSegmentKey> keys = textReader.CurrentTextSegmentKeys;
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i] == key)
            {
                rowIndex = i;
                return true;
            }
        }

        return false;
    }

    private void ActivateRowAt(int dataRowIndex, long mouseSelectionOrder = 0)
    {
        if (_onRowActivated is null ||
            _reader is not IFileOffsetViewportReader offsetReader ||
            _reader is not ISelectableViewportReader selectableReader)
        {
            return;
        }

        IReadOnlyList<ViewportRowSelectionKey> rowKeys = selectableReader.CurrentRowSelectionKeys;
        if (dataRowIndex < 0 || dataRowIndex >= _reader.CurrentRows.Count || dataRowIndex >= rowKeys.Count)
        {
            return;
        }

        ViewportRowSelectionKey rowKey = rowKeys[dataRowIndex];
        long rowOrdinal = offsetReader.TopRowOrdinal + dataRowIndex;
        try
        {
            if (offsetReader.TryGetRowStartOffset(rowOrdinal, out long startOffset) && startOffset == rowKey.StartOffset)
            {
                _onRowActivated(this, rowKey, mouseSelectionOrder != 0 ? mouseSelectionOrder : _keyboardActivationOrder);
            }
        }
        catch (FilteredLineStaleException)
        {
            _onStale?.Invoke(this);
        }
    }

    private bool OnKeyDown(int key, bool systemKey = false, bool altContext = false)
    {
        bool control = IsControlKeyDown();
        bool shift = IsShiftKeyDown();
        bool alt = altContext || IsAltKeyDown();
        bool pageKey = IsPageKey(key);
        bool movement = IsArrowKey(key) || pageKey || key is NativeMethods.VK_HOME or NativeMethods.VK_END;
        if (systemKey && (!alt || !movement || (shift && !pageKey)))
        {
            return pageKey && control;
        }

        if (movement)
        {
            if (!(pageKey && control) && !(alt && shift))
            {
                QueueKeyboardCommand(new(key, control, shift, alt));
            }

            return true;
        }

        if ((control && key is (NativeMethods.VK_A or NativeMethods.VK_C)) ||
            (key == NativeMethods.VK_Z && control && !shift) ||
            (key == NativeMethods.VK_DELETE && !control && !shift))
        {
            QueueKeyboardCommand(new(key, control, shift, Alt: false));
            return true;
        }

        if (key == NativeMethods.VK_V && control && !shift)
        {
            _onPasteRequested?.Invoke();
        }
        return !systemKey;
    }

    private void QueueKeyboardCommand(KeyboardCommand command)
    {
        command = command with { InteractionOrder = RecordDirectInteraction() };
        if (command.Key == NativeMethods.VK_C)
        {
            var copy = new ViewportCopyRequest(_getClipboardSequence());
            ViewportCopyRequest? previous = s_pendingCopy;
            s_pendingCopy = _pendingCopy = copy;
            previous?.Complete();
            command = command with { Copy = copy };
        }
        else if (command.Key is NativeMethods.VK_DELETE or NativeMethods.VK_Z)
        {
            MemoryEditKind kind = command.Key == NativeMethods.VK_DELETE ? MemoryEditKind.Delete : MemoryEditKind.Undo;
            if (_reserveMemoryEdit?.Invoke(kind, _hwnd) is not MemoryDocumentEdits.Request edit)
            {
                return;
            }

            command = command with { Edit = edit };
        }

        _queuedKeyboardCommands.Enqueue(command);
        DispatchKeyboardCommands();
    }

    public ViewportCopyRequest? GetPendingCopy()
    {
        if (_pendingCopy is not { IsPending: true } copy || !ReferenceEquals(copy, s_pendingCopy))
        {
            return null;
        }

        if (copy.ClipboardSequence != 0 && ClipboardText.HasSequenceChanged(copy.ClipboardSequence, _getClipboardSequence()))
        {
            CompleteCopy(copy);
            return null;
        }

        return copy;
    }

    public void QueueMemoryAppend(MemoryDocumentEdits.Request edit)
    {
        QueueKeyboardCommand(new(NativeMethods.VK_V, Control: true, Shift: true, Alt: false, Edit: edit));
    }

    private long RecordDirectInteraction() => _latestInteractionOrder = Interlocked.Increment(ref s_nextInteractionOrder);

    private void DispatchKeyboardCommands()
    {
        if (_dispatchingKeyboardCommands)
        {
            return;
        }

        _dispatchingKeyboardCommands = true;
        long previousOrder = _keyboardActivationOrder;
        try
        {
            while (_keyboardViewportRequestId == 0 && _waitingMemoryEdit is null && _queuedKeyboardCommands.TryDequeue(out var command))
            {
                _keyboardActivationOrder = command.InteractionOrder;
                ExecuteKeyboardCommand(command);
            }
        }
        finally
        {
            _keyboardActivationOrder = previousOrder;
            _dispatchingKeyboardCommands = false;
            if (_keyboardViewportRequestId == 0)
            {
                _keepKeyboardHorizontalOffset = false;
            }
        }
    }

    private void ExecuteKeyboardCommand(KeyboardCommand command)
    {
        if (command.Edit is MemoryDocumentEdits.Request edit)
        {
            if (!edit.Finished)
            {
                _waitingMemoryEdit = edit;
                edit.Completed += ResumeAfterMemoryEdit;
                if (edit.Kind == MemoryEditKind.Delete)
                {
                    edit.Ready(TryGetSelectedRowKeys(out var rows) ? rows : null);
                }
                else
                {
                    edit.Ready();
                }
            }

            return;
        }

        var (key, control, shift, alt, _, copy, _) = command;
        bool homeEndKey = key is NativeMethods.VK_HOME or NativeMethods.VK_END;
        if ((key is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT || (homeEndKey && !control)) &&
            (!shift || IsCellSelectionMode))
        {
            _keepKeyboardHorizontalOffset = false;
        }

        if (alt)
        {
            HandleAltScrollKey(key, control);
            return;
        }

        if (homeEndKey)
        {
            TryHandleControlArrowKey(GetHomeEndArrowKey(key, vertical: control), extendSelection: shift);
            return;
        }

        if (IsPageKey(key))
        {
            StartPageSelection(key == NativeMethods.VK_PRIOR ? -1 : 1, extendSelection: shift);
            return;
        }

        if (key == NativeMethods.VK_A)
        {
            if (IsCellSelectionMode)
            {
                SelectAllGridCells();
            }
            else
            {
                SelectAllRows();
            }

            return;
        }

        if (copy is not null)
        {
            try
            {
                CopySelectionToClipboard(includeHeaders: shift, copy);
            }
            finally
            {
                CompleteCopy(copy);
            }
            return;
        }

        if (control && TryHandleControlArrowKey(key, extendSelection: shift))
        {
            return;
        }

        if (IsCellSelectionMode)
        {
            if (shift)
            {
                TryHandleShiftCellSelectionKey(key);
            }
            else if (!control)
            {
                TryHandleSearchCellKeyboardNavigation(key);
            }

            return;
        }

        if (!TryHandleRowVerticalArrowKey(key, extendSelection: shift) && !control && !shift && _onRowActivated is null)
        {
            ScrollHorizontallyWithArrow(key, jumpToEdge: false);
        }
    }

    private void ResumeAfterMemoryEdit()
    {
        _waitingMemoryEdit = null;
        DispatchKeyboardCommands();
    }

    private void StartPageSelection(int direction, bool extendSelection)
    {
        if (_reader is not ProjectedViewport { HasContent: true })
        {
            return;
        }

        int columnCount = IsCellSelectionMode && _reader is IColumnViewportReader columns
            ? GetGridColumnCount(columns)
            : 0;
        int selectedColumn = columnCount > 1 ? ResolveKeyboardCellSelectionFocusColumn(columnCount) : -1;
        if (extendSelection && !(selectedColumn > 0
                ? EnsureCellSelectionAnchorFromCurrentFocus(selectedColumn)
                : EnsureRowSelectionAnchorFromCurrentFocus()))
        {
            return;
        }

        if (direction < 0 && _onRowActivated is null)
        {
            SuspendTailFollow();
        }

        QueueSearchKeyboardSelectionRequest(
            ViewportRequestKind.MovePageSelection,
            PendingSearchKeyboardSelection.ComputedRow,
            deltaLines: direction * VisibleDataLineCount,
            selectedColumn: selectedColumn,
            extendSelection: extendSelection,
            activate: _onRowActivated is not null,
            selectionFocus: columnCount > 1 ? _cellSelectionFocusKey?.RowKey : _selectionFocusKey,
            selectionFocusSegment: _selectionFocusSegment);
    }

    private void HandleAltScrollKey(int key, bool control)
    {
        if (IsPageKey(key))
        {
            Scroll(key == NativeMethods.VK_PRIOR ? NativeMethods.SB_PAGEUP : NativeMethods.SB_PAGEDOWN,
                0d, preserveTextSelection: true, fromKeyboard: true);
            return;
        }

        bool jumpToEdge = control;
        if (key is NativeMethods.VK_HOME or NativeMethods.VK_END)
        {
            key = GetHomeEndArrowKey(key, vertical: jumpToEdge);
            jumpToEdge = true;
        }

        switch (key)
        {
            case NativeMethods.VK_LEFT:
            case NativeMethods.VK_RIGHT:
                ScrollHorizontallyWithArrow(key, jumpToEdge);
                break;
            case NativeMethods.VK_UP:
            case NativeMethods.VK_DOWN:
                bool up = key == NativeMethods.VK_UP;
                if (jumpToEdge)
                {
                    Scroll(up ? NativeMethods.SB_TOP : NativeMethods.SB_BOTTOM, 0d, preserveTextSelection: true, fromKeyboard: true);
                }
                else
                {
                    ScrollByLines(up ? -1 : 1, preserveTextSelection: true, fromKeyboard: true);
                }

                break;
        }
    }

    private static int GetHomeEndArrowKey(int key, bool vertical) =>
        (vertical, key == NativeMethods.VK_HOME) switch
        {
            (true, true) => NativeMethods.VK_UP,
            (true, false) => NativeMethods.VK_DOWN,
            (false, true) => NativeMethods.VK_LEFT,
            _ => NativeMethods.VK_RIGHT
        };

    private void ScrollHorizontallyWithArrow(int key, bool jumpToEdge)
    {
        bool left = key == NativeMethods.VK_LEFT;
        int offset = jumpToEdge
            ? (left ? 0 : int.MaxValue)
            : _xOffsetChars + (left ? -1 : 1);
        SetHorizontalOffset(offset, preserveTextSelection: true);
    }

    private bool TryHandleControlArrowKey(int key, bool extendSelection)
    {
        if (_reader is null || !IsArrowKey(key))
        {
            return false;
        }

        if (IsCellSelectionMode && TryHandleControlCellArrowKey(key, extendSelection))
        {
            return true;
        }

        if (key == NativeMethods.VK_UP || key == NativeMethods.VK_DOWN)
        {
            return TryHandleControlVerticalArrowKey(key, extendSelection, selectedColumn: -1);
        }

        if (_onRowActivated is null && !extendSelection)
        {
            ScrollHorizontallyWithArrow(key, jumpToEdge: true);
        }

        return true;
    }

    private bool TryHandleControlVerticalArrowKey(int key, bool extendSelection, int selectedColumn)
    {
        if (_reader is null || key is not (NativeMethods.VK_UP or NativeMethods.VK_DOWN))
        {
            return false;
        }

        ViewportRequestKind kind = key == NativeMethods.VK_UP
            ? ViewportRequestKind.JumpHome
            : ViewportRequestKind.JumpEnd;
        PendingSearchKeyboardSelection pendingSelection = key == NativeMethods.VK_UP
            ? PendingSearchKeyboardSelection.FirstVisibleRow
            : PendingSearchKeyboardSelection.LastVisibleRow;

        if (extendSelection)
        {
            bool hasAnchor = selectedColumn > 0
                ? EnsureCellSelectionAnchorFromCurrentFocus(selectedColumn)
                : EnsureRowSelectionAnchorFromCurrentFocus();
            if (!hasAnchor)
            {
                return false;
            }
        }

        if (key == NativeMethods.VK_UP)
        {
            SuspendTailFollow();
        }
        else
        {
            _tailFollowSuspended = false;
        }

        bool activatePendingSelection = selectedColumn > 0 || (!extendSelection && _onRowActivated is not null);
        return QueueSearchKeyboardSelectionRequest(
            kind,
            pendingSelection,
            selectedColumn: selectedColumn,
            extendSelection: extendSelection,
            activate: activatePendingSelection);
    }

    private bool TryHandleControlCellArrowKey(int key, bool extendSelection)
    {
        if (_reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0)
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return false;
        }

        int currentColumn = ResolveKeyboardCellSelectionFocusColumn(columnCount);
        if (key == NativeMethods.VK_UP || key == NativeMethods.VK_DOWN)
        {
            return TryHandleControlVerticalArrowKey(key, extendSelection, currentColumn);
        }

        if (key != NativeMethods.VK_LEFT && key != NativeMethods.VK_RIGHT)
        {
            return false;
        }

        bool alignFirstColumnStart = key == NativeMethods.VK_LEFT;
        int targetColumn = alignFirstColumnStart ? 1 : columnCount - 1;
        if (extendSelection && !EnsureCellSelectionAnchorFromCurrentFocus(currentColumn))
        {
            return false;
        }

        if (TryGetOffscreenGridCellFocusOrdinal(out long rowOrdinal, requireVisibleRow: true))
        {
            return QueueSearchKeyboardSelectionAtRowOrdinal(
                rowOrdinal,
                targetColumn,
                extendSelection: extendSelection,
                activate: false,
                revealNearestEdge: true,
                alignFirstColumnStart: alignFirstColumnStart);
        }

        if (TryMoveFromOffscreenLogCell(0, targetColumn, extendSelection, alignFirstColumnStart))
        {
            return true;
        }

        int currentRow = ResolveKeyboardCellSelectionFocusRow();
        return ApplyGridKeyboardSelection(currentRow, targetColumn, extendSelection, activate: false, alignFirstColumnStart);
    }

    private bool TryHandleRowVerticalArrowKey(int key, bool extendSelection)
    {
        if (key is not (NativeMethods.VK_UP or NativeMethods.VK_DOWN) ||
            _reader is not ISelectableViewportReader ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0)
        {
            return false;
        }

        bool activate = !extendSelection && _onRowActivated is not null;
        if (!extendSelection && (!HasSelection || _selectionFocusKey is null))
        {
            return SelectSingleCurrentRow(0, activate);
        }

        int direction = key == NativeMethods.VK_UP ? -1 : 1;
        if (_selectionFocusKey is { } focus && !IsSelectionRowVisible(focus))
        {
            if (_reader is not ProjectedViewport { Source: LogRecordSource })
            {
                return SelectRow(ResolveKeyboardSelectionFocusIndex());
            }

            if (extendSelection && !EnsureRowSelectionAnchorFromCurrentFocus())
            {
                return false;
            }

            if (direction < 0)
            {
                SuspendTailFollow();
            }

            return QueueSearchKeyboardSelectionRequest(
                ViewportRequestKind.MoveAdjacentRecordSelection,
                PendingSearchKeyboardSelection.ComputedRow,
                deltaLines: direction,
                extendSelection: extendSelection,
                activate: activate,
                selectionFocus: focus,
                selectionFocusSegment: _selectionFocusSegment);
        }

        int current = ResolveKeyboardSelectionFocusIndex();
        int target = FindAdjacentSelectionRowIndex(current, direction);
        if (target != current)
        {
            return SelectRow(target);
        }

        if (extendSelection && !EnsureRowSelectionAnchorFromCurrentFocus())
        {
            return false;
        }

        return QueueSearchKeyboardSelectionScroll(direction, extendSelection: extendSelection, activate: activate);

        bool SelectRow(int index) => extendSelection
            ? ExtendRowSelectionTo(index, activate)
            : SelectSingleCurrentRow(index, activate);
    }

    private bool TryHandleSearchCellKeyboardNavigation(int key)
    {
        if (!IsArrowKey(key) ||
            _reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0)
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return false;
        }

        int currentColumn = ResolveKeyboardCellSelectionFocusColumn(columnCount);
        if (key == NativeMethods.VK_LEFT || key == NativeMethods.VK_RIGHT)
        {
            bool moveLeft = key == NativeMethods.VK_LEFT;
            bool focusOutside = false;
            bool hasOffscreenRow = false;
            long rowOrdinal = 0;
            if (_cellSelectionFocusKey is { } focus)
            {
                focusOutside = !IsSelectionRowVisible(focus.RowKey);
                hasOffscreenRow = focusOutside && _reader is IRowOrdinalViewportReader ordinalReader &&
                    ordinalReader.TryGetRowOrdinal(focus.RowKey, out rowOrdinal);

                if (TryRevealWideGridColumnEdge(columnReader, currentColumn, moveLeft))
                {
                    if (hasOffscreenRow)
                    {
                        return QueueSearchKeyboardSelectionAtRowOrdinal(
                            rowOrdinal, currentColumn, extendSelection: false, activate: false,
                            revealEdgeToLeft: moveLeft, revealNearestEdge: true);
                    }

                    return !focusOutside ||
                        TryMoveFromOffscreenLogCell(0, currentColumn, extendSelection: false, revealEdgeToLeft: moveLeft) ||
                        SelectSingleGridCell(0, currentColumn, activate: false);
                }
            }

            int nextColumn = moveLeft
                ? Math.Max(1, currentColumn - 1)
                : Math.Min(columnCount - 1, currentColumn + 1);
            if (hasOffscreenRow)
            {
                return QueueSearchKeyboardSelectionAtRowOrdinal(
                    rowOrdinal,
                    nextColumn,
                    extendSelection: false,
                    activate: false,
                    revealNearestEdge: true);
            }

            if (TryMoveFromOffscreenLogCell(0, nextColumn, extendSelection: false))
            {
                return true;
            }

            int visibleCurrentRow = focusOutside ? 0 : ResolveKeyboardCellSelectionFocusRow();
            return SelectSingleGridCell(visibleCurrentRow, nextColumn, activate: false);
        }

        if (_cellSelectionFocusKey is null)
        {
            return SelectSingleGridCell(0, currentColumn, activate: true, ensureColumnVisible: !_keepKeyboardHorizontalOffset);
        }

        int direction = key == NativeMethods.VK_UP ? -1 : 1;
        if (TryGetOffscreenGridCellFocusOrdinal(out long currentRowOrdinal, requireVisibleRow: true))
        {
            return QueueSearchKeyboardSelectionAtRowOrdinal(
                Math.Max(0, currentRowOrdinal + direction),
                currentColumn,
                extendSelection: false,
                activate: true,
                revealNearestEdge: true);
        }

        if (TryMoveFromOffscreenLogCell(direction, currentColumn, extendSelection: false))
        {
            return true;
        }

        int currentRow = ResolveKeyboardCellSelectionFocusRow();
        int target = FindAdjacentSelectionRowIndex(currentRow, direction);
        if (target != currentRow)
        {
            return SelectSingleGridCell(target, currentColumn, activate: true, ensureColumnVisible: !_keepKeyboardHorizontalOffset);
        }

        return QueueSearchKeyboardSelectionScroll(direction, currentColumn);
    }

    private bool SelectSingleCurrentRow(int rowIndex, bool activate)
    {
        if (!TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        _selectionAnchorDataIndex = rowIndex;
        _selectionAnchorKey = rowKey;
        SetRowSelectionFocus(rowIndex, rowKey);

        List<ViewportRowSelectionRange> ranges = new() { new ViewportRowSelectionRange(rowKey, rowKey) };
        ReplaceSelection(selectAll: false, ranges, new HashSet<ViewportRowSelectionKey>());
        if (activate)
        {
            ActivateRowAt(rowIndex);
        }

        return true;
    }

    private bool SelectSingleGridCell(int rowIndex, int columnIndex, bool activate, bool ensureColumnVisible = true)
    {
        if (_reader is not IColumnViewportReader columnReader ||
            !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
        {
            return false;
        }

        int maxColumn = Math.Max(1, GetGridColumnCount(columnReader) - 1);
        columnIndex = Math.Clamp(columnIndex, 1, maxColumn);
        var key = new GridCellKey(rowKey, columnIndex);
        _cellSelectionAnchorDataIndex = rowIndex;
        _cellSelectionFocusDataIndex = rowIndex;
        _cellSelectionAnchorKey = key;
        _cellSelectionFocusKey = key;
        ReplaceCellSelection(
            selectAllRows: false,
            new List<ViewportRowSelectionRange> { new(rowKey, rowKey) },
            new HashSet<ViewportRowSelectionKey>(),
            new HashSet<int> { columnIndex });
        if (ensureColumnVisible)
        {
            EnsureGridColumnVisible(columnIndex);
        }
        if (activate)
        {
            ActivateRowAt(rowIndex);
        }

        return true;
    }

    private bool EnsureRowSelectionAnchorFromCurrentFocus()
    {
        if (_reader is null ||
            _reader.CurrentRows.Count == 0 ||
            _reader is not ISelectableViewportReader)
        {
            return false;
        }

        if (_selectionAnchorKey is null)
        {
            int current = ResolveKeyboardSelectionFocusIndex();
            _selectionAnchorDataIndex = current;
            _selectionAnchorKey = GetCurrentRowSelectionKey(current);
            return _selectionAnchorKey is not null;
        }

        TryFindCurrentRowIndex(_selectionAnchorKey, out _selectionAnchorDataIndex);
        return true;
    }

    private bool EnsureCellSelectionAnchorFromCurrentFocus(int currentColumn)
    {
        if (_reader is null ||
            _reader.CurrentRows.Count == 0 ||
            _reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader)
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        currentColumn = Math.Clamp(currentColumn, 1, Math.Max(1, columnCount - 1));
        if (_cellSelectionAnchorKey is null)
        {
            if (_cellSelectionFocusKey is GridCellKey focusKey)
            {
                _cellSelectionAnchorKey = focusKey;
                TryFindCurrentRowIndex(focusKey.RowKey, out _cellSelectionAnchorDataIndex);
                return true;
            }

            int currentRow = ResolveKeyboardCellSelectionFocusRow();
            if (!TryGetCurrentRowSelection(currentRow, out ViewportRowSelectionKey currentRowKey, out _))
            {
                return false;
            }

            _cellSelectionAnchorDataIndex = currentRow;
            _cellSelectionAnchorKey = new GridCellKey(currentRowKey, currentColumn);
            return true;
        }

        TryFindCurrentRowIndex(_cellSelectionAnchorKey.Value.RowKey, out _cellSelectionAnchorDataIndex);
        return true;
    }

    private bool ExtendRowSelectionTo(int target, bool activate)
    {
        if (_reader is null ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0 ||
            _reader is not ISelectableViewportReader)
        {
            return false;
        }

        target = Math.Clamp(target, 0, _reader.CurrentRows.Count - 1);
        if (!EnsureRowSelectionAnchorFromCurrentFocus())
        {
            return false;
        }

        SetRowSelectionFocus(target, GetCurrentRowSelectionKey(target));
        if (_selectionAnchorKey is null || _selectionFocusKey is null)
        {
            return false;
        }

        ReplaceSelection(selectAll: false, [new(_selectionAnchorKey.Value, _selectionFocusKey.Value)], []);
        if (activate)
        {
            ActivateRowAt(target);
        }

        return true;
    }

    private void EnsureGridColumnVisible(int columnIndex)
    {
        if (_reader is not IColumnViewportReader columnReader ||
            !TryGetGridColumnBounds(columnReader, columnIndex, out int columnStart, out int columnEnd))
        {
            return;
        }

        int visibleColumns = GetHorizontalVisibleColumnCount();
        int visibleStart = _xOffsetChars;
        int visibleEnd = visibleStart + visibleColumns;
        int columnWidth = columnEnd - columnStart;
        if (columnWidth <= visibleColumns)
        {
            if (columnStart < visibleStart)
            {
                SetHorizontalOffset(columnStart);
            }
            else if (columnEnd > visibleEnd)
            {
                SetHorizontalOffset(columnEnd - visibleColumns);
            }

            return;
        }

        if (visibleStart < columnStart)
        {
            SetHorizontalOffset(columnStart);
        }
        else if (visibleEnd > columnEnd)
        {
            SetHorizontalOffset(columnEnd - visibleColumns);
        }
    }

    private bool TryRevealWideGridColumnEdge(IColumnViewportReader reader, int columnIndex, bool moveLeft)
    {
        if (!TryGetGridColumnBounds(reader, columnIndex, out int columnStart, out int columnEnd))
        {
            return false;
        }

        int visibleColumns = GetHorizontalVisibleColumnCount();
        int edge = moveLeft ? columnStart : columnEnd - 1;
        if (columnEnd - columnStart <= visibleColumns ||
            (edge >= _xOffsetChars && edge < _xOffsetChars + visibleColumns))
        {
            return false;
        }

        SetHorizontalOffset(moveLeft ? columnStart : columnEnd - visibleColumns, preserveTextSelection: true);
        return true;
    }

    private bool TryGetGridColumnBounds(IColumnViewportReader reader, int columnIndex, out int start, out int end)
    {
        start = end = 0;
        int[] widths = CalculateColumnWidths(reader);
        if (columnIndex <= 0 || columnIndex >= widths.Length)
        {
            return false;
        }

        for (int i = 1; i < columnIndex; i++)
        {
            start += Math.Max(1, widths[i]);
        }

        end = start + Math.Max(1, widths[columnIndex]);
        return true;
    }

    private bool IsSelectionRowVisible(ViewportRowSelectionKey rowKey) =>
        TryFindCurrentRowIndex(rowKey, out int rowIndex) && rowIndex < VisibleDataLineCount;

    private bool TryGetOffscreenGridCellFocusOrdinal(out long rowOrdinal, bool requireVisibleRow = false)
    {
        rowOrdinal = 0;
        if (_cellSelectionFocusKey is not GridCellKey focusKey ||
            (TryFindCurrentRowIndex(focusKey.RowKey, out int rowIndex) &&
                (!requireVisibleRow || rowIndex < VisibleDataLineCount)) ||
            _reader is not IRowOrdinalViewportReader ordinalReader)
        {
            return false;
        }

        return ordinalReader.TryGetRowOrdinal(focusKey.RowKey, out rowOrdinal);
    }

    /// <summary>
    /// Starts from a selected cell of the main log that is not on the screen. The log has no row numbers,
    /// so the row is found by its offset. A direction of zero keeps the row and only brings it back.
    /// </summary>
    private bool TryMoveFromOffscreenLogCell(
        int direction,
        int column,
        bool extendSelection,
        bool alignFirstColumnStart = false,
        bool? revealEdgeToLeft = null)
    {
        if (_cellSelectionFocusKey is not { } focus ||
            IsSelectionRowVisible(focus.RowKey) ||
            _reader is not ProjectedViewport { Source: LogRecordSource })
        {
            return false;
        }

        if (direction <= 0)
        {
            SuspendTailFollow();
        }

        return QueueSearchKeyboardSelectionRequest(
            ViewportRequestKind.MoveAdjacentRecordSelection,
            revealEdgeToLeft switch
            {
                true => PendingSearchKeyboardSelection.RevealGridColumnStart,
                false => PendingSearchKeyboardSelection.RevealGridColumnEnd,
                _ => PendingSearchKeyboardSelection.ComputedRow
            },
            deltaLines: direction,
            selectedColumn: column,
            extendSelection: extendSelection,
            activate: false,
            selectionFocus: focus.RowKey,
            alignFirstColumnStart: alignFirstColumnStart);
    }

    private bool QueueSearchKeyboardSelectionScroll(int direction, int selectedColumn = -1, bool extendSelection = false, bool activate = true)
    {
        PendingSearchKeyboardSelection pendingSelection = direction < 0
            ? PendingSearchKeyboardSelection.FirstVisibleRow
            : PendingSearchKeyboardSelection.LastVisibleRow;
        if (direction < 0)
        {
            SuspendTailFollow();
        }

        return QueueSearchKeyboardSelectionRequest(
            ViewportRequestKind.ScrollByLines,
            pendingSelection,
            deltaLines: direction,
            selectedColumn: selectedColumn,
            extendSelection: extendSelection,
            activate: activate);
    }

    private bool QueueSearchKeyboardSelectionAtRowOrdinal(
        long rowOrdinal,
        int selectedColumn,
        bool extendSelection,
        bool activate,
        bool? revealEdgeToLeft = null,
        bool revealNearestEdge = false,
        bool alignFirstColumnStart = false,
        long synchronizationOrder = 0)
    {
        int visibleLines = VisibleDataLineCount;
        long requestedTopOrdinal = rowOrdinal;
        if (revealNearestEdge && _reader is IFileOffsetViewportReader viewport)
        {
            requestedTopOrdinal = ProjectedViewport.GetNearestTopRowOrdinal(viewport.TopRowOrdinal, rowOrdinal, visibleLines);
        }

        long requestId = QueueViewportRequest(
            ViewportRequestKind.LoadAtRowOrdinal,
            requestedRowOrdinal: requestedTopOrdinal,
            visibleLines: visibleLines,
            preserveTextSelection: revealEdgeToLeft.HasValue,
            fromKeyboard: synchronizationOrder == 0,
            synchronizationOrder: synchronizationOrder);
        if (requestId == 0L)
        {
            return false;
        }

        _pendingSearchKeyboardSelection = revealEdgeToLeft switch
        {
            true => PendingSearchKeyboardSelection.RevealGridColumnStart,
            false => PendingSearchKeyboardSelection.RevealGridColumnEnd,
            _ => synchronizationOrder != 0
                ? PendingSearchKeyboardSelection.SynchronizedRowOrdinal
                : PendingSearchKeyboardSelection.SpecificRowOrdinal
        };
        _pendingSearchKeyboardSelectionRequestId = requestId;
        _pendingSearchKeyboardSelectionColumn = selectedColumn;
        _pendingSearchKeyboardSelectionRowOrdinal = rowOrdinal;
        _pendingSearchKeyboardSelectionExtend = extendSelection;
        _pendingSearchKeyboardSelectionActivate = activate;
        _pendingSearchKeyboardSelectionAlignFirstColumnStart = alignFirstColumnStart;
        return true;
    }

    private bool QueueSearchKeyboardSelectionRequest(
        ViewportRequestKind kind,
        PendingSearchKeyboardSelection pendingSelection,
        int deltaLines = 0,
        int selectedColumn = -1,
        bool extendSelection = false,
        bool activate = true,
        ViewportRowSelectionKey? selectionFocus = null,
        int selectionFocusSegment = 0,
        bool alignFirstColumnStart = false)
    {
        long requestId = QueueViewportRequest(
            kind,
            deltaLines: deltaLines,
            visibleLines: VisibleDataLineCount,
            selectionFocus: selectionFocus,
            selectionFocusSegment: selectionFocusSegment,
            fromKeyboard: true);
        if (requestId == 0L)
        {
            return false;
        }

        _pendingSearchKeyboardSelection = pendingSelection;
        _pendingSearchKeyboardSelectionRequestId = requestId;
        _pendingSearchKeyboardSelectionColumn = selectedColumn;
        _pendingSearchKeyboardSelectionExtend = extendSelection;
        _pendingSearchKeyboardSelectionActivate = activate;
        _pendingSearchKeyboardSelectionAlignFirstColumnStart = alignFirstColumnStart;
        return true;
    }

    private bool ApplyPendingSearchKeyboardSelection(long requestId, int selectionIndex)
    {
        if (_pendingSearchKeyboardSelection == PendingSearchKeyboardSelection.None ||
            _pendingSearchKeyboardSelectionRequestId != requestId)
        {
            return false;
        }

        PendingSearchKeyboardSelection pendingSelection = _pendingSearchKeyboardSelection;
        int pendingColumn = _pendingSearchKeyboardSelectionColumn;
        long pendingRowOrdinal = _pendingSearchKeyboardSelectionRowOrdinal;
        bool extendSelection = _pendingSearchKeyboardSelectionExtend;
        bool activate = _pendingSearchKeyboardSelectionActivate;
        bool alignFirstColumnStart = _pendingSearchKeyboardSelectionAlignFirstColumnStart;
        bool preserveHorizontalOffset = requestId == _keyboardViewportRequestId && _keepKeyboardHorizontalOffset;
        ClearPendingSearchKeyboardSelection();
        if (_reader is null || _reader.CurrentRows.Count == 0)
        {
            return false;
        }

        bool revealGridEdge = pendingSelection is PendingSearchKeyboardSelection.RevealGridColumnStart
            or PendingSearchKeyboardSelection.RevealGridColumnEnd;
        int rowIndex;
        if (pendingSelection == PendingSearchKeyboardSelection.ComputedRow || (revealGridEdge && selectionIndex >= 0))
        {
            if (selectionIndex < 0)
            {
                return false;
            }

            rowIndex = selectionIndex;
        }
        else if (revealGridEdge || pendingSelection is PendingSearchKeyboardSelection.SpecificRowOrdinal or PendingSearchKeyboardSelection.SynchronizedRowOrdinal)
        {
            rowIndex = 0;
            if (_reader is IFileOffsetViewportReader offsetReader)
            {
                long relativeRow = pendingRowOrdinal - offsetReader.TopRowOrdinal;
                rowIndex = (int)Math.Clamp(relativeRow, 0, _reader.CurrentRows.Count - 1);
            }
        }
        else
        {
            rowIndex = pendingSelection == PendingSearchKeyboardSelection.FirstVisibleRow
                ? 0
                : _reader.CurrentRows.Count - 1;
        }

        if (revealGridEdge)
        {
            if (!preserveHorizontalOffset && _reader is IColumnViewportReader columns && _cellSelectionFocusKey is { } focus &&
                focus.ColumnIndex == pendingColumn && focus.RowKey == GetCurrentRowSelectionKey(rowIndex))
            {
                return TryRevealWideGridColumnEdge(
                    columns, pendingColumn, moveLeft: pendingSelection == PendingSearchKeyboardSelection.RevealGridColumnStart);
            }

            return false;
        }

        if (pendingSelection == PendingSearchKeyboardSelection.SynchronizedRowOrdinal)
        {
            if (IsCellSelectionMode && TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _))
            {
                SelectSingleGridRow(rowIndex, rowKey, preserveColumns: true);
                return true;
            }

            return SelectSingleCurrentRow(rowIndex, activate: false);
        }

        if (IsCellSelectionMode && _reader is IColumnViewportReader columnReader)
        {
            int column = pendingColumn > 0
                ? Math.Clamp(pendingColumn, 1, Math.Max(1, GetGridColumnCount(columnReader) - 1))
                : ResolveKeyboardCellSelectionFocusColumn(GetGridColumnCount(columnReader));
            return ApplyGridKeyboardSelection(rowIndex, column, extendSelection, activate, alignFirstColumnStart, preserveHorizontalOffset);
        }

        return extendSelection
            ? ExtendRowSelectionTo(rowIndex, activate)
            : SelectSingleCurrentRow(rowIndex, activate);
    }

    private bool ApplyGridKeyboardSelection(
        int rowIndex,
        int column,
        bool extendSelection,
        bool activate,
        bool alignFirstColumnStart,
        bool preserveHorizontalOffset = false)
    {
        bool selected = extendSelection
            ? ExtendGridCellSelectionTo(rowIndex, column, activate, ensureColumnVisible: !preserveHorizontalOffset)
            : SelectSingleGridCell(rowIndex, column, activate, ensureColumnVisible: !preserveHorizontalOffset);
        if (selected && alignFirstColumnStart && !preserveHorizontalOffset)
        {
            SetHorizontalOffset(0);
        }

        return selected;
    }

    private void CancelKeyboardCommands()
    {
        if (_keyboardViewportRequestId != 0 && _keyboardViewportRequestId == _latestViewportRequestId)
        {
            _latestViewportRequestId = ++_nextViewportRequestId;
            if (_pendingViewportRequest?.Id == _keyboardViewportRequestId)
            {
                _pendingViewportRequest = null;
            }
        }

        _keyboardViewportRequestId = 0;
        _keepKeyboardHorizontalOffset = false;
        if (_waitingMemoryEdit is MemoryDocumentEdits.Request waiting)
        {
            _waitingMemoryEdit = null;
            waiting.Completed -= ResumeAfterMemoryEdit;
            waiting.OnPaneCommandsCanceled();
        }

        while (_queuedKeyboardCommands.TryDequeue(out var command))
        {
            command.Edit?.OnPaneCommandsCanceled();
            if (command.Copy is not null)
            {
                CompleteCopy(command.Copy);
            }
        }
        ClearPendingSearchKeyboardSelection();
    }

    private void ClearPendingSearchKeyboardSelection()
    {
        _pendingSearchKeyboardSelection = PendingSearchKeyboardSelection.None;
        _pendingSearchKeyboardSelectionRequestId = 0L;
        _pendingSearchKeyboardSelectionColumn = -1;
        _pendingSearchKeyboardSelectionRowOrdinal = -1;
        _pendingSearchKeyboardSelectionExtend = false;
        _pendingSearchKeyboardSelectionActivate = true;
        _pendingSearchKeyboardSelectionAlignFirstColumnStart = false;
    }

    private bool TryHandleShiftCellSelectionKey(int key)
    {
        if (!IsArrowKey(key) || _reader is null ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0 ||
            _reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader)
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return false;
        }

        int currentColumn = ResolveKeyboardCellSelectionFocusColumn(columnCount);
        if (TryGetOffscreenGridCellFocusOrdinal(out long currentRowOrdinal, requireVisibleRow: true))
        {
            long targetRowOrdinal = currentRowOrdinal;
            int offscreenTargetColumn = currentColumn;
            bool activate = false;
            switch (key)
            {
                case NativeMethods.VK_LEFT:
                    offscreenTargetColumn = Math.Max(1, currentColumn - 1);
                    break;
                case NativeMethods.VK_RIGHT:
                    offscreenTargetColumn = Math.Min(columnCount - 1, currentColumn + 1);
                    break;
                case NativeMethods.VK_UP:
                    targetRowOrdinal = Math.Max(0, currentRowOrdinal - 1);
                    activate = true;
                    break;
                case NativeMethods.VK_DOWN:
                    targetRowOrdinal = currentRowOrdinal + 1;
                    activate = true;
                    break;
                default:
                    return false;
            }

            return QueueSearchKeyboardSelectionAtRowOrdinal(
                targetRowOrdinal,
                offscreenTargetColumn,
                extendSelection: true,
                activate: activate,
                revealNearestEdge: true);
        }

        (int rowDirection, int columnDirection) = key switch
        {
            NativeMethods.VK_UP => (-1, 0),
            NativeMethods.VK_DOWN => (1, 0),
            NativeMethods.VK_LEFT => (0, -1),
            _ => (0, 1)
        };
        if (TryMoveFromOffscreenLogCell(
                rowDirection, Math.Clamp(currentColumn + columnDirection, 1, columnCount - 1), extendSelection: true))
        {
            return true;
        }

        int currentRow = ResolveKeyboardCellSelectionFocusRow();
        int targetRow = currentRow;
        int targetColumn = currentColumn;
        switch (key)
        {
            case NativeMethods.VK_LEFT:
                targetColumn = Math.Max(1, currentColumn - 1);
                break;
            case NativeMethods.VK_RIGHT:
                targetColumn = Math.Min(columnCount - 1, currentColumn + 1);
                break;
            case NativeMethods.VK_UP:
                targetRow = FindAdjacentSelectionRowIndex(currentRow, -1);
                break;
            case NativeMethods.VK_DOWN:
                targetRow = FindAdjacentSelectionRowIndex(currentRow, 1);
                break;
            default:
                return false;
        }

        if (!TryGetCurrentRowSelection(targetRow, out ViewportRowSelectionKey targetRowKey, out _))
        {
            return false;
        }

        if (_cellSelectionAnchorKey is null)
        {
            if (!TryGetCurrentRowSelection(currentRow, out ViewportRowSelectionKey currentRowKey, out _))
            {
                return false;
            }

            _cellSelectionAnchorDataIndex = currentRow;
            _cellSelectionAnchorKey = new GridCellKey(currentRowKey, currentColumn);
        }
        else
        {
            TryFindCurrentRowIndex(_cellSelectionAnchorKey.Value.RowKey, out _cellSelectionAnchorDataIndex);
        }

        if (targetRow == currentRow && key is (NativeMethods.VK_UP or NativeMethods.VK_DOWN))
        {
            return QueueSearchKeyboardSelectionScroll(
                key == NativeMethods.VK_UP ? -1 : 1,
                currentColumn,
                extendSelection: true);
        }

        return ExtendGridCellSelectionTo(targetRow, targetColumn, activate: targetRow != currentRow,
            ensureColumnVisible: !_keepKeyboardHorizontalOffset);
    }

    private bool ExtendGridCellSelectionTo(int targetRow, int targetColumn, bool activate, bool ensureColumnVisible = true)
    {
        if (_reader is null ||
            !_reader.HasContent ||
            _reader.CurrentRows.Count == 0 ||
            _reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader ||
            !TryGetCurrentRowSelection(targetRow, out ViewportRowSelectionKey targetRowKey, out _))
        {
            return false;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return false;
        }

        int currentColumn = ResolveKeyboardCellSelectionFocusColumn(columnCount);
        targetColumn = Math.Clamp(targetColumn, 1, columnCount - 1);
        if (_cellSelectionAnchorKey is null)
        {
            if (_cellSelectionFocusKey is GridCellKey focusKey)
            {
                _cellSelectionAnchorKey = focusKey;
                TryFindCurrentRowIndex(focusKey.RowKey, out _cellSelectionAnchorDataIndex);
            }
            else
            {
                int currentRow = ResolveKeyboardCellSelectionFocusRow();
                if (TryGetCurrentRowSelection(currentRow, out ViewportRowSelectionKey currentRowKey, out _))
                {
                    _cellSelectionAnchorDataIndex = currentRow;
                    _cellSelectionAnchorKey = new GridCellKey(currentRowKey, currentColumn);
                }
                else
                {
                    _cellSelectionAnchorDataIndex = targetRow;
                    _cellSelectionAnchorKey = new GridCellKey(targetRowKey, targetColumn);
                }
            }
        }
        else
        {
            TryFindCurrentRowIndex(_cellSelectionAnchorKey.Value.RowKey, out _cellSelectionAnchorDataIndex);
        }

        var targetKey = new GridCellKey(targetRowKey, targetColumn);
        _cellSelectionFocusDataIndex = targetRow;
        _cellSelectionFocusKey = targetKey;
        List<ViewportRowSelectionRange> nextRanges = new();
        HashSet<ViewportRowSelectionKey> nextExcluded = new();
        HashSet<int> nextColumns = new();
        AddCellAxisRange(nextRanges, nextExcluded, nextColumns, _cellSelectionAnchorKey.Value, targetKey);
        ReplaceCellSelection(selectAllRows: false, nextRanges, nextExcluded, nextColumns);
        if (ensureColumnVisible)
        {
            EnsureGridColumnVisible(targetColumn);
        }

        if (activate)
        {
            ActivateRowAt(targetRow);
        }

        return true;
    }

    private void SetRowSelectionFocus(int rowIndex, ViewportRowSelectionKey? key)
    {
        _selectionFocusDataIndex = rowIndex;
        _selectionFocusKey = key;
        _selectionFocusSegment = key.HasValue && _reader is ITextSelectionViewportReader textReader &&
            rowIndex >= 0 && rowIndex < textReader.CurrentTextSegmentKeys.Count
            ? textReader.CurrentTextSegmentKeys[rowIndex].SegmentIndex
            : 0;
    }

    private int ResolveKeyboardSelectionFocusIndex()
    {
        if (_reader is null || _reader.CurrentRows.Count == 0)
        {
            return 0;
        }

        if (_selectionFocusKey is not null &&
            _selectionFocusDataIndex >= 0 &&
            _selectionFocusDataIndex < _reader.CurrentRows.Count &&
            GetCurrentRowSelectionKey(_selectionFocusDataIndex) == _selectionFocusKey)
        {
            return _selectionFocusDataIndex;
        }

        if (TryFindCurrentRowIndex(_selectionFocusKey, out int currentFocusIndex))
        {
            return currentFocusIndex;
        }

        if (_selectionFocusKey is not null && _reader is ISelectableViewportReader selectableReader)
        {
            IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
            if (keys.Count > 0)
            {
                if (_selectionFocusKey.Value.CompareTo(keys[0]) < 0)
                {
                    return 0;
                }

                if (_selectionFocusKey.Value.CompareTo(keys[keys.Count - 1]) > 0)
                {
                    return keys.Count - 1;
                }
            }
        }

        return _selectionFocusDataIndex >= 0
            ? Math.Clamp(_selectionFocusDataIndex, 0, _reader.CurrentRows.Count - 1)
            : 0;
    }

    private int ResolveKeyboardCellSelectionFocusRow()
    {
        if (_reader is null || _reader.CurrentRows.Count == 0)
        {
            return 0;
        }

        if (_cellSelectionFocusKey is GridCellKey focusKey)
        {
            if (_cellSelectionFocusDataIndex >= 0 &&
                _cellSelectionFocusDataIndex < _reader.CurrentRows.Count &&
                GetCurrentRowSelectionKey(_cellSelectionFocusDataIndex) == focusKey.RowKey)
            {
                return _cellSelectionFocusDataIndex;
            }

            if (TryFindCurrentRowIndex(focusKey.RowKey, out int currentFocusIndex))
            {
                return currentFocusIndex;
            }

            if (_reader is ISelectableViewportReader selectableReader)
            {
                IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
                if (keys.Count > 0)
                {
                    if (focusKey.RowKey.CompareTo(keys[0]) < 0)
                    {
                        return 0;
                    }

                    if (focusKey.RowKey.CompareTo(keys[keys.Count - 1]) > 0)
                    {
                        return keys.Count - 1;
                    }
                }
            }
        }

        return _cellSelectionFocusDataIndex >= 0
            ? Math.Clamp(_cellSelectionFocusDataIndex, 0, _reader.CurrentRows.Count - 1)
            : 0;
    }

    private int ResolveKeyboardCellSelectionFocusColumn(int columnCount)
    {
        int maxColumn = Math.Max(1, columnCount - 1);
        if (_cellSelectionFocusKey is GridCellKey focusKey)
        {
            return Math.Clamp(focusKey.ColumnIndex, 1, maxColumn);
        }

        return 1;
    }

    private int FindAdjacentSelectionRowIndex(int current, int direction)
    {
        if (_reader is not ISelectableViewportReader selectableReader)
        {
            return Math.Clamp(current + direction, 0, Math.Max(0, Math.Min(VisibleDataLineCount, _reader?.CurrentRows.Count ?? 0) - 1));
        }

        IReadOnlyList<ViewportRowSelectionKey> keys = selectableReader.CurrentRowSelectionKeys;
        int visibleRows = Math.Min(keys.Count, VisibleDataLineCount);
        if (visibleRows == 0)
        {
            return 0;
        }

        current = Math.Clamp(current, 0, visibleRows - 1);
        ViewportRowSelectionKey currentKey = keys[current];
        for (int i = current + direction; i >= 0 && i < visibleRows; i += direction)
        {
            if (!keys[i].Equals(currentKey))
            {
                return i;
            }
        }

        return current;
    }

    private void SelectAllRows()
    {
        if (_reader is not ISelectableViewportReader || _reader is null || !_reader.HasContent)
        {
            return;
        }

        ClearTextSelection(invalidate: false);
        _selectionSelectAllRows = true;
        _selectionRanges.Clear();
        _selectionExcludedRows.Clear();
        if (_reader.CurrentRows.Count > 0)
        {
            _selectionAnchorDataIndex = 0;
            _selectionAnchorKey = GetCurrentRowSelectionKey(_selectionAnchorDataIndex);
            int lastIndex = _reader.CurrentRows.Count - 1;
            SetRowSelectionFocus(lastIndex, GetCurrentRowSelectionKey(lastIndex));
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private void SelectAllGridCells()
    {
        if (_reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader ||
            !_reader.HasContent ||
            GetGridColumnCount(columnReader) <= 1)
        {
            return;
        }

        ClearTextSelection(invalidate: false);
        _selectionSelectAllRows = true;
        _selectionRanges.Clear();
        _selectionExcludedRows.Clear();
        _selectionAnchorDataIndex = -1;
        _selectionAnchorKey = null;
        SetRowSelectionFocus(-1, null);
        _cellSelectionColumns.Clear();
        int columnCount = GetGridColumnCount(columnReader);
        for (int column = 1; column < columnCount; column++)
        {
            _cellSelectionColumns.Add(column);
        }

        if (_reader.CurrentRows.Count > 0 && TryGetCurrentRowSelection(0, out ViewportRowSelectionKey rowKey, out _))
        {
            _cellSelectionAnchorDataIndex = 0;
            _cellSelectionFocusDataIndex = _reader.CurrentRows.Count - 1;
            _cellSelectionAnchorKey = new GridCellKey(rowKey, 1);
            ViewportRowSelectionKey focusRowKey = GetCurrentRowSelectionKey(_cellSelectionFocusDataIndex) ?? rowKey;
            _cellSelectionFocusKey = new GridCellKey(focusRowKey, columnCount - 1);
            _rowChosen = false;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private void CopySelectionToClipboard(bool includeHeaders, ViewportCopyRequest copy)
    {
        if (!ReferenceEquals(s_pendingCopy, copy) || TryCopyTextSelectionToClipboard(includeHeaders, copy) ||
            !ReferenceEquals(s_pendingCopy, copy))
        {
            return;
        }

        if (IsCellSelectionMode)
        {
            CopyCellSelectionToClipboard(includeHeaders, copy);
            return;
        }

        if (_reader is not ISelectableViewportReader selectableReader || !HasSelection)
        {
            return;
        }

        ViewportRowSelectionKey[] excluded = new ViewportRowSelectionKey[_selectionExcludedRows.Count];
        _selectionExcludedRows.CopyTo(excluded);
        IReadOnlyList<ViewportSelectedRow> selected;
        try
        {
            selected = selectableReader.ReadSelectedRows(_selectionSelectAllRows, _selectionRanges, excluded);
        }
        catch (FilteredLineStaleException)
        {
            _onStale?.Invoke(this);
            return;
        }

        if (selected.Count == 0)
        {
            return;
        }

        StringBuilder clipboard = new();
        for (int i = 0; i < selected.Count; i++)
        {
            if (i > 0)
            {
                clipboard.Append("\r\n");
            }

            clipboard.Append(NormalizeClipboardCell(selected[i].Text));
        }

        SetClipboardText(clipboard.ToString(), copy);
    }

    private bool TryCopyTextSelectionToClipboard(bool includeHeaders, ViewportCopyRequest copy) =>
        TryGetTextSelectionForClipboard(includeHeaders, out string text) && SetClipboardText(text, copy);

    internal bool TryGetTextSelectionForClipboard(bool includeHeaders, out string text)
    {
        text = string.Empty;
        if (!HasTextSelectionRange)
        {
            return false;
        }

        string sourceText;
        if (_textSelectionContext is ViewportTextSelectionContext context)
        {
            sourceText = context.Text;
        }
        else if (_textSelectionCell is { } cell)
        {
            sourceText = cell.Text;
        }
        else
        {
            if (_textSelectionColumnIndex > 0 ||
                _textSelectionRowKey is null ||
                !TryFindCurrentRowIndex(_textSelectionRowKey, out int rowIndex) ||
                _reader is null ||
                rowIndex < 0 ||
                rowIndex >= _reader.CurrentRows.Count)
            {
                return false;
            }

            sourceText = _reader.CurrentRows[rowIndex];
        }

        int start = Math.Clamp(Math.Min(_textSelectionAnchorChar, _textSelectionFocusChar), 0, sourceText.Length);
        int end = Math.Clamp(Math.Max(_textSelectionAnchorChar, _textSelectionFocusChar), 0, sourceText.Length);
        if (end <= start)
        {
            return false;
        }

        text = AddTextSelectionHeader(NormalizeClipboardCell(sourceText.Substring(start, end - start)), includeHeaders);
        return true;
    }

    private void CopyCellSelectionToClipboard(bool includeHeaders, ViewportCopyRequest copy)
    {
        if (_reader is not IColumnViewportReader columnReader ||
            _reader is not ISelectableViewportReader selectableReader ||
            (!_selectionSelectAllRows && _selectionRanges.Count == 0) ||
            _cellSelectionColumns.Count == 0)
        {
            return;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (columnCount <= 1)
        {
            return;
        }

        List<int> selectedColumns = new();
        foreach (int column in _cellSelectionColumns)
        {
            if (column > 0 && column < columnCount)
            {
                selectedColumns.Add(column);
            }
        }

        if (selectedColumns.Count == 0)
        {
            return;
        }

        selectedColumns.Sort();
        ViewportRowSelectionKey[] excluded = new ViewportRowSelectionKey[_selectionExcludedRows.Count];
        _selectionExcludedRows.CopyTo(excluded);
        IReadOnlyList<ViewportSelectedRow> selected;
        try
        {
            selected = selectableReader.ReadSelectedRows(_selectionSelectAllRows, _selectionRanges, excluded, selectedColumns);
        }
        catch (FilteredLineStaleException)
        {
            _onStale?.Invoke(this);
            return;
        }

        bool[] includedColumns = new bool[selectedColumns.Count];
        List<int> includedRows = new(selected.Count);
        for (int rowIndex = 0; rowIndex < selected.Count; rowIndex++)
        {
            ViewportSelectedRow row = selected[rowIndex];
            bool rowHasValue = false;
            for (int i = 0; i < selectedColumns.Count; i++)
            {
                string value = GetClipboardCellValue(row, selectedColumns, i);
                if (value.Length > 0)
                {
                    rowHasValue = true;
                    includedColumns[i] = true;
                }
            }

            if (rowHasValue)
            {
                includedRows.Add(rowIndex);
            }
        }

        if (includedRows.Count == 0)
        {
            return;
        }

        bool oneLinePerRow = includedColumns.Count(included => included) > 1;
        StringBuilder clipboard = new();
        if (includeHeaders)
        {
            List<int> headerColumns = new(selectedColumns.Count);
            for (int i = 0; i < selectedColumns.Count; i++)
            {
                if (includedColumns[i])
                {
                    headerColumns.Add(selectedColumns[i]);
                }
            }

            clipboard.Append(FormatClipboardHeader(columnReader.ColumnHeaders, headerColumns));
            clipboard.Append("\r\n");
        }

        for (int row = 0; row < includedRows.Count; row++)
        {
            if (row > 0)
            {
                clipboard.Append("\r\n");
            }

            ViewportSelectedRow selectedRow = selected[includedRows[row]];
            bool firstColumn = true;
            for (int column = 0; column < selectedColumns.Count; column++)
            {
                if (!includedColumns[column])
                {
                    continue;
                }

                if (!firstColumn)
                {
                    clipboard.Append('\t');
                }

                string value = NormalizeClipboardCell(GetClipboardCellValue(selectedRow, selectedColumns, column));
                clipboard.Append(oneLinePerRow ? value.Replace('\r', ' ').Replace('\n', ' ') : value);
                firstColumn = false;
            }
        }

        SetClipboardText(clipboard.ToString(), copy);
    }

    private string AddTextSelectionHeader(string text, bool includeHeaders)
    {
        if (!includeHeaders)
        {
            return text;
        }

        string? header = _textSelectionCell?.Header;
        if (header is null && _reader is IColumnViewportReader columns &&
            _textSelectionColumnIndex >= 0 && _textSelectionColumnIndex < columns.ColumnHeaders.Count)
        {
            header = columns.ColumnHeaders[_textSelectionColumnIndex];
        }

        return header is null ? text : NormalizeClipboardCell(header) + "\r\n" + text;
    }

    internal static string FormatClipboardHeader(
        IReadOnlyList<string> headers,
        IReadOnlyList<int>? columnIndices = null)
    {
        StringBuilder result = new();
        if (columnIndices is null)
        {
            for (int i = 0; i < headers.Count; i++)
            {
                AppendClipboardHeaderCell(result, headers[i], appendSeparator: i > 0);
            }

            return result.ToString();
        }

        bool hasHeader = false;
        for (int i = 0; i < columnIndices.Count; i++)
        {
            int column = columnIndices[i];
            if (column >= 0 && column < headers.Count)
            {
                AppendClipboardHeaderCell(result, headers[column], appendSeparator: hasHeader);
                hasHeader = true;
            }
        }

        return result.ToString();
    }

    private static void AppendClipboardHeaderCell(
        StringBuilder target,
        string value,
        bool appendSeparator)
    {
        if (appendSeparator)
        {
            target.Append('\t');
        }

        target.Append(NormalizeClipboardCell(value));
    }

    private bool IsGridCellSelectedForClipboard(ViewportRowSelectionKey rowKey, int columnIndex)
    {
        if (columnIndex <= 0)
        {
            return false;
        }

        return IsGridCellSelected(new GridCellKey(rowKey, columnIndex));
    }

    private string GetClipboardCellValue(ViewportSelectedRow row, List<int> columns, int index)
    {
        if (!IsGridCellSelectedForClipboard(row.Key, columns[index]))
        {
            return string.Empty;
        }

        return row.Cells is not null
            ? row.Cells[index]
            : columns[index] == 1 ? row.Text : string.Empty;
    }

    private static string NormalizeClipboardCell(string value) =>
        value.Replace('\t', ' ');

    private bool SetClipboardText(string text, ViewportCopyRequest copy)
    {
        if (!ReferenceEquals(s_pendingCopy, copy) || text.Length == 0 ||
            !(_clipboardWriter is not null
                ? _clipboardWriter(text, copy.ClipboardSequence)
                : ClipboardText.TrySetText(_hwnd, text, copy.ClipboardSequence)))
        {
            return false;
        }

        CompleteCopy(copy, text);
        return true;
    }

    private void CompleteCopy(ViewportCopyRequest copy, string? text = null)
    {
        if (ReferenceEquals(s_pendingCopy, copy))
        {
            s_pendingCopy = null;
        }

        if (ReferenceEquals(_pendingCopy, copy))
        {
            _pendingCopy = null;
        }

        copy.Complete(text);
    }

    private static bool IsControlKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_CONTROL) & unchecked((short)0x8000)) != 0;

    private static bool IsShiftKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_SHIFT) & unchecked((short)0x8000)) != 0;

    private static bool IsAltKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_MENU) & unchecked((short)0x8000)) != 0;

    private static bool IsArrowKey(int key) =>
        key is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT or NativeMethods.VK_UP or NativeMethods.VK_DOWN;

    private static bool IsPageKey(int key) => key is NativeMethods.VK_PRIOR or NativeMethods.VK_NEXT;

    private void OnPaint()
    {
        NativeMethods.PAINTSTRUCT ps;
        IntPtr hdc = NativeMethods.BeginPaint(_hwnd, out ps);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.RECT clientRect;
        NativeMethods.GetClientRect(_hwnd, out clientRect);
        int width = GetRectWidth(clientRect);
        int height = GetRectHeight(clientRect);
        int visibleNonEmptyLines = width > 0 && height > 0
            ? PaintBuffered(hdc, clientRect, width, height)
            : PaintViewportToDc(hdc, clientRect);
        NativeMethods.EndPaint(_hwnd, ref ps);

        bool useful = _reader is not null && (!_reader.HasContent || visibleNonEmptyLines > 0);
        if (useful && !_usefulPaintNotified && _onUsefulPaint is not null)
        {
            NativeMethods.DwmFlush();
            _onUsefulPaint(this);
            _usefulPaintNotified = true;
        }
    }

    private int PaintBuffered(IntPtr targetDc, NativeMethods.RECT clientRect, int width, int height)
    {
        IntPtr memoryDc = NativeMethods.CreateCompatibleDC(targetDc);
        if (memoryDc == IntPtr.Zero)
        {
            return PaintViewportToDc(targetDc, clientRect);
        }

        IntPtr bitmap = IntPtr.Zero;
        IntPtr previousBitmap = IntPtr.Zero;
        try
        {
            bitmap = NativeMethods.CreateCompatibleBitmap(targetDc, width, height);
            if (bitmap == IntPtr.Zero)
            {
                return PaintViewportToDc(targetDc, clientRect);
            }

            previousBitmap = NativeMethods.SelectObject(memoryDc, bitmap);
            int visibleNonEmptyLines = PaintViewportToDc(memoryDc, clientRect);
            NativeMethods.BitBlt(targetDc, 0, 0, width, height, memoryDc, 0, 0, NativeMethods.SRCCOPY);
            return visibleNonEmptyLines;
        }
        finally
        {
            if (previousBitmap != IntPtr.Zero)
            {
                NativeMethods.SelectObject(memoryDc, previousBitmap);
            }

            if (bitmap != IntPtr.Zero)
            {
                NativeMethods.DeleteObject(bitmap);
            }

            NativeMethods.DeleteDC(memoryDc);
        }
    }

    private int PaintViewportToDc(IntPtr hdc, NativeMethods.RECT clientRect)
    {
        IntPtr oldFont = NativeMethods.SelectObject(hdc, _font);
        try
        {
            NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
            NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
            NativeMethods.FillRect(hdc, ref clientRect, AppTheme.BackgroundBrush);
            int visibleNonEmptyLines = PaintContent(hdc);
            if (_hasFocus && AppTheme.IsKeyboardFocusVisible(_hwnd))
            {
                NativeMethods.FrameRect(hdc, ref clientRect, AppTheme.FocusBrush);
            }

            return visibleNonEmptyLines;
        }
        finally
        {
            NativeMethods.SelectObject(hdc, oldFont);
        }
    }

    private int PaintContent(IntPtr hdc)
    {
        int x = 0;
        int y = 0;
        int visibleNonEmptyLines = 0;

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        if (_reader is null)
        {
            if (!string.IsNullOrEmpty(_statusText))
            {
                NativeMethods.TextOutW(hdc, x, y, _statusText, _statusText.Length);
            }
            else
            {
                PaintEmptyTrailingArea(hdc, clientRect, top: 0);
            }

            return visibleNonEmptyLines;
        }

        if (_reader is IColumnViewportReader columnReader)
        {
            return PaintColumnContent(hdc, columnReader);
        }

        if (!_reader.HasContent)
        {
            PaintEmptyTrailingArea(hdc, clientRect, top: 0);
            return visibleNonEmptyLines;
        }

        IReadOnlyList<string> rows = _reader.CurrentRows;
        List<NativeMethods.RECT>? textSelectionIndicatorRects = null;
        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            string row = rows[rowIndex];
            string displayRow = NormalizeDisplayText(row);
            bool selected = IsDataRowSelected(rowIndex);
            HighlightStyle? highlight = !selected && TryGetHighlightStyle(rowIndex, displayRow, out HighlightStyle matchedStyle)
                ? matchedStyle
                : null;
            NativeMethods.RECT rowRect = new()
            {
                left = 0,
                top = y,
                right = clientRect.right,
                bottom = Math.Min(y + _lineHeight, clientRect.bottom)
            };
            if (selected)
            {
                if (_hasFocus)
                {
                    NativeMethods.FillRect(hdc, ref rowRect, AppTheme.SelectionBrush);
                    NativeMethods.SetTextColor(hdc, AppTheme.SelectionTextColor);
                }
                else
                {
                    NativeMethods.FillRect(hdc, ref rowRect, GetInactiveSelectionBrush());
                    NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
                }
            }
            else if (highlight is HighlightStyle style)
            {
                NativeMethods.FillRect(hdc, ref rowRect, GetHighlightBrush(style.BackgroundColor));
                NativeMethods.SetTextColor(hdc, style.ForegroundColor);
            }
            else
            {
                NativeMethods.FillRect(hdc, ref rowRect, AppTheme.DataRowBrush);
                NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
            }

            string visibleText = SliceVisibleText(displayRow);
            if (visibleText.Length > 0)
            {
                IntPtr rowFont = GetHighlightFont(highlight, selected);
                IntPtr previousFont = rowFont != _font
                    ? NativeMethods.SelectObject(hdc, rowFont)
                    : IntPtr.Zero;
                NativeMethods.TextOutW(hdc, x, y, visibleText, visibleText.Length);
                if (previousFont != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(hdc, previousFont);
                }

                visibleNonEmptyLines++;
            }

            PaintTextSelection(hdc, rowIndex, displayRow, y, clientRect, ref textSelectionIndicatorRects);

            y += _lineHeight;
            if (y >= clientRect.bottom)
            {
                break;
            }
        }

        PaintTextSelectionIndicatorBlocks(hdc, textSelectionIndicatorRects);
        PaintEmptyTrailingArea(hdc, clientRect, y);
        return visibleNonEmptyLines;
    }

    private int PaintColumnContent(IntPtr hdc, IColumnViewportReader reader)
    {
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        IReadOnlyList<string> headers = GetGridHeaders(reader);
        int[] widths = CalculateColumnWidths(reader);

        List<NativeMethods.RECT>? textSelectionIndicatorRects = null;
        PaintGridRow(hdc, clientRect, headers, widths, y: 0, isHeader: true, isRowSelected: false, dataRowIndex: -1, highlight: null, textSelectionIndicatorRects: ref textSelectionIndicatorRects);

        int y = _lineHeight;
        int visibleNonEmptyLines = 0;
        int dataRowIndex = 0;
        IReadOnlyList<string> displayRows = reader.CurrentRows;
        if (reader.ColumnHeaders.Count > 0)
        {
            foreach (IReadOnlyList<string> row in reader.CurrentCells)
            {
                HighlightStyle? highlight = TryGetGridRowHighlight(displayRows, dataRowIndex);
                PaintGridRow(hdc, clientRect, row, widths, y, isHeader: false, IsDataRowSelected(dataRowIndex), dataRowIndex, highlight, textSelectionIndicatorRects: ref textSelectionIndicatorRects);
                visibleNonEmptyLines++;
                dataRowIndex++;

                y += _lineHeight;
                if (y >= clientRect.bottom)
                {
                    break;
                }
            }
        }
        else
        {
            foreach (string row in displayRows)
            {
                HighlightStyle? highlight = TryGetHighlightStyle(dataRowIndex, NormalizeDisplayText(row), out HighlightStyle matchedStyle)
                    ? matchedStyle
                    : null;
                PaintGridRow(hdc, clientRect, new[] { row }, widths, y, isHeader: false, IsDataRowSelected(dataRowIndex), dataRowIndex, highlight, textSelectionIndicatorRects: ref textSelectionIndicatorRects);
                visibleNonEmptyLines++;
                dataRowIndex++;

                y += _lineHeight;
                if (y >= clientRect.bottom)
                {
                    break;
                }
            }
        }

        PaintTextSelectionIndicatorBlocks(hdc, textSelectionIndicatorRects);
        PaintEmptyTrailingArea(hdc, clientRect, y);
        return visibleNonEmptyLines;
    }

    private void PaintEmptyTrailingArea(IntPtr hdc, NativeMethods.RECT clientRect, int top)
    {
        if (top >= clientRect.bottom)
        {
            return;
        }

        NativeMethods.RECT trailingRect = clientRect;
        trailingRect.top = Math.Max(clientRect.top, top);
        PaintEmptyArea(hdc, trailingRect);
    }

    private void PaintEmptyArea(IntPtr hdc, NativeMethods.RECT rect)
    {
        if (rect.right <= rect.left || rect.bottom <= rect.top)
        {
            return;
        }

        NativeMethods.FillRect(hdc, ref rect, AppTheme.TrailingAreaBrush);
    }

    private void PaintGridRow(IntPtr hdc, NativeMethods.RECT clientRect, IReadOnlyList<string> cells, IReadOnlyList<int> widths, int y, bool isHeader, bool isRowSelected, int dataRowIndex, HighlightStyle? highlight, ref List<NativeMethods.RECT>? textSelectionIndicatorRects)
    {
        if (widths.Count == 0)
        {
            return;
        }

        int firstWidthChars = Math.Max(1, widths[0]);
        NativeMethods.RECT firstCellRect = new()
        {
            left = 0,
            top = y,
            right = firstWidthChars * _charWidth,
            bottom = y + _lineHeight
        };

        if (Intersects(firstCellRect, clientRect))
        {
            string value = cells.Count > 0 ? cells[0] : string.Empty;
            bool isFirstCellSelected = isHeader
                ? IsAllGridCellsSelected()
                : isRowSelected || IsSearchRowAxisSelected(dataRowIndex);
            PaintGridCell(hdc, firstCellRect, Intersect(firstCellRect, clientRect), value, firstWidthChars, isHeader: true, isSelected: isFirstCellSelected, highlight);
        }

        NativeMethods.RECT scrollRect = clientRect;
        scrollRect.left = Math.Max(scrollRect.left, firstCellRect.right);
        int startChars = 0;
        for (int i = 1; i < widths.Count; i++)
        {
            int widthChars = Math.Max(1, widths[i]);
            NativeMethods.RECT cellRect = new()
            {
                left = firstCellRect.right + ((startChars - _xOffsetChars) * _charWidth),
                top = y,
                right = firstCellRect.right + ((startChars + widthChars - _xOffsetChars) * _charWidth),
                bottom = y + _lineHeight
            };

            if (Intersects(cellRect, scrollRect))
            {
                string value = i < cells.Count ? cells[i] : string.Empty;
                bool isCellSelected = isRowSelected ||
                    (isHeader ? IsSearchColumnAxisSelected(i) : IsGridCellSelected(dataRowIndex, i));
                PaintGridCell(hdc, cellRect, Intersect(cellRect, scrollRect), value, widthChars, isHeader, isCellSelected, highlight);
                if (!isHeader)
                {
                    PaintGridTextSelection(hdc, dataRowIndex, i, value, cellRect, Intersect(cellRect, scrollRect), widthChars, ref textSelectionIndicatorRects);
                }
            }

            startChars += widthChars;
        }

        int rowRight = firstCellRect.right + ((startChars - _xOffsetChars) * _charWidth);
        int emptyLeft = Math.Max(scrollRect.left, rowRight);
        if (emptyLeft < clientRect.right)
        {
            NativeMethods.RECT emptyRightRect = new()
            {
                left = emptyLeft,
                top = y,
                right = clientRect.right,
                bottom = Math.Min(y + _lineHeight, clientRect.bottom)
            };
            PaintEmptyArea(hdc, emptyRightRect);
        }
    }

    private void PaintGridCell(IntPtr hdc, NativeMethods.RECT cellRect, NativeMethods.RECT visibleRect, string text, int widthChars, bool isHeader, bool isSelected, HighlightStyle? highlight)
    {
        if (visibleRect.right <= visibleRect.left || visibleRect.bottom <= visibleRect.top)
        {
            return;
        }

        IntPtr backgroundBrush = isSelected
            ? (_hasFocus ? AppTheme.SelectionBrush : GetInactiveSelectionBrush())
            : highlight is HighlightStyle style
                ? GetHighlightBrush(style.BackgroundColor)
                : isHeader
                    ? AppTheme.HeaderBrush
                    : AppTheme.DataRowBrush;
        NativeMethods.FillRect(hdc, ref visibleRect, backgroundBrush);
        int textColor = isSelected && _hasFocus
            ? AppTheme.SelectionTextColor
            : !isSelected && highlight is HighlightStyle highlightedStyle
                ? highlightedStyle.ForegroundColor
                : AppTheme.TextColor;
        NativeMethods.SetTextColor(hdc, textColor);

        NativeMethods.RECT textRect = cellRect;
        textRect.left += GridCellPaddingPx;
        textRect.right -= GridCellPaddingPx;
        if (textRect.right > textRect.left)
        {
            int textCapacityChars = GetGridTextCapacityChars(widthChars);
            string visibleText = FitGridCellText(text, textCapacityChars);
            if (visibleText.Length > 0)
            {
                IntPtr textFont = GetHighlightFont(highlight, isSelected);
                IntPtr previousFont = textFont != _font
                    ? NativeMethods.SelectObject(hdc, textFont)
                    : IntPtr.Zero;
                int savedDc = NativeMethods.SaveDC(hdc);
                if (savedDc != 0)
                {
                    NativeMethods.IntersectClipRect(hdc, visibleRect.left, visibleRect.top, visibleRect.right, visibleRect.bottom);
                }

                NativeMethods.DrawTextW(
                    hdc,
                    visibleText,
                    visibleText.Length,
                    ref textRect,
                    NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_NOPREFIX);

                if (savedDc != 0)
                {
                    NativeMethods.RestoreDC(hdc, savedDc);
                }

                if (previousFont != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(hdc, previousFont);
                }
            }
        }

        NativeMethods.FrameRect(hdc, ref visibleRect, AppTheme.GridLineBrush);
        PaintGridDividers(hdc, visibleRect);
    }

    private void PaintGridDividers(IntPtr hdc, NativeMethods.RECT visibleRect)
    {
        if (visibleRect.right - visibleRect.left > GridDividerThicknessPx)
        {
            NativeMethods.RECT rightDivider = visibleRect;
            rightDivider.left = Math.Max(rightDivider.left, rightDivider.right - GridDividerThicknessPx);
            NativeMethods.FillRect(hdc, ref rightDivider, AppTheme.GridLineBrush);
        }

        if (visibleRect.bottom - visibleRect.top > 1)
        {
            NativeMethods.RECT bottomDivider = visibleRect;
            bottomDivider.top = Math.Max(bottomDivider.top, bottomDivider.bottom - 1);
            NativeMethods.FillRect(hdc, ref bottomDivider, AppTheme.GridLineBrush);
        }
    }

    private int GetGridTextCapacityChars(int widthChars)
    {
        int availableWidthPx = (Math.Max(1, widthChars) * _charWidth) - (GridCellPaddingPx * 2);
        return Math.Max(0, availableWidthPx / _charWidth);
    }

    private static string FitGridCellText(string value, int widthChars)
    {
        value = NormalizeDisplayText(value);
        widthChars = Math.Max(0, widthChars);
        if (widthChars == 0 || value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Length <= widthChars)
        {
            return value;
        }

        if (widthChars == 1)
        {
            return ">";
        }

        return value.Substring(0, widthChars - 1) + ">";
    }

    internal static string NormalizeDisplayText(string value)
    {
        int firstProblemIndex = -1;
        for (int i = 0; i < value.Length; i++)
        {
            if (NeedsDisplayReplacement(value, i))
            {
                firstProblemIndex = i;
                break;
            }
        }

        if (firstProblemIndex < 0)
        {
            return value;
        }

        char[] normalized = value.ToCharArray();
        for (int i = firstProblemIndex; i < normalized.Length; i++)
        {
            char current = normalized[i];
            if (current == '\t')
            {
                normalized[i] = ' ';
            }
            else if (current == '\uFFFD' || IsIsolatedSurrogate(normalized, i) || char.IsControl(current))
            {
                normalized[i] = '□';
            }
        }

        return new string(normalized);
    }

    private static bool NeedsDisplayReplacement(string value, int index)
    {
        char current = value[index];
        return current == '\t' ||
            current == '\uFFFD' ||
            char.IsControl(current) ||
            IsIsolatedSurrogate(value, index);
    }

    private static bool IsIsolatedSurrogate(ReadOnlySpan<char> value, int index)
    {
        char current = value[index];
        if (char.IsHighSurrogate(current))
        {
            return index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]);
        }

        if (char.IsLowSurrogate(current))
        {
            return index == 0 || !char.IsHighSurrogate(value[index - 1]);
        }

        return false;
    }

    private static bool Intersects(NativeMethods.RECT a, NativeMethods.RECT b)
    {
        return a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
    }

    private static NativeMethods.RECT Intersect(NativeMethods.RECT a, NativeMethods.RECT b)
    {
        return new NativeMethods.RECT
        {
            left = Math.Max(a.left, b.left),
            top = Math.Max(a.top, b.top),
            right = Math.Min(a.right, b.right),
            bottom = Math.Min(a.bottom, b.bottom)
        };
    }

    private int[] CalculateColumnWidths(IColumnViewportReader reader)
    {
        int[] widths = CalculateDefaultColumnWidths(reader);
        if (_manualColumnWidths is null || _manualColumnWidths.Length != widths.Length)
        {
            return widths;
        }

        for (int i = 0; i < widths.Length; i++)
        {
            if (_manualColumnWidths[i] > 0)
            {
                widths[i] = i == 0 && widths.Length > 1
                    ? Math.Max(widths[i], _manualColumnWidths[i])
                    : Math.Max(GetMinimumColumnWidth(reader, i), _manualColumnWidths[i]);
            }
        }

        return widths;
    }

    private int[] CalculateDefaultColumnWidths(IColumnViewportReader reader)
    {
        int columnCount = GetGridColumnCount(reader);
        int[] widths = new int[columnCount];
        for (int i = 0; i < columnCount; i++)
        {
            int defaultWidthPx = columnCount == 1 || i == reader.TextColumnIndex
                ? DefaultTextColumnWidthPx
                : DefaultGroupColumnWidthPx;
            widths[i] = i == 0 && columnCount > 1
                ? GetDefaultLineNumberColumnWidthChars(reader)
                : Math.Max(GetMinimumColumnWidth(reader, i), PixelsToColumnWidthChars(defaultWidthPx));
        }

        return widths;
    }

    private int GetDefaultLineNumberColumnWidthChars(IColumnViewportReader reader)
    {
        int maxLength = GetGridHeaders(reader)[0].Length;
        foreach (IReadOnlyList<string> row in reader.CurrentCells)
        {
            if (row.Count > 0)
            {
                maxLength = Math.Max(maxLength, row[0].Length);
            }
        }

        return Math.Max(GetMinimumColumnWidth(reader, 0), GetGridColumnWidthCharsForTextLength(maxLength));
    }

    private int[] CalculateAutoColumnWidths(IColumnViewportReader reader)
    {
        IReadOnlyList<string> headers = GetGridHeaders(reader);
        int columnCount = headers.Count;
        int[] widths = new int[columnCount];
        for (int i = 0; i < columnCount; i++)
        {
            widths[i] = NormalizeDisplayText(headers[i]).Length;
        }

        if (reader.ColumnHeaders.Count > 0)
        {
            foreach (IReadOnlyList<string> row in reader.CurrentCells)
            {
                int count = Math.Min(columnCount, row.Count);
                for (int i = 0; i < count; i++)
                {
                    widths[i] = Math.Max(widths[i], NormalizeDisplayText(row[i]).Length);
                }
            }
        }
        else
        {
            foreach (string row in reader.CurrentRows)
            {
                widths[0] = Math.Max(widths[0], NormalizeDisplayText(row).Length);
            }
        }

        for (int i = 0; i < widths.Length; i++)
        {
            widths[i] = GetGridColumnWidthCharsForTextLength(widths[i]);
        }

        return widths;
    }

    private static int GetMinimumColumnWidth(IColumnViewportReader reader, int columnIndex)
    {
        IReadOnlyList<string> headers = GetGridHeaders(reader);
        int contentMin = columnIndex == 0 || columnIndex == reader.TextColumnIndex ? headers[columnIndex].Length : 1;

        return Math.Max(1, contentMin);
    }

    internal int GetGridColumnWidthCharsForTextLength(int textLength)
    {
        int requiredWidthPx = (Math.Max(0, textLength) * _charWidth) + (GridCellPaddingPx * 2);
        return PixelsToColumnWidthChars(requiredWidthPx);
    }

    private int PixelsToColumnWidthChars(int pixels)
    {
        return Math.Max(1, (int)Math.Ceiling(pixels / (double)_charWidth));
    }

    private static IReadOnlyList<string> GetGridHeaders(IColumnViewportReader reader)
    {
        return reader.ColumnHeaders.Count > 0 ? reader.ColumnHeaders : s_textOnlyGridHeaders;
    }

    private static int GetGridColumnCount(IColumnViewportReader reader)
    {
        return Math.Max(1, reader.ColumnHeaders.Count);
    }

    private void ScrollByLines(int deltaLines, bool preserveTextSelection = false, bool fromKeyboard = false)
    {
        if (_reader is null)
        {
            return;
        }

        if (!fromKeyboard)
        {
            RecordDirectInteraction();
        }

        if (deltaLines < 0)
        {
            SuspendTailFollow();
        }

        QueueViewportRequest(
            ViewportRequestKind.ScrollByLines,
            deltaLines,
            visibleLines: VisibleDataLineCount,
            preserveTextSelection: preserveTextSelection,
            fromKeyboard: fromKeyboard);
    }

    private void Scroll(int command, double trackPercentage, bool preserveTextSelection = false, bool fromKeyboard = false)
    {
        if (_reader is null)
        {
            return;
        }

        ViewportRequestKind kind;
        int deltaLines = 0;
        int visible = VisibleDataLineCount;
        switch (command)
        {
            case NativeMethods.SB_LINEUP:
                SuspendTailFollow();
                kind = ViewportRequestKind.ScrollByLines;
                deltaLines = -1;
                break;
            case NativeMethods.SB_LINEDOWN:
                kind = ViewportRequestKind.ScrollByLines;
                deltaLines = 1;
                break;
            case NativeMethods.SB_PAGEUP:
                SuspendTailFollow();
                kind = ViewportRequestKind.ScrollByLines;
                deltaLines = -visible;
                break;
            case NativeMethods.SB_PAGEDOWN:
                kind = ViewportRequestKind.ScrollByLines;
                deltaLines = visible;
                break;
            case NativeMethods.SB_TOP:
                SuspendTailFollow();
                kind = ViewportRequestKind.JumpHome;
                break;
            case NativeMethods.SB_BOTTOM:
                _tailFollowSuspended = false;
                kind = ViewportRequestKind.JumpEnd;
                break;
            case NativeMethods.SB_THUMBPOSITION:
            case NativeMethods.SB_THUMBTRACK:
                if (trackPercentage < 100d)
                {
                    SuspendTailFollow();
                }
                else
                {
                    _tailFollowSuspended = false;
                }

                kind = ViewportRequestKind.LoadAtPercentage;
                break;
            default:
                return;
        }

        if (!fromKeyboard)
        {
            RecordDirectInteraction();
        }

        QueueViewportRequest(kind, deltaLines, requestedPercentage: trackPercentage, visibleLines: visible,
            preserveTextSelection: preserveTextSelection, fromKeyboard: fromKeyboard);
    }

    private void ScrollHorizontally(int requestedOffset, bool preserveTextSelection = false)
    {
        int previousOffset = _xOffsetChars;
        SetHorizontalOffset(requestedOffset, preserveTextSelection);
        if (previousOffset != _xOffsetChars)
        {
            RecordDirectInteraction();
            if (_keyboardViewportRequestId != 0)
            {
                _keepKeyboardHorizontalOffset = true;
            }
        }
    }

    private void SetHorizontalOffset(int requestedOffset, bool preserveTextSelection = false)
    {
        int maxOffset = Math.Max(0, GetContentWidthChars() - GetHorizontalVisibleColumnCount());
        int nextOffset = Math.Clamp(requestedOffset, 0, maxOffset);
        if (nextOffset == _xOffsetChars)
        {
            return;
        }

        if (!preserveTextSelection)
        {
            ClearTextSelection(invalidate: false);
        }
        _xOffsetChars = nextOffset;
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private int HitTestColumnResize(int x, int y)
    {
        if (y < 0 || y >= _lineHeight || _reader is not IColumnViewportReader columnReader)
        {
            return -1;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        if (widths.Length == 0)
        {
            return -1;
        }

        int fixedWidthPx = Math.Max(1, widths[0]) * _charWidth;
        if (Math.Abs(x - fixedWidthPx) <= ColumnResizeHitSlopPx)
        {
            return 0;
        }

        int boundaryChars = 0;
        for (int i = 1; i < widths.Length; i++)
        {
            boundaryChars += widths[i];
            int boundaryX = fixedWidthPx + ((boundaryChars - _xOffsetChars) * _charWidth);
            if (Math.Abs(x - boundaryX) <= ColumnResizeHitSlopPx)
            {
                return i;
            }
        }

        return -1;
    }

    private void BeginColumnResize(int columnIndex, int x)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        if (columnIndex < 0 || columnIndex >= widths.Length)
        {
            return;
        }

        _isColumnResizing = true;
        _resizingColumnIndex = columnIndex;
        _hoverResizeColumnIndex = columnIndex;
        _resizeStartX = x;
        _resizeStartWidth = widths[columnIndex];
        NativeMethods.SetCapture(_hwnd);
        SetResizeCursor();
    }

    private void UpdateColumnResize(int x)
    {
        if (!_isColumnResizing || _reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        int columnCount = GetGridColumnCount(columnReader);
        if (_resizingColumnIndex < 0 || _resizingColumnIndex >= columnCount)
        {
            return;
        }

        int deltaChars = (int)Math.Round((x - _resizeStartX) / (double)_charWidth);
        int nextWidth = Math.Max(GetMinimumColumnWidth(columnReader, _resizingColumnIndex), _resizeStartWidth + deltaChars);
        int[] manualWidths = EnsureManualColumnWidths(columnCount);
        if (manualWidths[_resizingColumnIndex] == nextWidth)
        {
            return;
        }

        manualWidths[_resizingColumnIndex] = nextWidth;
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private void EndColumnResize()
    {
        _isColumnResizing = false;
        _resizingColumnIndex = -1;
        _resizeStartX = 0;
        _resizeStartWidth = 0;
        NativeMethods.ReleaseCapture();
    }

    private void AutoFitColumn(int columnIndex)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return;
        }

        int[] autoWidths = CalculateAutoColumnWidths(columnReader);
        if (columnIndex < 0 || columnIndex >= autoWidths.Length)
        {
            return;
        }

        int[] manualWidths = EnsureManualColumnWidths(autoWidths.Length);
        manualWidths[columnIndex] = Math.Max(GetMinimumColumnWidth(columnReader, columnIndex), autoWidths[columnIndex]);
        UpdateScrollBar();
        NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
    }

    private int[] EnsureManualColumnWidths(int columnCount)
    {
        if (_manualColumnWidths is null || _manualColumnWidths.Length != columnCount)
        {
            _manualColumnWidths = new int[columnCount];
        }

        return _manualColumnWidths;
    }

    private void ResetColumnResizeState(bool clearManualWidths)
    {
        if (_isColumnResizing)
        {
            NativeMethods.ReleaseCapture();
        }

        _isColumnResizing = false;
        _hoverResizeColumnIndex = -1;
        _resizingColumnIndex = -1;
        _resizeStartX = 0;
        _resizeStartWidth = 0;
        if (clearManualWidths)
        {
            _manualColumnWidths = null;
        }
    }

    private bool CanPreserveColumnState(IViewportReader reader, bool preserveColumnWidths)
    {
        if (!preserveColumnWidths || reader is not IColumnViewportReader nextColumnReader)
        {
            return false;
        }

        int nextColumnCount = GetGridColumnCount(nextColumnReader);
        if (_reader is IColumnViewportReader currentColumnReader &&
            GetGridColumnCount(currentColumnReader) != nextColumnCount)
        {
            return false;
        }

        if (_manualColumnWidths is not null && _manualColumnWidths.Length != nextColumnCount)
        {
            return false;
        }

        if (_manualColumnWidths is null && _reader is not IColumnViewportReader)
        {
            return false;
        }

        return !_isColumnResizing || (_resizingColumnIndex >= 0 && _resizingColumnIndex < nextColumnCount);
    }

    private void SetResizeCursor()
    {
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZEWE));
    }

    private void SetVerticalResizeCursor()
    {
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZENS));
    }

    private void PaintGridTextSelection(
        IntPtr hdc,
        int rowIndex,
        int columnIndex,
        string text,
        NativeMethods.RECT cellRect,
        NativeMethods.RECT visibleRect,
        int widthChars,
        ref List<NativeMethods.RECT>? textSelectionIndicatorRects)
    {
        if (_textSelectionColumnIndex != columnIndex ||
            visibleRect.right <= visibleRect.left ||
            visibleRect.bottom <= visibleRect.top)
        {
            return;
        }

        int selectionStart;
        int selectionEnd;
        bool showIndicator;
        if (_textSelectionContext is not null)
        {
            if (!IsTextColumn(columnIndex) ||
                !TryGetLogicalTextSelectionPaintRange(rowIndex, out selectionStart, out selectionEnd, out showIndicator))
            {
                return;
            }
        }
        else
        {
            if (_textSelectionRowKey is null ||
                !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _) ||
                rowKey != _textSelectionRowKey.Value)
            {
                return;
            }

            selectionStart = Math.Clamp(Math.Min(_textSelectionAnchorChar, _textSelectionFocusChar), 0, text.Length);
            selectionEnd = Math.Clamp(Math.Max(_textSelectionAnchorChar, _textSelectionFocusChar), 0, text.Length);
            showIndicator = true;
        }

        if (showIndicator)
        {
            AddTextSelectionIndicatorRect(ref textSelectionIndicatorRects, visibleRect);
        }

        if (!HasTextSelectionRange)
        {
            return;
        }

        int textCapacityChars = GetGridTextCapacityChars(widthChars);
        int visibleEnd = Math.Min(text.Length, textCapacityChars);
        int paintStart = Math.Clamp(selectionStart, 0, visibleEnd);
        int paintEnd = Math.Clamp(selectionEnd, 0, visibleEnd);
        if (paintEnd <= paintStart)
        {
            return;
        }

        NativeMethods.RECT selectedRect = new()
        {
            left = cellRect.left + GridCellPaddingPx + (paintStart * _charWidth),
            top = cellRect.top,
            right = cellRect.left + GridCellPaddingPx + (paintEnd * _charWidth),
            bottom = cellRect.bottom
        };
        selectedRect = Intersect(selectedRect, visibleRect);
        if (selectedRect.right <= selectedRect.left || selectedRect.bottom <= selectedRect.top)
        {
            return;
        }

        IntPtr brush = _hasFocus
            ? AppTheme.SelectionBrush
            : GetInactiveSelectionBrush();
        NativeMethods.FillRect(hdc, ref selectedRect, brush);
        NativeMethods.SetTextColor(
            hdc,
            _hasFocus ? AppTheme.SelectionTextColor : AppTheme.TextColor);

        string displayText = NormalizeDisplayText(text);
        string selectedText = displayText.Substring(paintStart, paintEnd - paintStart);
        if (selectedText.Length > 0)
        {
            int savedDc = NativeMethods.SaveDC(hdc);
            if (savedDc != 0)
            {
                NativeMethods.IntersectClipRect(hdc, visibleRect.left, visibleRect.top, visibleRect.right, visibleRect.bottom);
            }

            NativeMethods.TextOutW(
                hdc,
                cellRect.left + GridCellPaddingPx + (paintStart * _charWidth),
                cellRect.top,
                selectedText,
                selectedText.Length);

            if (savedDc != 0)
            {
                NativeMethods.RestoreDC(hdc, savedDc);
            }
        }

        NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
        NativeMethods.FrameRect(hdc, ref visibleRect, AppTheme.GridLineBrush);
        PaintGridDividers(hdc, visibleRect);
    }

    private void PaintTextSelection(
        IntPtr hdc,
        int rowIndex,
        string row,
        int y,
        NativeMethods.RECT clientRect,
        ref List<NativeMethods.RECT>? textSelectionIndicatorRects)
    {
        if (_textSelectionColumnIndex >= 0)
        {
            return;
        }


        int selectionStart;
        int selectionEnd;
        bool showIndicator;
        if (_textSelectionContext is not null)
        {
            if (!TryGetLogicalTextSelectionPaintRange(rowIndex, out selectionStart, out selectionEnd, out showIndicator))
            {
                return;
            }
        }
        else
        {
            if (_textSelectionRowKey is null ||
                !TryGetCurrentRowSelection(rowIndex, out ViewportRowSelectionKey rowKey, out _) ||
                rowKey != _textSelectionRowKey.Value)
            {
                return;
            }

            selectionStart = Math.Clamp(Math.Min(_textSelectionAnchorChar, _textSelectionFocusChar), 0, row.Length);
            selectionEnd = Math.Clamp(Math.Max(_textSelectionAnchorChar, _textSelectionFocusChar), 0, row.Length);
            showIndicator = true;
        }

        NativeMethods.RECT rowRect = new()
        {
            left = clientRect.left,
            top = y,
            right = clientRect.right,
            bottom = y + _lineHeight
        };
        if (showIndicator)
        {
            AddTextSelectionIndicatorRect(ref textSelectionIndicatorRects, Intersect(rowRect, clientRect));
        }

        if (!HasTextSelectionRange)
        {
            return;
        }

        int visibleStart = Math.Clamp(_xOffsetChars, 0, row.Length);
        int visibleEnd = Math.Min(row.Length, visibleStart + _visibleColumnCount);
        int paintStart = Math.Max(selectionStart, visibleStart);
        int paintEnd = Math.Min(selectionEnd, visibleEnd);
        if (paintEnd <= paintStart)
        {
            return;
        }

        NativeMethods.RECT selectedRect = new()
        {
            left = (paintStart - visibleStart) * _charWidth,
            top = y,
            right = (paintEnd - visibleStart) * _charWidth,
            bottom = y + _lineHeight
        };
        selectedRect = Intersect(selectedRect, clientRect);
        if (selectedRect.right <= selectedRect.left || selectedRect.bottom <= selectedRect.top)
        {
            return;
        }

        IntPtr brush = _hasFocus
            ? AppTheme.SelectionBrush
            : GetInactiveSelectionBrush();
        NativeMethods.FillRect(hdc, ref selectedRect, brush);
        NativeMethods.SetTextColor(
            hdc,
            _hasFocus ? AppTheme.SelectionTextColor : AppTheme.TextColor);

        string selectedText = row.Substring(paintStart, paintEnd - paintStart);
        if (selectedText.Length > 0)
        {
            NativeMethods.TextOutW(hdc, (paintStart - visibleStart) * _charWidth, y, selectedText, selectedText.Length);
        }

        NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
    }

    private static void AddTextSelectionIndicatorRect(ref List<NativeMethods.RECT>? rects, NativeMethods.RECT bounds)
    {
        if (bounds.right <= bounds.left || bounds.bottom <= bounds.top)
        {
            return;
        }

        rects ??= new List<NativeMethods.RECT>();
        if (rects.Count > 0)
        {
            NativeMethods.RECT previous = rects[^1];
            if (previous.left == bounds.left &&
                previous.right == bounds.right &&
                bounds.top <= previous.bottom)
            {
                previous.bottom = Math.Max(previous.bottom, bounds.bottom);
                rects[^1] = previous;
                return;
            }
        }

        rects.Add(bounds);
    }

    private void PaintTextSelectionIndicatorBlocks(IntPtr hdc, List<NativeMethods.RECT>? rects)
    {
        if (rects is null || rects.Count == 0)
        {
            return;
        }

        IntPtr brush = _hasFocus
            ? AppTheme.AccentBrush
            : AppTheme.BorderBrush;
        for (int i = 0; i < rects.Count; i++)
        {
            NativeMethods.RECT rect = rects[i];
            NativeMethods.FrameRect(hdc, ref rect, brush);
        }
    }

    private string SliceVisibleText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        int start = Math.Clamp(_xOffsetChars, 0, text.Length);
        int available = text.Length - start;
        if (available <= 0)
        {
            return string.Empty;
        }

        int count = Math.Min(_visibleColumnCount, available);
        return text.Substring(start, count);
    }

    private void SetVisibleSize(int width, int height)
    {
        _visibleLineCount = Math.Max(1, height / _lineHeight);
        _visibleColumnCount = Math.Max(1, width / _charWidth);
    }

    // Each bar takes room from the other one, so the current bars cannot decide which ones are needed.
    private void FitListToBars(IRowListViewportReader list)
    {
        int previousLines = VisibleDataLineCount;
        NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT bounds);
        int width = GetRectWidth(bounds) - (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CXBORDER));
        int height = GetRectHeight(bounds) - (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CYBORDER));
        int heightWithBar = height - NativeMethods.GetSystemMetrics(NativeMethods.SM_CYHSCROLL);
        bool hadHorizontal = (NativeMethods.GetWindowLongPtrW(_hwnd, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.WS_HSCROLL) != 0;
        SetVisibleSize(width, hadHorizontal ? heightWithBar : height);
        int linesWithPreviousBar = VisibleDataLineCount;

        SetVisibleSize(width, height);
        int widthWithBar = width - NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVSCROLL);
        bool vertical = list.RowCount > VisibleDataLineCount;
        SetVisibleSize(vertical ? widthWithBar : width, height);
        if (GetContentWidthChars() > GetHorizontalVisibleColumnCount())
        {
            SetVisibleSize(width, heightWithBar);
            vertical = list.RowCount > VisibleDataLineCount;
            SetVisibleSize(vertical ? widthWithBar : width, heightWithBar);
        }

        if (VisibleDataLineCount != previousLines)
        {
            ReadListRows(list, linesWithPreviousBar);
        }
    }

    private void UpdateScrollBar()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        var list = _reader as IRowListViewportReader;
        if (list is null)
        {
            NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
            SetVisibleSize(GetRectWidth(clientRect), GetRectHeight(clientRect));
        }
        else
        {
            FitListToBars(list);
        }

        int contentWidthChars = GetContentWidthChars();
        int horizontalVisibleColumns = GetHorizontalVisibleColumnCount();
        int horizontalMax = Math.Max(0, contentWidthChars - horizontalVisibleColumns);
        _xOffsetChars = Math.Clamp(_xOffsetChars, 0, horizontalMax);
        NativeMethods.SCROLLINFO horizontal = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
            fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS,
            nMin = 0,
            nMax = list is null ? contentWidthChars : contentWidthChars - 1,
            nPage = (uint)Math.Max(1, Math.Min(contentWidthChars, horizontalVisibleColumns)),
            nPos = _xOffsetChars
        };
        NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_HORZ, ref horizontal, true);

        // The bars of a list have its real size and are hidden when everything fits.
        if (list is not null)
        {
            NativeMethods.SCROLLINFO rows = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS,
                nMin = 0,
                nMax = Math.Max(0, list.RowCount - 1),
                nPage = (uint)VisibleDataLineCount,
                nPos = list.TopRow
            };
            NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref rows, true);
            return;
        }

        if (_reader is null || !_reader.HasContent)
        {
            NativeMethods.SCROLLINFO empty = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS,
                nMin = 0,
                nMax = 1,
                nPage = 1,
                nPos = 0
            };
            NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref empty, true);
            return;
        }

        int visibleDataLines = VisibleDataLineCount;
        long verticalPage = Math.Max(1, Math.Min(ScrollRange, ((long)visibleDataLines * ScrollRange) / VerticalScrollVirtualRows));
        int verticalTrackMax = GetScrollTrackMax(0, ScrollRange, (uint)verticalPage);
        NativeMethods.SCROLLINFO vertical = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
            fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS,
            nMin = 0,
            nMax = ScrollRange,
            nPage = (uint)verticalPage,
            nPos = ScrollPercentageToTrackPosition(_reader.ScrollPercentage, 0, verticalTrackMax)
        };
        NativeMethods.SetScrollInfo(_hwnd, NativeMethods.SB_VERT, ref vertical, true);
    }

    private static int GetScrollTrackMax(int minimum, int maximum, uint page)
    {
        long pageAdjustment = Math.Max(0L, (long)page - 1L);
        long trackMax = (long)maximum - pageAdjustment;
        return (int)Math.Max(minimum, Math.Min(maximum, trackMax));
    }

    private static double ScrollTrackPositionToPercentage(int trackPos, NativeMethods.SCROLLINFO scrollInfo)
    {
        int trackMax = GetScrollTrackMax(scrollInfo.nMin, scrollInfo.nMax, scrollInfo.nPage);
        int clamped = Math.Clamp(trackPos, scrollInfo.nMin, trackMax);
        if (trackMax <= scrollInfo.nMin)
        {
            return 0d;
        }

        if (clamped >= trackMax)
        {
            return 100d;
        }

        return ((clamped - scrollInfo.nMin) * 100d) / (trackMax - scrollInfo.nMin);
    }

    private static int ScrollPercentageToTrackPosition(double percentage, int minimum, int trackMax)
    {
        double clamped = Math.Clamp(percentage, 0d, 100d);
        if (trackMax <= minimum)
        {
            return minimum;
        }

        if (clamped >= 100d)
        {
            return trackMax;
        }

        return minimum + (int)Math.Round((clamped / 100d) * (trackMax - minimum));
    }

    private int GetContentWidthChars()
    {
        if (_reader is IColumnViewportReader columnReader)
        {
            int[] widths = CalculateColumnWidths(columnReader);
            int total = 0;
            int start = widths.Length > 1 ? 1 : 0;
            for (int i = start; i < widths.Length; i++)
            {
                total += Math.Max(0, widths[i]);
            }

            return Math.Max(1, total);
        }

        return ProjectedViewport.VisibleSegmentChars;
    }

    private int GetHorizontalVisibleColumnCount()
    {
        if (_reader is IColumnViewportReader columnReader)
        {
            int[] widths = CalculateColumnWidths(columnReader);
            if (widths.Length > 1)
            {
                return Math.Max(1, _visibleColumnCount - Math.Max(1, widths[0]));
            }
        }

        return _visibleColumnCount;
    }

    private bool IsFixedColumnHit(int x)
    {
        if (_reader is not IColumnViewportReader columnReader)
        {
            return false;
        }

        int[] widths = CalculateColumnWidths(columnReader);
        return widths.Length > 1 && x >= 0 && x < Math.Max(1, widths[0]) * _charWidth;
    }

    internal static int GetHeaderLineCount(IViewportReader? reader)
    {
        return reader is IColumnViewportReader ? 1 : 0;
    }

    private static ViewportPaneWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr ptr = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return ptr == IntPtr.Zero ? null : (ViewportPaneWindow?)GCHandle.FromIntPtr(ptr).Target;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        IntPtr result = ProcessMessage(hwnd, msg, wParam, lParam);
        FromHandle(hwnd)?.MessageProcessed?.Invoke();
        return result;
    }

    private static IntPtr ProcessMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            GCHandle handle = GCHandle.FromIntPtr(create.lpCreateParams);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
            return new IntPtr(1);
        }

        ViewportPaneWindow? self = FromHandle(hwnd);
        if (self is null)
        {
            return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        if (msg == NativeMethods.WM_NCDESTROY)
        {
            self.DisposeWindowResources();
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
            if (self._selfHandle.IsAllocated)
            {
                self._selfHandle.Free();
            }

            self._hwnd = IntPtr.Zero;
            return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        switch (msg)
        {
            case NativeMethods.WM_SETFOCUS:
                self.OnFocusChanged(hasFocus: true);
                return IntPtr.Zero;
            case NativeMethods.WM_KILLFOCUS:
                self.OnFocusChanged(hasFocus: false);
                return IntPtr.Zero;
            case NativeMethods.WM_UPDATEUISTATE:
                if (self._hasFocus)
                {
                    NativeMethods.InvalidateRect(hwnd, IntPtr.Zero, false);
                }

                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            case NativeMethods.WM_SIZE:
                self.OnSize();
                return IntPtr.Zero;
            case NativeMethods.WM_HSCROLL:
                self.OnHScroll(wParam);
                return IntPtr.Zero;
            case NativeMethods.WM_VSCROLL:
                self.OnVScroll(wParam);
                return IntPtr.Zero;
            case NativeMethods.WM_MOUSEWHEEL:
                self.OnMouseWheel(wParam);
                return IntPtr.Zero;
            case NativeMethods.WM_MOUSEMOVE:
                self.OnMouseMove(lParam);
                return IntPtr.Zero;
            case NativeMethods.WM_KEYDOWN:
                self.OnKeyDown((int)wParam);
                return IntPtr.Zero;
            case NativeMethods.WM_SYSKEYDOWN:
                if (self.OnKeyDown(wParam.ToInt32(), systemKey: true, altContext: (lParam.ToInt64() & NativeMethods.KEYDOWN_ALT_CONTEXT) != 0))
                {
                    return IntPtr.Zero;
                }

                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            case NativeMethods.WM_LBUTTONDOWN:
                self.OnLButtonDown(lParam);
                return IntPtr.Zero;
            case NativeMethods.WM_LBUTTONUP:
                self.OnLButtonUp();
                return IntPtr.Zero;
            case NativeMethods.WM_LBUTTONDBLCLK:
                self.OnLButtonDoubleClick(lParam);
                return IntPtr.Zero;
            case NativeMethods.WM_SETCURSOR:
                if (self.OnSetCursor())
                {
                    return new IntPtr(1);
                }

                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            case NativeMethods.WM_ERASEBKGND:
                return new IntPtr(1);
            case NativeMethods.WM_PAINT:
                self.OnPaint();
                return IntPtr.Zero;
            case NativeMethods.WM_APP_VIEWPORT_COMPLETE:
                self.OnViewportComplete(lParam);
                return IntPtr.Zero;
            default:
                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private static int GetRectWidth(NativeMethods.RECT rect) => Math.Max(0, rect.right - rect.left);

    private static int GetRectHeight(NativeMethods.RECT rect) => Math.Max(0, rect.bottom - rect.top);

    private static bool RectEquals(NativeMethods.RECT left, NativeMethods.RECT right) =>
        left.left == right.left &&
        left.top == right.top &&
        left.right == right.right &&
        left.bottom == right.bottom;
}
