using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Shows every key of the selected table row and its complete text.</summary>
internal sealed class RowDetailsWindow : IDisposable
{
    private const int MaximumNameLength = 40;
    private const string ValueHeader = "Value";
    private const int Margin = 8;
    private const int ButtonSize = 20;
    private const int BarHeight = 22;
    private const string WindowClassName = "LogBladeRowDetailsWindow";

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static readonly NativeMethods.WindowProc s_childProc = ChildProc;
    private static readonly IntPtr s_childProcPointer = Marshal.GetFunctionPointerForDelegate(s_childProc);
    private static bool s_registered;

    private readonly IntPtr _font;
    private readonly int _lineHeight;
    private readonly int _charWidth;
    private readonly Action<NativeMethods.RECT> _onClosed;
    private readonly Func<string, bool> _clipboardWriter;
    private readonly IntPtr _buttonFont;
    private readonly ViewportPaneWindow _fieldsPane;
    private IntPtr _hwnd;
    private IntPtr _textEdit;
    private IntPtr _textButton;
    private IntPtr _textLabel;
    private ContextHelp? _textButtonHelp;
    private IntPtr _fieldsProc;
    private IntPtr _textProc;
    private IntPtr _buttonProc;
    private IntPtr _lastFocus;
    private GCHandle _selfHandle;
    private DisplayParserTable? _table;
    private ViewportRowSelectionKey? _row;
    private int _fileVersion;
    private string? _text;
    private string[] _headers = [];
    private int[]? _fittedWidths;
    private int _maximumWidth;
    private int _openWidth;
    private bool _isSizing;
    private bool _isLayingOut;
    private int _minimumFieldsHeight;
    private int _barTop;
    private int? _barDragOffset;

    public RowDetailsWindow(
        IntPtr font,
        int lineHeight,
        int charWidth,
        Action<NativeMethods.RECT> onClosed,
        Func<string, bool>? clipboardWriter = null,
        IntPtr buttonFont = default)
    {
        _font = font;
        _buttonFont = buttonFont;
        _lineHeight = Math.Max(1, lineHeight);
        _charWidth = Math.Max(1, charWidth);
        _onClosed = onClosed;
        _clipboardWriter = clipboardWriter ?? (text => ClipboardText.TrySetText(_hwnd, text));
        _fieldsPane = new ViewportPaneWindow(font, lineHeight, charWidth) { MessageProcessed = OnFieldsChanged };
    }

    public IntPtr Hwnd => _hwnd;
    public ViewportRowSelectionKey? Row => _row;

    /// <summary>The part of the height that the text has, also while it is hidden.</summary>
    public double TextShare { get; set; } = 1d / 3d;
    public bool TextHidden { get; set; }

    /// <summary>The width that shows every column. It has room for the vertical bar, which another row can need.</summary>
    public int FittedWidth => Math.Min(_maximumWidth, _fittedWidths is null ? _maximumWidth : FrameWidth + (_fittedWidths.Sum() * _charWidth));

    internal ViewportPaneWindow FieldsPane => _fieldsPane;
    internal IntPtr TextEdit => _textEdit;
    internal IntPtr TextButton => _textButton;

