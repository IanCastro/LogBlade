using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class LogBladeGuideWindow : IDisposable
{
    private const string WindowClassName = "LogBladeGuideWindow";
    private const string FeatureListClassName = "LogBladeGuideFeatureList";
    private const int FeatureDescriptionIndent = 12;
    private const int MinimumContentWidth = 400;

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static readonly NativeMethods.WindowProc s_featureListProc = FeatureListProc;
    private static readonly NativeMethods.WindowProc s_childProc = ChildProc;
    private static readonly IntPtr s_childProcPointer = Marshal.GetFunctionPointerForDelegate(s_childProc);
    private static readonly Dictionary<IntPtr, IntPtr> s_childProcedures = new();
    private static bool s_registered;
    private static IntPtr s_richEditModule;

    private readonly Action _onClosed;
    private readonly List<IntPtr> _featureLinks = new();
    private readonly List<IntPtr> _featureDescriptions = new();
    private readonly List<FeatureRow> _featureRows = new();
    private IntPtr _hwnd;
    private IntPtr _pageTitle;
    private IntPtr _featureList;
    private IntPtr _contentEdit;
    private IntPtr _backButton;
    private IntPtr _openFullGuideLink;
    private IntPtr _closeButton;
    private IntPtr _pageOriginLink;
    private IntPtr _headingFont;
    private IntPtr _linkFont;
    private IntPtr _formatDevice;
    private GCHandle _selfHandle;
    private bool _registeredAuxiliary;
    private bool _selectingFullGuideText;
    private int _featureScroll;
    private int _featureScrollX;
    private int _featureContentHeight;
    private int _featureWheelRemainder;
    private GuidePage _page;

    public LogBladeGuideWindow(Action onClosed)
    {
        _onClosed = onClosed;
    }

    public void Show(IntPtr owner)
    {
        if (_hwnd != IntPtr.Zero)
        {
            Activate();
            return;
        }

        RegisterClass();
        CreateWindow(owner);
        AuxiliaryWindowRegistry.Register(_hwnd);
        _registeredAuxiliary = true;
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(_hwnd);
        NativeMethods.SetFocus(_featureLinks[0]);
    }

    public void Activate()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOW);
        NativeMethods.SetActiveWindow(_hwnd);
    }

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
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
            throw new InvalidOperationException("RegisterClassExW failed for LogBlade guide window.");
        }

        wc.lpfnWndProc = s_featureListProc;
        wc.lpszClassName = FeatureListClassName;
        wc.hIcon = wc.hIconSm = IntPtr.Zero;
        if (NativeMethods.RegisterClassExW(ref wc) == 0)
        {
            throw new InvalidOperationException("RegisterClassExW failed for LogBlade guide feature list.");
        }

        s_registered = true;
    }

    private void CreateWindow(IntPtr owner)
    {
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            WindowClassName,
            "LogBlade guide",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~NativeMethods.WS_MINIMIZEBOX) | NativeMethods.WS_CLIPCHILDREN,
            NativeMethods.CW_USEDEFAULT,
            NativeMethods.CW_USEDEFAULT,
            680,
            640,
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

        throw new InvalidOperationException("CreateWindowExW failed for LogBlade guide window.");
    }

    private static LogBladeGuideWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr pointer = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return WindowHandleTarget.Get<LogBladeGuideWindow>(pointer);
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        LogBladeGuideWindow? self = FromHandle(hwnd);
        if (self is not null)
        {
            switch (msg)
            {
                case NativeMethods.WM_CREATE:
                    AppTheme.ApplyTopLevelWindow(hwnd);
                    self.OnCreate(hwnd);
                    AppTheme.ApplyChildren(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_SIZE:
                    self.Layout();
                    return IntPtr.Zero;
                case NativeMethods.WM_MOUSEWHEEL when self._page == GuidePage.KeyFeatures:
                    self.ScrollFeaturesByWheel(NativeMethods.HighWord(wParam));
                    return IntPtr.Zero;
                case NativeMethods.WM_COMMAND:
                    self.OnCommand(lParam, NativeMethods.HighWord(wParam));
                    return IntPtr.Zero;
                case NativeMethods.WM_CTLCOLOREDIT:
                case NativeMethods.WM_CTLCOLORLISTBOX:
                case NativeMethods.WM_CTLCOLORBTN:
                    return AppTheme.HandleControlColor(msg, wParam, lParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return self.OnColorStatic(wParam, lParam);
                case NativeMethods.WM_ERASEBKGND:
                    return AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_SYSCOMMAND:
                    if (((int)wParam.ToInt64() & 0xFFF0) == NativeMethods.SC_MINIMIZE)
                    {
                        return IntPtr.Zero;
                    }

                    break;
                case NativeMethods.WM_NCDESTROY:
                    self.OnNcDestroy(hwnd);
                    break;
            }
        }

        return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private static IntPtr FeatureListProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        IntPtr parent = NativeMethods.GetParent(hwnd);
        if (FromHandle(parent) is LogBladeGuideWindow guide)
        {
            switch (msg)
            {
                case NativeMethods.WM_COMMAND:
                    return NativeMethods.SendMessageW(parent, msg, wParam, lParam);
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return guide.OnColorStatic(wParam, lParam);
                case NativeMethods.WM_ERASEBKGND:
                    return AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_VSCROLL:
                case NativeMethods.WM_HSCROLL:
                    guide.ScrollFeatures(NativeMethods.LowWord(wParam), horizontal: msg == NativeMethods.WM_HSCROLL);
                    return IntPtr.Zero;
                case NativeMethods.WM_MOUSEWHEEL:
                    guide.ScrollFeaturesByWheel(NativeMethods.HighWord(wParam));
                    return IntPtr.Zero;
            }
        }

        return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void OnCreate(IntPtr hwnd)
    {
        _hwnd = hwnd;
        IntPtr font = NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT);
        _headingFont = CreateFont(-26, NativeMethods.FW_BOLD, underline: false);
        _linkFont = CreateFont(-19, NativeMethods.FW_BOLD, underline: true);
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);

        _pageTitle = CreateStatic(hInstance, LogBladeGuideContent.PageTitle);
        NativeMethods.SendMessageW(_pageTitle, NativeMethods.WM_SETFONT, _headingFont, new IntPtr(1));
        _featureList = NativeMethods.CreateWindowExW(
            0, FeatureListClassName, string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_CLIPCHILDREN | NativeMethods.WS_VSCROLL,
            0, 0, 1, 1, hwnd, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (_featureList == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for LogBlade guide feature list.");
        }

        foreach (LogBladeGuideFeature feature in LogBladeGuideContent.Features)
        {
            IntPtr link = NativeMethods.CreateWindowExW(
                0,
                "STATIC",
                feature.Title,
                NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
                NativeMethods.SS_NOTIFY,
                0,
                0,
                1,
                1,
                _featureList,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);
            IntPtr description = CreateStatic(hInstance, feature.Summary, _featureList);
            if (link == IntPtr.Zero || description == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateWindowExW failed for LogBlade guide feature.");
            }

            NativeMethods.SendMessageW(link, NativeMethods.WM_SETFONT, _linkFont, new IntPtr(1));
            NativeMethods.SendMessageW(description, NativeMethods.WM_SETFONT, font, new IntPtr(1));
            _featureLinks.Add(link);
            _featureDescriptions.Add(description);
        }

        EnsureRichEditAvailable();
        _contentEdit = NativeMethods.CreateWindowExW(
            0,
            "RICHEDIT50W",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_TABSTOP | NativeMethods.WS_BORDER |
            NativeMethods.WS_VSCROLL | NativeMethods.WS_HSCROLL |
            NativeMethods.ES_MULTILINE | NativeMethods.ES_READONLY |
            NativeMethods.ES_AUTOVSCROLL,
            0,
            0,
            1,
            1,
            hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        _backButton = CreateButton(hInstance, "Back");
        _openFullGuideLink = CreateLink(hInstance, LogBladeGuideContent.OpenFullGuideText);
        _closeButton = CreateButton(hInstance, "Close");
        if (_contentEdit == IntPtr.Zero ||
            _backButton == IntPtr.Zero ||
            _openFullGuideLink == IntPtr.Zero ||
            _closeButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for LogBlade guide controls.");
        }

        NativeMethods.SendMessageW(_contentEdit, NativeMethods.WM_SETFONT, font, new IntPtr(1));
        AppTheme.ApplyRichEditBackground(_contentEdit);
        NativeMethods.SendMessageW(_backButton, NativeMethods.WM_SETFONT, font, new IntPtr(1));
        NativeMethods.SendMessageW(_openFullGuideLink, NativeMethods.WM_SETFONT, _linkFont, new IntPtr(1));
        NativeMethods.SendMessageW(_closeButton, NativeMethods.WM_SETFONT, font, new IntPtr(1));

        foreach (IntPtr child in GetAllFocusableControls())
        {
            AttachChildSubclass(child);
        }

        ShowPage(GuidePage.KeyFeatures);
    }

    private IntPtr CreateStatic(IntPtr hInstance, string text, IntPtr parent = default)
    {
        return NativeMethods.CreateWindowExW(
            0,
            "STATIC",
            text,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE,
            0,
            0,
            1,
            1,
            parent == IntPtr.Zero ? _hwnd : parent,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
    }

    private IntPtr CreateLink(IntPtr hInstance, string text)
    {
        return NativeMethods.CreateWindowExW(
            0,
            "STATIC",
            text,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
            NativeMethods.SS_NOTIFY,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
    }

    private IntPtr CreateButton(IntPtr hInstance, string text)
    {
        return NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            text,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP |
            NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
    }

    private static void EnsureRichEditAvailable()
    {
        if (s_richEditModule != IntPtr.Zero)
        {
            return;
        }

        s_richEditModule = NativeMethods.LoadLibraryW("Msftedit.dll");
        if (s_richEditModule == IntPtr.Zero)
        {
            throw new InvalidOperationException("LoadLibraryW failed for Msftedit.dll.");
        }
    }

    private void OnCommand(IntPtr control, int notification)
    {
        if (notification != NativeMethods.BN_CLICKED)
        {
            return;
        }

        int featureIndex = _featureLinks.IndexOf(control);
        if (featureIndex >= 0)
        {
            _pageOriginLink = control;
            ShowFeature(featureIndex);
            return;
        }

        if (control == _backButton)
        {
            if (_page != GuidePage.KeyFeatures)
            {
                ShowPage(GuidePage.KeyFeatures);
                NativeMethods.SetFocus(CanFocus(_pageOriginLink) ? _pageOriginLink : FindFocusableFeature(0, 1));
            }

            return;
        }

        if (control == _openFullGuideLink)
        {
            _pageOriginLink = control;
            NativeMethods.SetWindowTextW(_pageTitle, "Full guide");
            SetRichText(
                LogBladeGuideContent.FullText,
                LogBladeGuideContent.FullGuideHeadings);
            ShowPage(GuidePage.FullGuide);
            NativeMethods.SetFocus(_contentEdit);
            return;
        }

        if (control == _closeButton)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }

    private void ShowFeature(int index)
    {
        LogBladeGuideFeature feature = LogBladeGuideContent.Features[index];
        NativeMethods.SetWindowTextW(_pageTitle, feature.Title);
        SetRichText(feature.Details, Array.Empty<string>());
        ShowPage(GuidePage.FeatureDetails);
        NativeMethods.SetFocus(_contentEdit);
    }

    private void SetRichText(string value, IReadOnlyList<string> headings)
    {
        string text = MultilineEditText.Normalize(value);
        NativeMethods.SetWindowTextW(_contentEdit, text);
        ApplyAllTextColor();

        int searchStart = 0;
        for (int i = 0; i < headings.Count; i++)
        {
            string heading = headings[i];
            NativeMethods.CHARRANGE headingRange = FindRichText(heading, searchStart);
            int headingStart = headingRange.cpMin;
            if (headingStart < 0)
            {
                continue;
            }

            NativeMethods.SendMessageW(
                _contentEdit,
                NativeMethods.EM_SETSEL,
                new IntPtr(headingStart),
                new IntPtr(headingRange.cpMax));
            ApplySelectionFormat(i == 0 ? 360 : 280);
            searchStart = headingRange.cpMax;
        }

        NativeMethods.SendMessageW(
            _contentEdit,
            NativeMethods.EM_SETSEL,
            IntPtr.Zero,
            IntPtr.Zero);
    }

    private NativeMethods.CHARRANGE FindRichText(string value, int searchStart)
    {
        IntPtr valuePointer = Marshal.StringToHGlobalUni(value);
        IntPtr findPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.FINDTEXTEXW>());
        try
        {
            NativeMethods.FINDTEXTEXW find = new()
            {
                chrg = new NativeMethods.CHARRANGE
                {
                    cpMin = searchStart,
                    cpMax = -1
                },
                lpstrText = valuePointer,
                chrgText = new NativeMethods.CHARRANGE
                {
                    cpMin = -1,
                    cpMax = -1
                }
            };
            Marshal.StructureToPtr(find, findPointer, fDeleteOld: false);
            NativeMethods.SendMessageW(
                _contentEdit,
                NativeMethods.EM_FINDTEXTEXW,
                new IntPtr(NativeMethods.FR_DOWN),
                findPointer);
            return Marshal.PtrToStructure<NativeMethods.FINDTEXTEXW>(findPointer).chrgText;
        }
        finally
        {
            Marshal.FreeHGlobal(findPointer);
            Marshal.FreeHGlobal(valuePointer);
        }
    }

    private void ApplySelectionFormat(int heightTwips)
    {
        NativeMethods.CHARFORMATW format = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.CHARFORMATW>(),
            dwMask = NativeMethods.CFM_BOLD | NativeMethods.CFM_SIZE,
            dwEffects = NativeMethods.CFE_BOLD,
            yHeight = heightTwips,
            szFaceName = string.Empty
        };
        IntPtr formatPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.CHARFORMATW>());
        try
        {
            Marshal.StructureToPtr(format, formatPointer, fDeleteOld: false);
            NativeMethods.SendMessageW(
                _contentEdit,
                NativeMethods.EM_SETCHARFORMAT,
                new IntPtr(NativeMethods.SCF_SELECTION),
                formatPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(formatPointer);
        }
    }

    private void ApplyAllTextColor()
    {
        NativeMethods.SendMessageW(
            _contentEdit,
            NativeMethods.EM_SETSEL,
            IntPtr.Zero,
            new IntPtr(-1));
        NativeMethods.CHARFORMATW format = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.CHARFORMATW>(),
            dwMask = NativeMethods.CFM_COLOR,
            crTextColor = AppTheme.TextColor,
            szFaceName = string.Empty
        };
        IntPtr formatPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.CHARFORMATW>());
        try
        {
            Marshal.StructureToPtr(format, formatPointer, fDeleteOld: false);
            NativeMethods.SendMessageW(
                _contentEdit,
                NativeMethods.EM_SETCHARFORMAT,
                new IntPtr(NativeMethods.SCF_SELECTION),
                formatPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(formatPointer);
        }
    }

    private void ShowPage(GuidePage page)
    {
        _page = page;
        _selectingFullGuideText = false;
        bool showFeatures = page == GuidePage.KeyFeatures;
        if (showFeatures)
        {
            NativeMethods.SetWindowTextW(_pageTitle, LogBladeGuideContent.PageTitle);
        }

        NativeMethods.ShowWindow(_featureList, showFeatures ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        NativeMethods.ShowWindow(_contentEdit, showFeatures ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
        NativeMethods.ShowWindow(_backButton, showFeatures ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
        NativeMethods.ShowWindow(_openFullGuideLink, showFeatures ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        Layout();
    }

    private void Layout()
    {
        if (_hwnd == IntPtr.Zero || _closeButton == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        IntPtr hdc = NativeMethods.GetDC(_hwnd);
        try
        {
            LayoutPage(client, hdc);
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                NativeMethods.ReleaseDC(_hwnd, hdc);
            }
        }
    }

    private void LayoutPage(NativeMethods.RECT client, IntPtr hdc)
    {
        const int margin = 12;
        const int gap = 8;
        const int buttonHeight = 28;
        const int closeWidth = 88;
        const int backWidth = 88;
        const int fullGuideWidth = 180;
        int insetX = Math.Min(margin, client.right / 8);
        int insetY = Math.Min(margin, client.bottom / 8);
        int width = Math.Max(0, client.right - insetX * 2);
        bool showFeatures = _page == GuidePage.KeyFeatures;
        int leftIdealWidth = showFeatures ? fullGuideWidth : backWidth;
        bool stacked = width < leftIdealWidth + closeWidth + gap;
        int leftWidth = stacked ? width : leftIdealWidth;
        int leftHeight = showFeatures
            ? MeasureWrappedText(hdc, LogBladeGuideContent.OpenFullGuideText, _linkFont, leftWidth, buttonHeight)
            : buttonHeight;
        int footerBottom = Math.Max(0, client.bottom - insetY);
        int closeHeight = Math.Min(footerBottom, buttonHeight);
        int closeTop = stacked ? footerBottom - closeHeight : Math.Max(0, footerBottom - Math.Max(leftHeight, closeHeight));
        int leftBottom = stacked ? Math.Max(0, closeTop - gap) : footerBottom;
        int footerTop = Math.Max(0, leftBottom - leftHeight);
        var title = new StringBuilder(NativeMethods.GetWindowTextLengthW(_pageTitle) + 1);
        NativeMethods.GetWindowTextW(_pageTitle, title, title.Capacity);
        int titleHeight = Math.Min(Math.Max(0, footerTop - insetY),
            MeasureWrappedText(hdc, title.ToString(), _headingFont, width, 34));
        int bodyTop = Math.Min(footerTop, insetY + titleHeight + gap);
        int bodyHeight = Math.Max(0, footerTop - gap - bodyTop);

        NativeMethods.MoveWindow(_pageTitle, insetX, insetY, width, titleHeight, true);
        if (showFeatures)
        {
            NativeMethods.MoveWindow(_featureList, insetX, bodyTop, width, bodyHeight, false);
            LayoutFeatureRows(hdc);
        }
        else
        {
            LayoutGuideText(insetX, bodyTop, width, bodyHeight, hdc);
        }

        NativeMethods.MoveWindow(showFeatures ? _openFullGuideLink : _backButton,
            insetX, footerTop, leftWidth, leftBottom - footerTop, true);
        int closeButtonWidth = stacked ? width : closeWidth;
        NativeMethods.MoveWindow(_closeButton, insetX + width - closeButtonWidth, closeTop,
            closeButtonWidth, closeHeight, true);
    }

    private void LayoutGuideText(int left, int top, int width, int height, IntPtr hdc)
    {
        NativeMethods.POINT scrollPosition = default;
        NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref scrollPosition);
        NativeMethods.MoveWindow(_contentEdit, left, top, width, height, true);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (_formatDevice == IntPtr.Zero)
        {
            _formatDevice = NativeMethods.CreateCompatibleDC(hdc);
        }

        IntPtr device = _formatDevice != IntPtr.Zero ? _formatDevice : hdc;
        if (device == IntPtr.Zero)
        {
            return;
        }

        int dpi = Math.Max(1, NativeMethods.GetDeviceCaps(device, NativeMethods.LOGPIXELSX));
        int maxHorizontalOffset = 0;
        // Changing wrapping can reveal the vertical scrollbar and change the usable width.
        for (int pass = 0; pass < 3; pass++)
        {
            NativeMethods.GetClientRect(_contentEdit, out NativeMethods.RECT client);
            NativeMethods.RECT formattingRect = default;
            NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_GETRECT, IntPtr.Zero, ref formattingRect);
            int availableWidth = Math.Max(1, Math.Min(client.right, formattingRect.right) - formattingRect.left);
            int wrapWidth = Math.Max(MinimumContentWidth, availableWidth);
            int widthTwips = (int)((wrapWidth * 1440L + dpi / 2) / dpi);
            NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_SETTARGETDEVICE, device, new IntPtr(widthTwips));
            maxHorizontalOffset = wrapWidth - availableWidth;
            SetHorizontalScrollbar(_contentEdit, maxHorizontalOffset > 0);

            NativeMethods.GetClientRect(_contentEdit, out NativeMethods.RECT updated);
            if (updated.right == client.right)
            {
                break;
            }
        }

        scrollPosition.x = Math.Clamp(scrollPosition.x, 0, maxHorizontalOffset);
        NativeMethods.POINT updatedScroll = default;
        NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_GETSCROLLPOS, IntPtr.Zero, ref updatedScroll);
        if (updatedScroll.x != scrollPosition.x || updatedScroll.y != scrollPosition.y)
        {
            NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_SETSCROLLPOS, IntPtr.Zero, ref scrollPosition);
        }
    }

    private static bool HasHorizontalScrollbar(IntPtr window) =>
        (NativeMethods.GetWindowLongPtrW(window, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.WS_HSCROLL) != 0;

    private static void SetHorizontalScrollbar(IntPtr window, bool visible)
    {
        if (HasHorizontalScrollbar(window) != visible)
        {
            NativeMethods.ShowScrollBar(window, NativeMethods.SB_HORZ, visible);
        }
    }

    private static int MeasureWrappedText(IntPtr hdc, string text, IntPtr font, int width, int minimum)
    {
        if (hdc == IntPtr.Zero || width <= 0)
        {
            return minimum;
        }

        IntPtr previous = NativeMethods.SelectObject(hdc, font);
        NativeMethods.RECT rect = new() { right = width };
        int height = NativeMethods.DrawTextW(hdc, text, text.Length, ref rect,
            NativeMethods.DT_CALCRECT | NativeMethods.DT_WORDBREAK | NativeMethods.DT_NOPREFIX);
        if (previous != IntPtr.Zero)
        {
            NativeMethods.SelectObject(hdc, previous);
        }

        return Math.Max(minimum, height);
    }

    private void LayoutFeatureRows(IntPtr hdc)
    {
        NativeMethods.GetClientRect(_featureList, out NativeMethods.RECT client);
        SetHorizontalScrollbar(_featureList, client.right < MinimumContentWidth);
        NativeMethods.GetClientRect(_featureList, out client);
        int layoutWidth = Math.Max(MinimumContentWidth, client.right);
        IntPtr descriptionFont = NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT);
        int top = 0;
        _featureRows.Clear();
        foreach (LogBladeGuideFeature feature in LogBladeGuideContent.Features)
        {
            int linkHeight = MeasureWrappedText(hdc, feature.Title, _linkFont, layoutWidth, 28);
            int descriptionHeight = MeasureWrappedText(hdc, feature.Summary, descriptionFont,
                layoutWidth - FeatureDescriptionIndent, 20);
            var row = new FeatureRow(top, linkHeight, descriptionHeight);
            _featureRows.Add(row);
            top = row.Bottom + 8;
        }

        _featureContentHeight = _featureRows.Count == 0 ? 0 : _featureRows[^1].Bottom;
        _featureScroll = Math.Clamp(_featureScroll, 0, Math.Max(0, _featureContentHeight - Math.Max(1, client.bottom)));
        _featureScrollX = Math.Clamp(_featureScrollX, 0, Math.Max(0, MinimumContentWidth - Math.Max(1, client.right)));
        PositionFeatureRows(client);
        EnsureFeatureVisible(NativeMethods.GetFocus());
    }

    private void PositionFeatureRows(NativeMethods.RECT client)
    {
        int layoutWidth = Math.Max(MinimumContentWidth, client.right);
        for (int i = 0; i < _featureRows.Count; i++)
        {
            FeatureRow row = _featureRows[i];
            int top = row.Top - _featureScroll;
            NativeMethods.MoveWindow(_featureLinks[i], -_featureScrollX, top, layoutWidth, row.LinkHeight, false);
            NativeMethods.MoveWindow(_featureDescriptions[i], FeatureDescriptionIndent - _featureScrollX, top + row.LinkHeight,
                layoutWidth - FeatureDescriptionIndent, row.DescriptionHeight, false);
        }

        UpdateFeatureScrollbar(NativeMethods.SB_VERT, _featureContentHeight, client.bottom, _featureScroll);
        if (layoutWidth > client.right)
        {
            UpdateFeatureScrollbar(NativeMethods.SB_HORZ, layoutWidth, client.right, _featureScrollX);
        }

        NativeMethods.RedrawWindow(_featureList, IntPtr.Zero, IntPtr.Zero,
            NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_ERASE | NativeMethods.RDW_ALLCHILDREN);
    }

    private void UpdateFeatureScrollbar(int axis, int extent, int visible, int position)
    {
        NativeMethods.SCROLLINFO scroll = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
            fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS | NativeMethods.SIF_DISABLENOSCROLL,
            nMax = Math.Max(0, extent - 1),
            nPage = (uint)Math.Max(1, visible),
            nPos = position
        };
        NativeMethods.SetScrollInfo(_featureList, axis, ref scroll, true);
    }

    private void ScrollFeatures(int command, bool horizontal)
    {
        NativeMethods.GetClientRect(_featureList, out NativeMethods.RECT client);
        int axis = horizontal ? NativeMethods.SB_HORZ : NativeMethods.SB_VERT;
        int current = horizontal ? _featureScrollX : _featureScroll;
        int page = horizontal ? client.right : client.bottom;
        int extent = horizontal ? MinimumContentWidth : _featureContentHeight;
        int next = command switch
        {
            NativeMethods.SB_LINEUP => current - 20,
            NativeMethods.SB_LINEDOWN => current + 20,
            NativeMethods.SB_PAGEUP => current - page,
            NativeMethods.SB_PAGEDOWN => current + page,
            NativeMethods.SB_TOP => 0,
            NativeMethods.SB_BOTTOM => extent,
            NativeMethods.SB_THUMBPOSITION or NativeMethods.SB_THUMBTRACK => GetFeatureTrackPosition(axis, current),
            _ => current
        };
        SetFeatureScroll(horizontal ? next : _featureScrollX, horizontal ? _featureScroll : next, client);
    }

    private int GetFeatureTrackPosition(int axis, int current)
    {
        NativeMethods.SCROLLINFO scroll = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
            fMask = NativeMethods.SIF_TRACKPOS
        };
        return NativeMethods.GetScrollInfo(_featureList, axis, ref scroll)
            ? scroll.nTrackPos
            : current;
    }

    private void ScrollFeaturesByWheel(int delta)
    {
        _featureWheelRemainder += delta;
        int notches = _featureWheelRemainder / NativeMethods.WHEEL_DELTA;
        _featureWheelRemainder %= NativeMethods.WHEEL_DELTA;
        if (notches != 0)
        {
            NativeMethods.GetClientRect(_featureList, out NativeMethods.RECT client);
            SetFeatureScroll(_featureScrollX, _featureScroll - notches * 60, client);
        }
    }

    private void EnsureFeatureVisible(IntPtr control)
    {
        int index = _featureLinks.IndexOf(control);
        if (_page != GuidePage.KeyFeatures || index < 0 || index >= _featureRows.Count)
        {
            return;
        }

        NativeMethods.GetClientRect(_featureList, out NativeMethods.RECT client);
        if (client.bottom > 0)
        {
            FeatureRow row = _featureRows[index];
            int bottom = row.Top + Math.Min(client.bottom, row.Bottom - row.Top);
            int offset = Math.Clamp(_featureScroll, bottom - client.bottom, row.Top);
            SetFeatureScroll(_featureScrollX, offset, client);
        }
    }

    private void SetFeatureScroll(int x, int y, NativeMethods.RECT client)
    {
        int nextX = Math.Clamp(x, 0, Math.Max(0, MinimumContentWidth - Math.Max(1, client.right)));
        int nextY = Math.Clamp(y, 0, Math.Max(0, _featureContentHeight - Math.Max(1, client.bottom)));
        if (_featureScrollX != nextX || _featureScroll != nextY)
        {
            _featureScrollX = nextX;
            _featureScroll = nextY;
            PositionFeatureRows(client);
        }
    }

    private IntPtr OnColorStatic(IntPtr hdc, IntPtr control)
    {
        NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        if (_featureLinks.Contains(control) || control == _openFullGuideLink)
        {
            int color = AppTheme.IsKeyboardFocusVisible(control)
                ? AppTheme.LinkFocusColor
                : AppTheme.LinkColor;
            NativeMethods.SetTextColor(hdc, color);
            return AppTheme.SurfaceBrush;
        }

        if (_featureDescriptions.Contains(control))
        {
            NativeMethods.SetTextColor(hdc, AppTheme.SecondaryTextColor);
            return AppTheme.SurfaceBrush;
        }

        NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
        return AppTheme.SurfaceBrush;
    }

    private void FocusNext(IntPtr current, bool reverse)
    {
        IReadOnlyList<IntPtr> controls = GetVisibleFocusableControls();
        if (controls.Count == 0)
        {
            return;
        }

        int currentIndex = -1;
        for (int i = 0; i < controls.Count; i++)
        {
            if (controls[i] == current)
            {
                currentIndex = i;
                break;
            }
        }

        int nextIndex = currentIndex < 0
            ? 0
            : (currentIndex + (reverse ? -1 : 1) + controls.Count) % controls.Count;
        FocusFromKeyboard(controls[nextIndex]);
    }

    private bool TryHandleFullGuideTextKey(int key, bool repeated)
    {
        if (key == NativeMethods.VK_RETURN && !HasNavigationModifier())
        {
            if (!repeated)
            {
                _selectingFullGuideText = !_selectingFullGuideText;
                if (_selectingFullGuideText)
                {
                    IntPtr firstLine = NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_GETFIRSTVISIBLELINE,
                        IntPtr.Zero, IntPtr.Zero);
                    IntPtr start = NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_LINEINDEX, firstLine, IntPtr.Zero);
                    if (start.ToInt64() >= 0)
                    {
                        NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_SETSEL, start, start);
                    }
                }
            }

            return true;
        }

        if (key == NativeMethods.VK_ESCAPE && (_selectingFullGuideText || repeated))
        {
            _selectingFullGuideText = false;
            return true;
        }

        if (_selectingFullGuideText)
        {
            return false;
        }

        if (key is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT)
        {
            if (!HasNavigationModifier() && HasHorizontalScrollbar(_contentEdit))
            {
                int command = key == NativeMethods.VK_LEFT ? NativeMethods.SB_LINELEFT : NativeMethods.SB_LINERIGHT;
                NativeMethods.SendMessageW(_contentEdit, NativeMethods.WM_HSCROLL, new IntPtr(command), IntPtr.Zero);
            }

            return true;
        }

        int scroll = key switch
        {
            NativeMethods.VK_UP => NativeMethods.SB_LINEUP,
            NativeMethods.VK_DOWN => NativeMethods.SB_LINEDOWN,
            NativeMethods.VK_PRIOR => NativeMethods.SB_PAGEUP,
            NativeMethods.VK_NEXT => NativeMethods.SB_PAGEDOWN,
            _ => -1
        };
        if (scroll >= 0)
        {
            if (!HasNavigationModifier())
            {
                NativeMethods.SendMessageW(_contentEdit, NativeMethods.EM_SCROLL, new IntPtr(scroll), IntPtr.Zero);
            }

            return true;
        }

        return key is NativeMethods.VK_HOME or NativeMethods.VK_END;
    }

    private bool TryHandleNavigationKey(IntPtr control, int key, bool repeated)
    {
        if (key is not (NativeMethods.VK_BACK or NativeMethods.VK_RETURN or NativeMethods.VK_LEFT or
                NativeMethods.VK_RIGHT or NativeMethods.VK_UP or NativeMethods.VK_DOWN) || HasNavigationModifier())
        {
            return false;
        }

        if (key == NativeMethods.VK_BACK)
        {
            if (!repeated && _page != GuidePage.KeyFeatures)
            {
                ActivateFromKeyboard(_backButton);
            }

            return true;
        }

        if (key == NativeMethods.VK_RETURN)
        {
            if (control == _contentEdit)
            {
                return false;
            }

            if (!repeated && CanFocus(control))
            {
                ActivateFromKeyboard(control);
            }

            return true;
        }

        if (control == _contentEdit)
        {
            return false;
        }

        bool showFeatures = _page == GuidePage.KeyFeatures;
        IntPtr leftFooter = showFeatures ? _openFullGuideLink : _backButton;
        IntPtr target = IntPtr.Zero;
        if (control == leftFooter || control == _closeButton)
        {
            target = key switch
            {
                NativeMethods.VK_LEFT when control == _closeButton => leftFooter,
                NativeMethods.VK_RIGHT when control == leftFooter => _closeButton,
                NativeMethods.VK_UP => showFeatures ? FindFocusableFeature(_featureLinks.Count - 1, -1) : _contentEdit,
                _ => IntPtr.Zero
            };
        }
        else if (showFeatures && key is (NativeMethods.VK_UP or NativeMethods.VK_DOWN))
        {
            int step = key == NativeMethods.VK_UP ? -1 : 1;
            int index = _featureLinks.IndexOf(control);
            if (index >= 0)
            {
                target = FindFocusableFeature(index + step, step);
                if (target == IntPtr.Zero && step > 0)
                {
                    target = _openFullGuideLink;
                }
            }
        }

        if (CanFocus(target))
        {
            FocusFromKeyboard(target);
        }

        return true;
    }

    private IntPtr FindFocusableFeature(int index, int step)
    {
        for (int i = index; i >= 0 && i < _featureLinks.Count; i += step)
        {
            if (CanFocus(_featureLinks[i]))
            {
                return _featureLinks[i];
            }
        }

        return IntPtr.Zero;
    }

    private void FocusFromKeyboard(IntPtr target)
    {
        AppTheme.ShowKeyboardFocusCues(_hwnd);
        NativeMethods.SetFocus(target);
    }

    private void ActivateFromKeyboard(IntPtr control)
    {
        AppTheme.ShowKeyboardFocusCues(_hwnd);
        NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_COMMAND, IntPtr.Zero, control);
    }

    private static bool CanFocus(IntPtr control) =>
        control != IntPtr.Zero && NativeMethods.IsWindowVisible(control) && NativeMethods.IsWindowEnabled(control);

    private static bool IsKeyDown(int key) => (NativeMethods.GetKeyState(key) & 0x8000) != 0;

    private static bool HasNavigationModifier() =>
        IsKeyDown(NativeMethods.VK_CONTROL) || IsKeyDown(NativeMethods.VK_SHIFT) || IsKeyDown(NativeMethods.VK_MENU);

    private IReadOnlyList<IntPtr> GetAllFocusableControls()
    {
        List<IntPtr> controls = new(_featureLinks);
        controls.Add(_contentEdit);
        controls.Add(_backButton);
        controls.Add(_openFullGuideLink);
        controls.Add(_closeButton);
        return controls;
    }

    private IReadOnlyList<IntPtr> GetVisibleFocusableControls()
    {
        List<IntPtr> controls = new();
        if (_page == GuidePage.KeyFeatures)
        {
            controls.AddRange(_featureLinks);
            controls.Add(_openFullGuideLink);
        }
        else
        {
            controls.Add(_contentEdit);
            controls.Add(_backButton);
        }

        controls.Add(_closeButton);
        controls.RemoveAll(control => !CanFocus(control));
        return controls;
    }

    private bool IsLink(IntPtr hwnd) =>
        hwnd == _openFullGuideLink || _featureLinks.Contains(hwnd);

    private static IntPtr CreateFont(int height, int weight, bool underline)
    {
        return NativeMethods.CreateFontW(
            height,
            0,
            0,
            0,
            weight,
            0,
            underline ? 1u : 0u,
            0,
            NativeMethods.DEFAULT_CHARSET,
            NativeMethods.OUT_DEFAULT_PRECIS,
            NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeMethods.CLEARTYPE_QUALITY,
            0,
            "Segoe UI");
    }

    private void OnNcDestroy(IntPtr hwnd)
    {
        if (_registeredAuxiliary)
        {
            AuxiliaryWindowRegistry.Unregister(hwnd);
            _registeredAuxiliary = false;
        }

        NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
        _hwnd = IntPtr.Zero;
        _pageTitle = IntPtr.Zero;
        _featureList = IntPtr.Zero;
        _contentEdit = IntPtr.Zero;
        _backButton = IntPtr.Zero;
        _openFullGuideLink = IntPtr.Zero;
        _closeButton = IntPtr.Zero;
        _pageOriginLink = IntPtr.Zero;
        _featureLinks.Clear();
        _featureDescriptions.Clear();
        _featureRows.Clear();
        _featureScrollX = _featureScroll = _featureContentHeight = _featureWheelRemainder = 0;
        _selectingFullGuideText = false;
        if (_headingFont != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_headingFont);
            _headingFont = IntPtr.Zero;
        }

        if (_linkFont != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_linkFont);
            _linkFont = IntPtr.Zero;
        }

        if (_formatDevice != IntPtr.Zero)
        {
            NativeMethods.DeleteDC(_formatDevice);
            _formatDevice = IntPtr.Zero;
        }

        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        _onClosed();
    }

    private static void AttachChildSubclass(IntPtr hwnd)
    {
        IntPtr originalProc = NativeMethods.SetWindowLongPtrW(
            hwnd,
            NativeMethods.GWLP_WNDPROC,
            s_childProcPointer);
        lock (s_childProcedures)
        {
            s_childProcedures[hwnd] = originalProc;
        }
    }

    private static IntPtr ChildProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        IntPtr originalProc;
        lock (s_childProcedures)
        {
            if (!s_childProcedures.TryGetValue(hwnd, out originalProc))
            {
                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            }
        }

        IntPtr parent = NativeMethods.GetParent(hwnd);
        LogBladeGuideWindow? window = FromHandle(parent) ?? FromHandle(NativeMethods.GetParent(parent));
        if (msg == NativeMethods.WM_SETFOCUS)
        {
            window?.EnsureFeatureVisible(hwnd);
        }
        else if (msg == NativeMethods.WM_KILLFOCUS && window is not null && hwnd == window._contentEdit)
        {
            window._selectingFullGuideText = false;
        }

        if (msg is (NativeMethods.WM_SETFOCUS or NativeMethods.WM_KILLFOCUS or NativeMethods.WM_UPDATEUISTATE) &&
            window?.IsLink(hwnd) == true)
        {
            NativeMethods.InvalidateRect(hwnd, IntPtr.Zero, false);
        }

        if (msg == NativeMethods.WM_SETCURSOR && window?.IsLink(hwnd) == true)
        {
            NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_HAND));
            return new IntPtr(1);
        }

        if (msg == NativeMethods.WM_KEYDOWN)
        {
            int key = wParam.ToInt32();
            bool repeated = (lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) != 0;
            if (window?._page == GuidePage.FullGuide && hwnd == window._contentEdit &&
                window.TryHandleFullGuideTextKey(key, repeated))
            {
                return IntPtr.Zero;
            }

            if (window?.TryHandleNavigationKey(hwnd, key, repeated) == true)
            {
                return IntPtr.Zero;
            }

            if (key == NativeMethods.VK_TAB && window is not null)
            {
                window._selectingFullGuideText = false;
                window.FocusNext(hwnd, IsKeyDown(NativeMethods.VK_SHIFT));
                return IntPtr.Zero;
            }

            if (key == NativeMethods.VK_SPACE && window?.IsLink(hwnd) == true)
            {
                NativeMethods.PostMessageW(
                    window._hwnd,
                    NativeMethods.WM_COMMAND,
                    IntPtr.Zero,
                    hwnd);
                return IntPtr.Zero;
            }

            if (key == NativeMethods.VK_ESCAPE && window is not null)
            {
                NativeMethods.PostMessageW(
                    window._hwnd,
                    NativeMethods.WM_CLOSE,
                    IntPtr.Zero,
                    IntPtr.Zero);
                return IntPtr.Zero;
            }

            if (hwnd == window?._contentEdit &&
                key == NativeMethods.VK_A &&
                IsKeyDown(NativeMethods.VK_CONTROL))
            {
                NativeMethods.SendMessageW(hwnd, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
                return IntPtr.Zero;
            }
        }

        if (msg == NativeMethods.WM_CHAR && window is not null && !HasNavigationModifier() &&
            (wParam == new IntPtr(NativeMethods.VK_BACK) ||
                (wParam == new IntPtr(NativeMethods.VK_RETURN) &&
                    (hwnd != window._contentEdit || window._page == GuidePage.FullGuide))))
        {
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WM_NCDESTROY)
        {
            lock (s_childProcedures)
            {
                s_childProcedures.Remove(hwnd);
            }

            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_WNDPROC, originalProc);
        }

        return originalProc == IntPtr.Zero
            ? NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam)
            : NativeMethods.CallWindowProcW(originalProc, hwnd, msg, wParam, lParam);
    }

    private readonly record struct FeatureRow(int Top, int LinkHeight, int DescriptionHeight)
    {
        public int Bottom => Top + LinkHeight + DescriptionHeight;
    }

    private enum GuidePage
    {
        KeyFeatures,
        FeatureDetails,
        FullGuide
    }
}
