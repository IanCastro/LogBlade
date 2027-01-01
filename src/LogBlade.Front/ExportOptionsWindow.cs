using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class LogExportSource : IDisposable
{
    public LogExportSource(
        string label,
        string fileNameSuffix,
        ILogRecordSource source,
        bool supportsLineNumber,
        bool supportsHeaders,
        bool supportsTextExclusion)
    {
        Label = label;
        FileNameSuffix = fileNameSuffix;
        Source = source;
        SupportsLineNumber = supportsLineNumber;
        SupportsHeaders = supportsHeaders;
        SupportsTextExclusion = supportsTextExclusion;
    }

    public string Label { get; }
    public string FileNameSuffix { get; }
    public ILogRecordSource Source { get; }
    public bool SupportsLineNumber { get; }
    public bool SupportsHeaders { get; }
    public bool SupportsTextExclusion { get; }

    public void Dispose() => Source.Dispose();
}

internal readonly record struct LogExportRequest(
    int SourceIndex,
    LogExportOptions Options);

/// <summary>Stays open beside the other windows. The message loop that is running gives it its keys.</summary>
internal sealed class ExportOptionsWindow
{
    internal const bool DefaultIncludeLineNumber = false;

    private const int IdSourceCombo = 101;
    private const int IdFormatCombo = 102;
    private const int IdIncludeLineNumber = 103;
    private const int IdIncludeHeaders = 104;
    private const int IdIncludeText = 105;
    private const int WindowWidth = 500;
    private const int WindowHeight = 290;

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static bool s_registered;

    private readonly IReadOnlyList<LogExportSource> _sources;
    private readonly int _defaultSourceIndex;
    private readonly LogExportFormat _defaultFormat;
    private readonly Action<LogExportRequest?> _onClosed;
    private IntPtr _hwnd;
    private IntPtr _font;
    private IntPtr _sourceLabel;
    private IntPtr _sourceCombo;
    private IntPtr _formatLabel;
    private IntPtr _formatCombo;
    private IntPtr _includeLineNumberCheck;
    private IntPtr _includeTextCheck;
    private ContextHelp? _includeTextHelp;
    private IntPtr _includeHeadersCheck;
    private IntPtr _exportButton;
    private IntPtr _cancelButton;
    private GCHandle _selfHandle;
    private bool _updatingOptionControls;
    private bool _includeLineNumberPreference = DefaultIncludeLineNumber;
    private bool _includeTextPreference = true;
    private bool _includeHeadersPreference = true;
    private LogExportRequest? _request;

    /// <param name="onClosed">Runs once, after the window closes. The request is null when nothing will be exported.</param>
    public ExportOptionsWindow(
        IReadOnlyList<LogExportSource> sources,
        int defaultSourceIndex,
        LogExportFormat defaultFormat,
        Action<LogExportRequest?> onClosed)
    {
        ArgumentNullException.ThrowIfNull(sources);
        if (sources.Count == 0)
        {
            throw new ArgumentException("At least one export source is required.", nameof(sources));
        }

        _sources = sources;
        _defaultSourceIndex = Math.Clamp(defaultSourceIndex, 0, sources.Count - 1);
        _defaultFormat = defaultFormat;
        _onClosed = onClosed;
    }

    public IntPtr Hwnd => _hwnd;