    // Everything between the sides of the window and the columns.
    private int FrameWidth
    {
        get
        {
            NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT window);
            NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
            return window.right - window.left - client.right + (2 * Margin) +
                (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CXBORDER)) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVSCROLL);
        }
    }

    private IntPtr[] TabOrder => TextHidden ? [_fieldsPane.Hwnd, _textButton] : [_fieldsPane.Hwnd, _textButton, _textEdit];

    // The control counts a line break as one position.
    private string ShownText => (_text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace('\0', ' ');

    /// <summary>The width of the bounds is also the largest one that a long value can use.</summary>
    public void Create(IntPtr owner, NativeMethods.RECT bounds)
    {
        _maximumWidth = bounds.right - bounds.left;
        RegisterClass();
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            WindowClassName,
            "Row details",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~(NativeMethods.WS_MINIMIZEBOX | NativeMethods.WS_MAXIMIZEBOX)) |
                NativeMethods.WS_CLIPCHILDREN,
            bounds.left,
            bounds.top,
            bounds.right - bounds.left,
            bounds.bottom - bounds.top,
            owner,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            GCHandle.ToIntPtr(_selfHandle));
        if (_hwnd == IntPtr.Zero)
        {
            _selfHandle.Free();
            throw new InvalidOperationException("CreateWindowExW failed for row details window.");
        }

        AppIcon.ApplyToWindow(_hwnd);

        // Ctrl+W and Ctrl+Shift+W work here like in the viewer.
        AuxiliaryWindowRegistry.RegisterConfigurationWindow(_hwnd);

        // The first row must be read for the final size of the grid.
        Layout();
    }

    /// <summary>The table keeps the focus, so the arrow keys still move between its rows.</summary>
    public void ShowWithoutActivating() => NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNOACTIVATE);

    /// <summary>Shows the window with these bounds. After that it grows with its columns until the user changes its width.</summary>
    public void Open(NativeMethods.RECT bounds)
    {
        SetWindowBounds(bounds);
        ShowWithoutActivating();
    }

    public void Activate()
    {
        NativeMethods.SetActiveWindow(_hwnd);
        AppTheme.ShowKeyboardFocusCues(_hwnd);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }

    /// <summary>Does nothing while the row, its text and the names stay the same.</summary>
    public void Update(TableProjectedViewport? table, ViewportRowSelectionKey? row, int fileVersion)
    {
        row = table is null ? null : row;
        bool sameRow = row == _row && ReferenceEquals(table?.Table, _table);
        string? text = null;
        if (row is { } key)
        {
            // A row outside the screen is read only once for each version of the file.
            text = table!.FindCurrentText(key) ?? (sameRow && fileVersion == _fileVersion ? _text : ReadText(table, key));
        }

        _fileVersion = fileVersion;
        if (sameRow && text == _text)
        {
            return;
        }

        _row = row;
        _table = table?.Table;
        _text = text;
        ShowFields(_text is null ? [] : [.. _table!.GetFields(_text).Select(field => CreateCells(_table, field))]);
        RichEditText.SetText(_textEdit, ShownText);
    }

    private static string? ReadText(TableProjectedViewport table, ViewportRowSelectionKey row)
    {
        try
        {
            return table.ReadSelectedRows(false, [new(row, row)], [], [table.TextColumnIndex]).FirstOrDefault().Text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Instance.Error("row_details.read", "failed", new LogField("reason", ex.Message));
            return null;
        }
    }

    // The list of the parser chooses the columns, so they stay the same for every row.
    private static string[] CreateCells(DisplayParserTable table, DisplayParserField field)
    {
        List<string> cells = [string.Empty, field.Key];
        if (table.HasNames)
        {
            cells.Add(field.Name ?? string.Empty);
        }

        cells.Add(field.Value);
        if (table.HasMeanings)
        {
            cells.Add(field.Meaning ?? string.Empty);
        }

        return [.. cells];
    }

    private void ShowFields(string[][] cells)
    {
        string[] headers = _table is null ? _headers : CreateCells(_table, new DisplayParserField("Key", "Name", ValueHeader, "Description"));
        if (!headers.SequenceEqual(_headers))
        {
            _headers = headers;
            _fittedWidths = null;
        }

        var reader = new RowFieldsViewport(_headers, cells);
        int visibleLines = _fieldsPane.GetVisibleDataLineCount(reader);
        reader.ReadFromPercentage(0d, visibleLines);
        _fieldsPane.SetReader(reader, visibleLines, preserveColumnWidths: true);
        OnFieldsChanged();
    }

    // Runs after each message of the keys, because another row, scrolling or a higher window can show a longer text.
    private void OnFieldsChanged()
    {
        FitColumns();

        // A horizontal bar that appears or disappears changes the height that one key needs.
        if (_hwnd != IntPtr.Zero && _fieldsPane.MinimumHeightForOneDataLine != _minimumFieldsHeight)
        {
            Layout();
        }
    }

    // Nothing changes after the user resizes a column.
    private void FitColumns()
    {
        if (_fieldsPane.Reader is not RowFieldsViewport reader || !ReferenceEquals(reader.ColumnHeaders, _headers) ||
            _fieldsPane.CaptureSessionView() is not { } view ||
            (_fittedWidths is not null && view.ColumnWidths is { } current && !current.SequenceEqual(_fittedWidths)))
        {
            return;
        }

        // Columns only grow, so they do not jump while the selection moves between rows.
        string[][] cells = reader.GetVisibleCells(_fieldsPane.VisibleDataLineCount);
        int valueColumn = Array.IndexOf(_headers, ValueHeader);
        int[] widths = new int[_headers.Length];
        for (int column = 0; column < widths.Length; column++)
        {
            int longest = cells.Aggregate(_headers[column].Length, (length, row) => Math.Max(length, row[column].Length));
            int width = _fieldsPane.GetGridColumnWidthCharsForTextLength(column == valueColumn ? longest : Math.Min(MaximumNameLength, longest));
            widths[column] = Math.Max(_fittedWidths?[column] ?? 0, width);
        }

        // A long value leaves room for the description in the largest window, and the current size does not matter.
        int available = ((_maximumWidth - FrameWidth) / _charWidth) - widths.Sum() + widths[valueColumn];
        widths[valueColumn] = Math.Max(_fittedWidths?[valueColumn] ?? 0, Math.Min(widths[valueColumn], Math.Max(20, available)));
        _fittedWidths = widths;

        // The window grows before its columns, so they do not show a bar that would disappear at once.
        GrowWindow();
        if (view.ColumnWidths is not { } shown || !shown.SequenceEqual(widths))
        {
            _fieldsPane.RestoreSessionPresentation(new SavedViewportState
            {
                HorizontalOffset = view.HorizontalOffset,
                ColumnHeaders = _headers,
                ColumnWidths = _fittedWidths
            });
            NativeMethods.InvalidateRect(_fieldsPane.Hwnd, IntPtr.Zero, false);
        }
    }

    // Like opening the window again: the visible keys choose every width, also the ones that the user changed.
    private void FitWindow()
    {
        _fittedWidths = null;
        FitColumns();
        SetWindowWidth(FittedWidth);
    }

    private void GrowWindow()
    {
        // The scroll bar, the bar of the text or the border that the user drags would leave the mouse.
        IntPtr capture = NativeMethods.GetCapture();
        if (_isSizing || (capture != IntPtr.Zero && (capture == _hwnd || capture == _fieldsPane.Hwnd)))
        {
            return;
        }

        NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT bounds);
        int width = FittedWidth;
        if (width > _openWidth && bounds.right - bounds.left == _openWidth)
        {
            SetWindowWidth(width);
        }
    }

    // Only the right side moves, so the keys stay where they are. The window moves to the left only to grow inside the work area.
    private void SetWindowWidth(int width)
    {
        NativeMethods.GetWindowRect(_hwnd, out NativeMethods.RECT bounds);
        int growth = Math.Max(0, width - (bounds.right - bounds.left));
        var monitor = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (NativeMethods.GetMonitorInfoW(NativeMethods.MonitorFromRect(ref bounds, NativeMethods.MONITOR_DEFAULTTONEAREST), ref monitor))
        {
            // The right border is invisible, and Windows puts it outside a monitor at its edge.
            int border = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXFRAME) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXPADDEDBORDER);
            bounds.left -= Math.Clamp(bounds.right + growth - monitor.rcWork.right - border, 0, growth);
        }

        bounds.right = bounds.left + width;
        SetWindowBounds(bounds);
    }

    private void SetWindowBounds(NativeMethods.RECT bounds)
    {
        _openWidth = bounds.right - bounds.left;
        NativeMethods.MoveWindow(_hwnd, bounds.left, bounds.top, _openWidth, bounds.bottom - bounds.top, true);

        // Windows can choose a larger width for a very narrow window.
        NativeMethods.GetWindowRect(_hwnd, out bounds);
        _openWidth = bounds.right - bounds.left;
    }

    private static void RegisterClass()
    {
        if (s_registered)
        {
            return;
        }

        NativeMethods.WNDCLASSEXW wc = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW,
            lpfnWndProc = s_wndProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            hIcon = AppIcon.Big,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = WindowClassName,
            hIconSm = AppIcon.Small
        };
        if (NativeMethods.RegisterClassExW(ref wc) == 0)
        {
            throw new InvalidOperationException("RegisterClassExW failed for row details window.");
        }

        s_registered = true;
    }

    private static RowDetailsWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr pointer = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return pointer == IntPtr.Zero ? null : (RowDetailsWindow?)GCHandle.FromIntPtr(pointer).Target;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        if (FromHandle(hwnd) is { } self)
        {
            switch (msg)
            {
                case NativeMethods.WM_CREATE:
                    AppTheme.ApplyTopLevelWindow(hwnd);
                    self.OnCreate(hwnd);
                    AppTheme.ApplyChildren(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_ERASEBKGND:
                    IntPtr erased = AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
                    self.PaintGrip(wParam);
                    self.PaintTextFocus(wParam);
                    return erased;
                case NativeMethods.WM_CTLCOLORSTATIC:
                case NativeMethods.WM_CTLCOLORBTN:
                    return AppTheme.HandleControlColor(msg, wParam, lParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_COMMAND when lParam == self._textButton && NativeMethods.HighWord(wParam) == NativeMethods.BN_CLICKED:
                    self.TextHidden = !self.TextHidden;
                    self.Layout();
                    return IntPtr.Zero;
                case NativeMethods.WM_SETCURSOR when wParam == hwnd && self.IsCursorOnBar():
                    NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZENS));
                    return new IntPtr(1);
                case NativeMethods.WM_LBUTTONDOWN when self.CanDragBar(NativeMethods.HighWord(lParam)):
                    self._barDragOffset = NativeMethods.HighWord(lParam) - self._barTop;
                    NativeMethods.SetCapture(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_MOUSEMOVE when self._barDragOffset is { } offset:
                    self.MoveBar(NativeMethods.HighWord(lParam) - offset);
                    return IntPtr.Zero;
                case NativeMethods.WM_LBUTTONUP when self._barDragOffset is not null:
                    NativeMethods.ReleaseCapture();
                    return IntPtr.Zero;
                case NativeMethods.WM_CAPTURECHANGED:
                    self._barDragOffset = null;
                    self.GrowWindow();
                    return IntPtr.Zero;
                case NativeMethods.WM_ENTERSIZEMOVE:
                    self._isSizing = true;
                    return IntPtr.Zero;
                case NativeMethods.WM_EXITSIZEMOVE:
                    self._isSizing = false;
                    self.GrowWindow();
                    return IntPtr.Zero;
                case NativeMethods.WM_NCLBUTTONDBLCLK when wParam == NativeMethods.HTRIGHT:
                    self.FitWindow();
                    return IntPtr.Zero;
                case NativeMethods.WM_SIZE:
                    self.Layout();
                    return IntPtr.Zero;
                case NativeMethods.WM_ACTIVATE when NativeMethods.LowWord(wParam) == NativeMethods.WA_INACTIVE:
                    self._lastFocus = NativeMethods.GetFocus();
                    break;
                case NativeMethods.WM_SETFOCUS:
                    NativeMethods.SetFocus(self.TabOrder.Contains(self._lastFocus) ? self._lastFocus : self._fieldsPane.Hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_DESTROY:
                    self._textButtonHelp?.Dispose();
                    NativeMethods.GetWindowRect(hwnd, out NativeMethods.RECT bounds);
                    self._onClosed(bounds);
                    return IntPtr.Zero;
                case NativeMethods.WM_NCDESTROY:
                    AuxiliaryWindowRegistry.Unregister(hwnd);
                    NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
                    self._hwnd = IntPtr.Zero;
                    self._selfHandle.Free();
                    break;
            }
        }

        return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void OnCreate(IntPtr hwnd)
    {
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        _fieldsPane.Create(hwnd, hInstance);
        RichEditText.EnsureAvailable();
        _textEdit = NativeMethods.CreateWindowExW(
            0,
            RichEditText.ClassName,
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
                NativeMethods.WS_BORDER | NativeMethods.WS_VSCROLL |
                NativeMethods.ES_MULTILINE | NativeMethods.ES_READONLY | NativeMethods.ES_AUTOVSCROLL |
                NativeMethods.ES_NOOLEDRAGDROP,
            0,
            0,
            1,
            1,
            hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_textEdit == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for row details text.");
        }

        // The control adds a light sunken edge to the thin border.
        NativeMethods.SetWindowLongPtrW(_textEdit, NativeMethods.GWL_EXSTYLE, IntPtr.Zero);

        // With formats, long texts stay slow after the control shows an emoji or another script.
        NativeMethods.SendMessageW(_textEdit, NativeMethods.EM_SETTEXTMODE, new IntPtr(NativeMethods.TM_PLAINTEXT), IntPtr.Zero);
        NativeMethods.SendMessageW(_textEdit, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        _textLabel = NativeMethods.CreateWindowExW(
            0, "STATIC", "Text",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_CENTERIMAGE,
            0, 0, 1, 1, hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
        _textButton = NativeMethods.CreateWindowExW(
            0, "BUTTON", ViewerWindow.SearchInputVisibilityGlyph,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
                NativeMethods.BS_AUTOCHECKBOX | NativeMethods.BS_PUSHLIKE,
            0, 0, 1, 1, hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_textLabel == IntPtr.Zero || _textButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for the text bar of the row details.");
        }

        NativeMethods.SendMessageW(_textLabel, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(_textButton, NativeMethods.WM_SETFONT, _buttonFont, new IntPtr(1));
        NativeMethods.SendMessageW(_textButton, NativeMethods.BM_SETCHECK, new IntPtr(TextHidden ? 0 : 1), IntPtr.Zero);
        _buttonProc = NativeMethods.SetWindowLongPtrW(_textButton, NativeMethods.GWLP_WNDPROC, s_childProcPointer);
        _textButtonHelp = new ContextHelp(hwnd, _textButton, _ =>
        {
            NativeMethods.GetWindowRect(_textButton, out NativeMethods.RECT button);
            return new ContextHelp.Tip(TextHidden ? "Show text" : "Hide text", button.left, button.bottom);
        });
        _fieldsProc = NativeMethods.SetWindowLongPtrW(_fieldsPane.Hwnd, NativeMethods.GWLP_WNDPROC, s_childProcPointer);
        _textProc = NativeMethods.SetWindowLongPtrW(_textEdit, NativeMethods.GWLP_WNDPROC, s_childProcPointer);
    }

    private void Layout()
    {
        if (_isLayingOut)
        {
            return;
        }

        // The new size of the keys can show or hide their horizontal bar, or show a wider column that makes the window grow.
        // Each of them needs one more pass.
        _isLayingOut = true;
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        _minimumFieldsHeight = _fieldsPane.MinimumHeightForOneDataLine;
        for (int pass = 0; pass < 4; pass++)
        {
            (NativeMethods.RECT placed, int minimum) = (client, _minimumFieldsHeight);
            PlaceControls(client);
            NativeMethods.GetClientRect(_hwnd, out client);
            _minimumFieldsHeight = _fieldsPane.MinimumHeightForOneDataLine;
            if (client.right == placed.right && client.bottom == placed.bottom && _minimumFieldsHeight == minimum)
            {
                break;
            }
        }

        _isLayingOut = false;

        // The keys would keep the previous border and scroll bar after they shrink,
        // and every part would stay in its previous place while the user resizes the window.
        NativeMethods.RedrawWindow(_hwnd, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_ERASE | NativeMethods.RDW_FRAME |
                NativeMethods.RDW_ALLCHILDREN | NativeMethods.RDW_UPDATENOW);
    }

    private void PlaceControls(NativeMethods.RECT client)
    {
        int width = Math.Max(0, client.right - (Margin * 2));
        int height = GetSharedHeight(client);
        int largestText = height - _minimumFieldsHeight;
        int textHeight = TextHidden ? 0 : Math.Max(MinimumTextHeight, Math.Min((int)Math.Round(height * TextShare), largestText));
        int fieldsHeight = Math.Max(_minimumFieldsHeight, height - (TextHidden ? -Margin : textHeight));
        _barTop = Margin + fieldsHeight;
        int buttonTop = _barTop + ((BarHeight - ButtonSize) / 2);
        int labelLeft = Margin + ButtonSize + Margin;
        NativeMethods.ShowWindow(_textEdit, TextHidden ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
        _fieldsPane.SetBounds(
            new NativeMethods.RECT { left = Margin, top = Margin, right = Margin + width, bottom = _barTop },
            visible: true);
        NativeMethods.MoveWindow(_textButton, Margin, buttonTop, ButtonSize, ButtonSize, true);
        NativeMethods.MoveWindow(_textLabel, labelLeft, buttonTop, _charWidth * 4, ButtonSize, true);
        NativeMethods.MoveWindow(_textEdit, Margin, _barTop + BarHeight, width, textHeight, true);
    }

    private int MinimumTextHeight => _lineHeight + (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CYBORDER));

    // The height for the keys and the text. The bar between them stays at the bottom while the text is hidden.
    private static int GetSharedHeight(NativeMethods.RECT client) => Math.Max(0, client.bottom - (Margin * 2) - BarHeight);

    private bool CanDragBar(int y) => !TextHidden && y >= _barTop && y < _barTop + BarHeight;

    private bool IsCursorOnBar() =>
        NativeMethods.GetCursorPos(out NativeMethods.POINT cursor) && NativeMethods.ScreenToClient(_hwnd, ref cursor) && CanDragBar(cursor.y);

    private void PaintGrip(IntPtr hdc)
    {
        if (TextHidden)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        int center = client.right / 2;
        int top = _barTop + (BarHeight / 2) - 1;
        var grip = new NativeMethods.RECT { left = center - 16, top = top, right = center + 16, bottom = top + 2 };
        NativeMethods.FillRect(hdc, ref grip, AppTheme.BorderBrush);
    }

    private void PaintTextFocus(IntPtr hdc)
    {
        if (!AppTheme.IsKeyboardFocusVisible(_textEdit))
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        var frame = new NativeMethods.RECT
        {
            left = Margin - 1,
            top = _barTop + BarHeight - 1,
            right = client.right - Margin + 1,
            bottom = client.bottom - Margin + 1
        };
        NativeMethods.FrameRect(hdc, ref frame, AppTheme.FocusBrush);
    }

    // The keys and the text always keep one line, like the other panes.
    private void MoveBar(int top)
    {
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        int height = GetSharedHeight(client);
        int largest = height - _fieldsPane.MinimumHeightForOneDataLine;
        if (largest < MinimumTextHeight)
        {
            return;
        }

        TextShare = (double)Math.Clamp(Margin + height - top, MinimumTextHeight, largest) / height;
        Layout();
    }

    private static IntPtr ChildProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        IntPtr parent = NativeMethods.GetParent(hwnd);
        if (FromHandle(parent) is not { } self)
        {
            return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        bool isText = hwnd == self._textEdit;
        if (msg == NativeMethods.WM_KEYDOWN)
        {
            switch (wParam.ToInt32())
            {
                case NativeMethods.VK_ESCAPE:
                    NativeMethods.PostMessageW(parent, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    return IntPtr.Zero;
                case NativeMethods.VK_TAB when !IsControlKeyDown():
                    AppTheme.ShowKeyboardFocusCues(parent);
                    IntPtr[] order = self.TabOrder;
                    int step = IsKeyDown(NativeMethods.VK_SHIFT) ? order.Length - 1 : 1;
                    NativeMethods.SetFocus(order[(Array.IndexOf(order, hwnd) + step) % order.Length]);
                    return IntPtr.Zero;
            }
        }

        if (isText && self.TryHandleTextMessage(msg, wParam))
        {
            return IntPtr.Zero;
        }

        bool isButton = hwnd == self._textButton;
        IntPtr proc = isText ? self._textProc : isButton ? self._buttonProc : self._fieldsProc;
        IntPtr result = NativeMethods.CallWindowProcW(proc, hwnd, msg, wParam, lParam);
        if (isText && msg is (NativeMethods.WM_SETFOCUS or NativeMethods.WM_KILLFOCUS))
        {
            NativeMethods.InvalidateRect(parent, IntPtr.Zero, true);
        }

        return result;
    }

    // The control would copy the colors of the theme, change the size of its text and beep for every key that only edits.
    private bool TryHandleTextMessage(uint msg, IntPtr wParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_COPY:
                CopySelectedText();
                return true;
            case NativeMethods.WM_MOUSEWHEEL:
                return (NativeMethods.LowWord(wParam) & NativeMethods.MK_CONTROL) != 0;
            case NativeMethods.WM_CHAR:
                return true;
            case NativeMethods.WM_KEYDOWN:
                int key = wParam.ToInt32();
                if (IsControlKeyDown() && !IsKeyDown(NativeMethods.VK_MENU))
                {
                    if (key is NativeMethods.VK_C or NativeMethods.VK_INSERT)
                    {
                        CopySelectedText();
                    }
                    else if (key == NativeMethods.VK_A)
                    {
                        SelectAllText();
                    }
                }

                return key is < NativeMethods.VK_PRIOR or > NativeMethods.VK_DOWN;
            default:
                return false;
        }
    }

    private void CopySelectedText()
    {
        NativeMethods.SendMessageW(_textEdit, NativeMethods.EM_GETSEL, out int start, out int end);
        string text = ShownText;
        end = Math.Min(end, text.Length);
        if (start < end)
        {
            _clipboardWriter(MultilineEditText.Normalize(text[start..end]));
        }
    }

    // Selecting would scroll to the end.
    private void SelectAllText()
    {
        NativeMethods.POINT scroll = default;
        NativeMethods.SendMessageW(_textEdit, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref scroll);
        NativeMethods.SendMessageW(_textEdit, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
        NativeMethods.SendMessageW(_textEdit, NativeMethods.EM_SETSCROLLPOS, IntPtr.Zero, ref scroll);
    }

    private static bool IsControlKeyDown() => IsKeyDown(NativeMethods.VK_CONTROL);

    private static bool IsKeyDown(int key) => (NativeMethods.GetKeyState(key) & unchecked((short)0x8000)) != 0;
}

/// <summary>A grid with one row for each key of a record.</summary>
internal sealed class RowFieldsViewport : ProjectedViewport, IColumnViewportReader, IRowListViewportReader
{
    // The source has only the index of each row, always with the same size.
    private const int IndexLength = 9;

    private readonly string[] _headers;
    private readonly string[][] _cells;

    public RowFieldsViewport(string[] headers, string[][] cells)
        : this(CreateSource(cells.Length), headers, cells)
    {
    }

    private RowFieldsViewport(LogRecordSource source, string[] headers, string[][] cells)
        : base(source)
    {
        _headers = headers;
        _cells = cells;
    }

    public override IReadOnlyList<string> ColumnHeaders => _headers;

    // No column has the text of the record, which is only the position of its cells.
    public override int TextColumnIndex => int.MinValue;

    public int RowCount => _cells.Length;
    public int TopRow => (int)(TopOffset / (IndexLength + 1));
    public override double ScrollPercentage => GetRowPercentage(TopRow);

    public string[][] GetVisibleCells(int visibleLines) => [.. _cells.Skip(TopRow).Take(visibleLines)];

    // The middle of a row, so rounding cannot reach another one.
    public double GetRowPercentage(int row) => RowCount == 0 ? 0d : (row + 0.5d) * 100d / RowCount;

    public override IReadOnlyList<string> ReadFromPercentage(double percentage, int count)
    {
        base.ReadFromPercentage(percentage, count);
        FillLastPage(count);
        return CurrentRows;
    }

    public override void ScrollByLines(int delta, int visibleLines)
    {
        base.ScrollByLines(delta, visibleLines);
        FillLastPage(visibleLines);
    }

    public override int MovePageSelection(ViewportRowSelectionKey? focus, int focusSegment, int delta, int visibleLines)
    {
        int index = base.MovePageSelection(focus, focusSegment, delta, visibleLines);
        if (index < 0)
        {
            return index;
        }

        int selected = TopRow + index;
        FillLastPage(visibleLines);
        return selected - TopRow;
    }

    // A log scrolls until its last line is at the top. A list stops when its last row is visible.
    private void FillLastPage(int visibleLines)
    {
        if (TopRow > 0 && CurrentRows.Count < visibleLines)
        {
            base.ReadFromPercentage(100d, visibleLines);
        }
    }

    protected override IReadOnlyList<string> GetCells(LogViewportRecord record) =>
        [.. _cells[GetIndex(record)].Select(TableProjectedViewport.ToSingleLine)];

    protected override Func<LogViewportRecord, string[]?> CreateSelectedCellReader(IReadOnlyList<int> columns) =>
        record =>
        {
            IReadOnlyList<string> cells = GetCells(record);
            return [.. columns.Select(column => cells[column])];
        };

    protected override ProjectedViewport CreateClone(ILogRecordSource source) =>
        new RowFieldsViewport((LogRecordSource)source, _headers, _cells);

    private static int GetIndex(LogViewportRecord record) => int.Parse(record.DisplayText, CultureInfo.InvariantCulture);

    private static LogRecordSource CreateSource(int count) => new(
        LogContentSource.FromMemory("Row details", Encoding.ASCII.GetBytes(string.Join('\n',
            Enumerable.Range(0, count).Select(index => index.ToString("D" + IndexLength, CultureInfo.InvariantCulture))))),
        Encoding.UTF8,
        dataOffset: 0);
}
