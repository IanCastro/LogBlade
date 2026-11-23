using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class LogBladeGuideWindow : IDisposable
{
    private const int MinimumWidth = 560;
    private const int MinimumHeight = 540;
    private const string WindowClassName = "LogBladeGuideWindow";

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static readonly NativeMethods.WindowProc s_childProc = ChildProc;
    private static readonly IntPtr s_childProcPointer = Marshal.GetFunctionPointerForDelegate(s_childProc);
    private static readonly Dictionary<IntPtr, IntPtr> s_childProcedures = new();
    private static bool s_registered;
    private static IntPtr s_richEditModule;

    private readonly Action _onClosed;
    private readonly List<IntPtr> _featureLinks = new();
    private readonly List<IntPtr> _featureDescriptions = new();
    private IntPtr _hwnd;
    private IntPtr _pageTitle;
    private IntPtr _contentEdit;
    private IntPtr _backButton;
    private IntPtr _openFullGuideLink;
    private IntPtr _closeButton;
    private IntPtr _headingFont;
    private IntPtr _linkFont;
    private GCHandle _selfHandle;
    private bool _registeredAuxiliary;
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
        return pointer == IntPtr.Zero
            ? null
            : (LogBladeGuideWindow?)GCHandle.FromIntPtr(pointer).Target;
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
                case NativeMethods.WM_GETMINMAXINFO:
                    SetMinimumSize(lParam);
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

    private void OnCreate(IntPtr hwnd)
    {
        _hwnd = hwnd;
        IntPtr font = NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT);
        _headingFont = CreateFont(-26, NativeMethods.FW_BOLD, underline: false);
        _linkFont = CreateFont(-19, NativeMethods.FW_BOLD, underline: true);
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);

        _pageTitle = CreateStatic(hInstance, LogBladeGuideContent.PageTitle);
        NativeMethods.SendMessageW(_pageTitle, NativeMethods.WM_SETFONT, _headingFont, new IntPtr(1));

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
                hwnd,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);
            IntPtr description = CreateStatic(hInstance, feature.Summary);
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
            NativeMethods.WS_HSCROLL | NativeMethods.WS_VSCROLL |
            NativeMethods.ES_MULTILINE | NativeMethods.ES_READONLY |
            NativeMethods.ES_AUTOHSCROLL | NativeMethods.ES_AUTOVSCROLL,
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

    private IntPtr CreateStatic(IntPtr hInstance, string text)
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
            _hwnd,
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
            ShowFeature(featureIndex);
            return;
        }

        if (control == _backButton)
        {
            ShowPage(GuidePage.KeyFeatures);
            NativeMethods.SetFocus(_featureLinks[0]);
            return;
        }

        if (control == _openFullGuideLink)
        {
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
        bool showFeatures = page == GuidePage.KeyFeatures;
        if (showFeatures)
        {
            NativeMethods.SetWindowTextW(_pageTitle, LogBladeGuideContent.PageTitle);
        }

        for (int i = 0; i < _featureLinks.Count; i++)
        {
            NativeMethods.ShowWindow(_featureLinks[i], showFeatures ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
            NativeMethods.ShowWindow(_featureDescriptions[i], showFeatures ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        NativeMethods.ShowWindow(_contentEdit, showFeatures ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
        NativeMethods.ShowWindow(_backButton, showFeatures ? NativeMethods.SW_HIDE : NativeMethods.SW_SHOW);
        NativeMethods.ShowWindow(_openFullGuideLink, showFeatures ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        Layout();
    }

    private void Layout()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        const int margin = 12;
        const int gap = 8;
        const int titleHeight = 34;
        const int buttonHeight = 28;
        const int closeWidth = 88;
        const int backWidth = 88;
        const int fullGuideWidth = 180;
        int footerTop = Math.Max(margin, client.bottom - margin - buttonHeight);

        NativeMethods.MoveWindow(
            _pageTitle,
            margin,
            margin,
            Math.Max(0, client.right - (margin * 2)),
            titleHeight,
            true);

        if (_page == GuidePage.KeyFeatures)
        {
            int top = margin + titleHeight + gap;
            int availableHeight = Math.Max(0, footerTop - gap - top);
            int itemHeight = _featureLinks.Count == 0
                ? 0
                : Math.Max(56, availableHeight / _featureLinks.Count);
            int featureLinkHeight = 28;

            for (int i = 0; i < _featureLinks.Count; i++)
            {
                NativeMethods.MoveWindow(
                    _featureLinks[i],
                    margin,
                    top,
                    Math.Max(0, client.right - (margin * 2)),
                    featureLinkHeight,
                    true);
                NativeMethods.MoveWindow(
                    _featureDescriptions[i],
                    margin + 12,
                    top + featureLinkHeight,
                    Math.Max(0, client.right - (margin * 2) - 12),
                    Math.Max(20, itemHeight - featureLinkHeight),
                    true);
                top += itemHeight;
            }

            NativeMethods.MoveWindow(
                _openFullGuideLink,
                margin,
                footerTop,
                fullGuideWidth,
                buttonHeight,
                true);
        }
        else
        {
            int contentTop = margin + titleHeight + gap;
            NativeMethods.MoveWindow(
                _contentEdit,
                margin,
                contentTop,
                Math.Max(0, client.right - (margin * 2)),
                Math.Max(0, footerTop - gap - contentTop),
                true);
            NativeMethods.MoveWindow(
                _backButton,
                margin,
                footerTop,
                backWidth,
                buttonHeight,
                true);
        }

        NativeMethods.MoveWindow(
            _closeButton,
            Math.Max(margin, client.right - margin - closeWidth),
            footerTop,
            closeWidth,
            buttonHeight,
            true);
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
        AppTheme.ShowKeyboardFocusCues(_hwnd);
        NativeMethods.SetFocus(controls[nextIndex]);
    }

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

    private static void SetMinimumSize(IntPtr lParam)
    {
        NativeMethods.MINMAXINFO info = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
        info.ptMinTrackSize.x = MinimumWidth;
        info.ptMinTrackSize.y = MinimumHeight;
        Marshal.StructureToPtr(info, lParam, fDeleteOld: false);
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
        _contentEdit = IntPtr.Zero;
        _backButton = IntPtr.Zero;
        _openFullGuideLink = IntPtr.Zero;
        _closeButton = IntPtr.Zero;
        _featureLinks.Clear();
        _featureDescriptions.Clear();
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

        LogBladeGuideWindow? window = FromHandle(NativeMethods.GetParent(hwnd));
        if ((msg == NativeMethods.WM_SETFOCUS || msg == NativeMethods.WM_KILLFOCUS) &&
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
            if (key == NativeMethods.VK_TAB && window is not null)
            {
                bool reverse = (NativeMethods.GetKeyState(NativeMethods.VK_SHIFT) & unchecked((short)0x8000)) != 0;
                window.FocusNext(hwnd, reverse);
                return IntPtr.Zero;
            }

            if ((key == NativeMethods.VK_RETURN || key == NativeMethods.VK_SPACE) &&
                window?.IsLink(hwnd) == true)
            {
                NativeMethods.PostMessageW(
                    NativeMethods.GetParent(hwnd),
                    NativeMethods.WM_COMMAND,
                    IntPtr.Zero,
                    hwnd);
                return IntPtr.Zero;
            }

            if (key == NativeMethods.VK_ESCAPE)
            {
                NativeMethods.PostMessageW(
                    NativeMethods.GetParent(hwnd),
                    NativeMethods.WM_CLOSE,
                    IntPtr.Zero,
                    IntPtr.Zero);
                return IntPtr.Zero;
            }

            if (hwnd == window?._contentEdit &&
                key == NativeMethods.VK_A &&
                (NativeMethods.GetKeyState(NativeMethods.VK_CONTROL) & unchecked((short)0x8000)) != 0)
            {
                NativeMethods.SendMessageW(hwnd, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
                return IntPtr.Zero;
            }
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

    private enum GuidePage
    {
        KeyFeatures,
        FeatureDetails,
        FullGuide
    }
}