    public void Show(IntPtr owner)
    {
        RegisterClass();
        CreateWindow(owner);
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWDEFAULT);
        AuxiliaryWindowRegistry.Register(_hwnd);
        NativeMethods.UpdateWindow(_hwnd);
        NativeMethods.SetFocus(_sourceCombo);
    }

    /// <summary>Handles every message of this window, and returns false for the other windows.</summary>
    public bool TryHandleMessage(NativeMethods.MSG message) => NativeMethods.IsDialogMessageW(_hwnd, ref message);

    internal static bool IsLineNumberOptionEnabled(LogExportFormat format, bool supportsLineNumber) =>
        format != LogExportFormat.Text && supportsLineNumber;

    internal static bool IsHeadersOptionEnabled(LogExportFormat format, bool supportsHeaders) =>
        format != LogExportFormat.Text && supportsHeaders;

    internal static bool IsTextOptionEnabled(LogExportFormat format, bool supportsTextExclusion) =>
        format != LogExportFormat.Text && supportsTextExclusion;

    internal static (
        bool LineNumberEnabled,
        bool LineNumberChecked,
        bool TextEnabled,
        bool TextChecked,
        bool HeadersEnabled,
        bool HeadersChecked) ResolveOptionState(
            LogExportFormat format,
            bool supportsLineNumber,
            bool supportsHeaders,
            bool supportsTextExclusion,
            bool includeLineNumberPreference,
            bool includeTextPreference,
            bool includeHeadersPreference)
    {
        bool lineNumberEnabled = IsLineNumberOptionEnabled(format, supportsLineNumber);
        bool textEnabled = IsTextOptionEnabled(format, supportsTextExclusion);
        bool headersEnabled = IsHeadersOptionEnabled(format, supportsHeaders);
        return (
            lineNumberEnabled,
            lineNumberEnabled && includeLineNumberPreference,
            textEnabled,
            !textEnabled || includeTextPreference,
            headersEnabled,
            headersEnabled && includeHeadersPreference);
    }

    private static void RegisterClass()
    {
        if (s_registered)
        {
            return;
        }

        NativeMethods.WNDCLASSEXW windowClass = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW,
            lpfnWndProc = s_wndProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            hIcon = AppIcon.Big,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = "LogBladeExportOptionsWindow",
            hIconSm = AppIcon.Small
        };

        if (NativeMethods.RegisterClassExW(ref windowClass) == 0)
        {
            throw new InvalidOperationException("RegisterClassExW failed for Export window.");
        }

        s_registered = true;
    }

    private void CreateWindow(IntPtr owner)
    {
        _selfHandle = GCHandle.Alloc(this);
        int style = NativeMethods.WS_OVERLAPPEDWINDOW &
            ~NativeMethods.WS_MINIMIZEBOX &
            ~NativeMethods.WS_MAXIMIZEBOX &
            ~NativeMethods.WS_THICKFRAME;
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            "LogBladeExportOptionsWindow",
            "Export",
            style | NativeMethods.WS_CLIPCHILDREN,
            NativeMethods.CW_USEDEFAULT,
            NativeMethods.CW_USEDEFAULT,
            WindowWidth,
            WindowHeight,
            owner,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            GCHandle.ToIntPtr(_selfHandle));

        if (_hwnd != IntPtr.Zero)
        {
            AppIcon.ApplyToWindow(_hwnd);
            return;
        }

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        throw new InvalidOperationException("CreateWindowExW failed for Export window.");
    }

    private static ExportOptionsWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr pointer = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return pointer == IntPtr.Zero
            ? null
            : (ExportOptionsWindow?)GCHandle.FromIntPtr(pointer).Target;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        ExportOptionsWindow? self = FromHandle(hwnd);
        if (self is not null)
        {
            switch (message)
            {
                case NativeMethods.WM_CREATE:
                    AppTheme.ApplyTopLevelWindow(hwnd);
                    self.OnCreate(hwnd);
                    AppTheme.ApplyChildren(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_CTLCOLOREDIT:
                case NativeMethods.WM_CTLCOLORLISTBOX:
                case NativeMethods.WM_CTLCOLORBTN:
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return AppTheme.HandleControlColor(message, wParam, lParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_ERASEBKGND:
                    return AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_COMMAND:
                    self.OnCommand(wParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_SYSCOMMAND:
                    if (((int)wParam.ToInt64() & 0xFFF0) == NativeMethods.SC_MINIMIZE)
                    {
                        return IntPtr.Zero;
                    }

                    break;
                case NativeMethods.WM_CLOSE:
                    self.Close();
                    return IntPtr.Zero;
                case NativeMethods.WM_DESTROY:
                    self._includeTextHelp?.Dispose();
                    return IntPtr.Zero;
                case NativeMethods.WM_NCDESTROY:
                    AuxiliaryWindowRegistry.Unregister(hwnd);
                    NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
                    self._hwnd = IntPtr.Zero;
                    if (self._selfHandle.IsAllocated)
                    {
                        self._selfHandle.Free();
                    }

                    // A request opens the save dialog, which must wait until the window is gone.
                    if (self._request is null)
                    {
                        self._onClosed(null);
                    }

                    break;
            }
        }

        return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private void OnCreate(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _font = NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT);
        const int labelStyle = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_CENTERIMAGE;
        _sourceLabel = CreateControl("STATIC", "Source", labelStyle, 0);
        _sourceCombo = CreateControl(
            "COMBOBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
                NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWNLIST,
            IdSourceCombo);
        _formatLabel = CreateControl("STATIC", "Format", labelStyle, 0);
        _formatCombo = CreateControl(
            "COMBOBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
                NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWNLIST,
            IdFormatCombo);
        _includeLineNumberCheck = CreateControl(
            "BUTTON",
            "Include line number",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            IdIncludeLineNumber);
        _includeTextCheck = CreateControl(
            "BUTTON",
            "Include text",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            IdIncludeText);
        _includeTextHelp = new ContextHelp(hwnd, _font, string.Empty,
            "In TSV or CSV, you can omit the Text column when the source has capture columns.");
        _includeHeadersCheck = CreateControl(
            "BUTTON",
            "Include headers",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            IdIncludeHeaders);
        _exportButton = CreateControl(
            "BUTTON",
            "Export",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_DEFPUSHBUTTON,
            NativeMethods.IDOK);
        _cancelButton = CreateControl(
            "BUTTON",
            "Cancel",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            NativeMethods.IDCANCEL);

        for (int i = 0; i < _sources.Count; i++)
        {
            NativeMethods.SendMessageW(_sourceCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, _sources[i].Label);
        }

        NativeMethods.SendMessageW(_formatCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, "Text (.log)");
        NativeMethods.SendMessageW(_formatCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, "TSV (.tsv)");
        NativeMethods.SendMessageW(_formatCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, "CSV (.csv)");
        NativeMethods.SendMessageW(_sourceCombo, NativeMethods.CB_SETCURSEL, new IntPtr(_defaultSourceIndex), IntPtr.Zero);
        NativeMethods.SendMessageW(_formatCombo, NativeMethods.CB_SETCURSEL, new IntPtr((int)_defaultFormat), IntPtr.Zero);
        UpdateOptionAvailability();
        Layout();
    }

    private void OnCommand(IntPtr wParam)
    {
        int id = NativeMethods.LowWord(wParam);
        int notification = NativeMethods.HighWord(wParam);
        if ((id == IdSourceCombo || id == IdFormatCombo) && notification == NativeMethods.CBN_SELCHANGE)
        {
            UpdateOptionAvailability();
            return;
        }

        if (!_updatingOptionControls && notification == NativeMethods.BN_CLICKED)
        {
            if (id == IdIncludeLineNumber)
            {
                _includeLineNumberPreference = IsButtonChecked(_includeLineNumberCheck);
                return;
            }

            if (id == IdIncludeHeaders)
            {
                _includeHeadersPreference = IsButtonChecked(_includeHeadersCheck);
                return;
            }

            if (id == IdIncludeText)
            {
                _includeTextPreference = IsButtonChecked(_includeTextCheck);
                return;
            }
        }

        if (notification != NativeMethods.BN_CLICKED)
        {
            return;
        }

        if (id == NativeMethods.IDOK)
        {
            int sourceIndex = GetComboSelection(_sourceCombo);
            int formatIndex = GetComboSelection(_formatCombo);
            if (sourceIndex < 0 || sourceIndex >= _sources.Count ||
                formatIndex < 0 || formatIndex > (int)LogExportFormat.Csv)
            {
                return;
            }

            LogExportFormat format = (LogExportFormat)formatIndex;
            _request = new LogExportRequest(
                sourceIndex,
                new LogExportOptions(
                    format,
                    IsLineNumberOptionEnabled(format, _sources[sourceIndex].SupportsLineNumber) &&
                        IsButtonChecked(_includeLineNumberCheck),
                    IsHeadersOptionEnabled(format, _sources[sourceIndex].SupportsHeaders) &&
                        IsButtonChecked(_includeHeadersCheck),
                    !IsTextOptionEnabled(format, _sources[sourceIndex].SupportsTextExclusion) ||
                        IsButtonChecked(_includeTextCheck)));
            Close();
            _onClosed(_request);
            return;
        }

        if (id == NativeMethods.IDCANCEL)
        {
            Close();
        }
    }

    private void Close()
    {
        // The owner gets its focus back. Destroying the active window can leave no window active.
        if (NativeMethods.GetActiveWindow() == _hwnd)
        {
            NativeMethods.SetActiveWindow(NativeMethods.GetWindow(_hwnd, NativeMethods.GW_OWNER));
        }

        NativeMethods.DestroyWindow(_hwnd);
    }

    private void UpdateOptionAvailability()
    {
        int sourceIndex = GetComboSelection(_sourceCombo);
        int formatIndex = GetComboSelection(_formatCombo);
        if (sourceIndex < 0 || sourceIndex >= _sources.Count ||
            formatIndex < 0 || formatIndex > (int)LogExportFormat.Csv)
        {
            return;
        }

        LogExportFormat format = (LogExportFormat)formatIndex;
        (
            bool lineNumberEnabled,
            bool lineNumberChecked,
            bool textEnabled,
            bool textChecked,
            bool headersEnabled,
            bool headersChecked) = ResolveOptionState(
                format,
                _sources[sourceIndex].SupportsLineNumber,
                _sources[sourceIndex].SupportsHeaders,
                _sources[sourceIndex].SupportsTextExclusion,
                _includeLineNumberPreference,
                _includeTextPreference,
                _includeHeadersPreference);

        _updatingOptionControls = true;
        try
        {
            SetButtonChecked(_includeLineNumberCheck, lineNumberChecked);
            SetButtonChecked(_includeTextCheck, textChecked);
            SetButtonChecked(_includeHeadersCheck, headersChecked);
            NativeMethods.EnableWindow(_includeLineNumberCheck, lineNumberEnabled);
            NativeMethods.EnableWindow(_includeTextCheck, textEnabled);
            NativeMethods.EnableWindow(_includeHeadersCheck, headersEnabled);
        }
        finally
        {
            _updatingOptionControls = false;
        }
    }

    private void Layout()
    {
        if (!NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client))
        {
            return;
        }

        const int margin = 16;
        const int labelWidth = 72;
        const int rowHeight = 26;
        const int gap = 12;
        const int buttonWidth = 88;
        const int buttonHeight = 28;
        int fieldLeft = margin + labelWidth;
        int fieldWidth = Math.Max(120, client.right - fieldLeft - margin);
        int y = 18;

        Move(_sourceLabel, margin, y, labelWidth, rowHeight);
        Move(_sourceCombo, fieldLeft, y, fieldWidth, 180);
        y += rowHeight + gap;
        Move(_formatLabel, margin, y, labelWidth, rowHeight);
        Move(_formatCombo, fieldLeft, y, fieldWidth, 120);
        y += rowHeight + gap;
        Move(_includeLineNumberCheck, fieldLeft, y, 180, rowHeight);
        y += rowHeight + 4;
        const int includeTextWidth = 84;
        Move(_includeTextCheck, fieldLeft, y, includeTextWidth, rowHeight);
        Move(_includeTextHelp?.Target ?? IntPtr.Zero, fieldLeft + includeTextWidth, y, 22, rowHeight);
        y += rowHeight + 4;
        Move(_includeHeadersCheck, fieldLeft, y, 180, rowHeight);

        int buttonTop = Math.Max(y + rowHeight + gap, client.bottom - margin - buttonHeight);
        int cancelLeft = Math.Max(margin, client.right - margin - buttonWidth);
        Move(_cancelButton, cancelLeft, buttonTop, buttonWidth, buttonHeight);
        Move(_exportButton, cancelLeft - gap - buttonWidth, buttonTop, buttonWidth, buttonHeight);
    }

    private IntPtr CreateControl(string className, string text, int style, int id)
    {
        IntPtr hwnd = NativeMethods.CreateWindowExW(
            0,
            className,
            text,
            style,
            0,
            0,
            10,
            10,
            _hwnd,
            new IntPtr(id),
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for Export control.");
        }

        NativeMethods.SendMessageW(hwnd, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        return hwnd;
    }

    private static void Move(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(hwnd, x, y, Math.Max(0, width), Math.Max(0, height), true);
        }
    }

    private static int GetComboSelection(IntPtr hwnd) =>
        NativeMethods.SendMessageW(hwnd, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32();

    private static bool IsButtonChecked(IntPtr hwnd) =>
        NativeMethods.SendMessageW(hwnd, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt32() ==
            NativeMethods.BST_CHECKED;

    private static void SetButtonChecked(IntPtr hwnd, bool checkedState)
    {
        NativeMethods.SendMessageW(
            hwnd,
            NativeMethods.BM_SETCHECK,
            new IntPtr(checkedState ? NativeMethods.BST_CHECKED : NativeMethods.BST_UNCHECKED),
            IntPtr.Zero);
    }
}
