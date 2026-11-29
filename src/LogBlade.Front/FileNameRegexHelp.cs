using System;
using System.Runtime.InteropServices;

internal sealed class FileNameRegexHelp : IDisposable
{
    private const string LabelText = "File name Regex";
    private const string InfoGlyph = "\uE946";
    private const int IconSize = 12;
    private const int IconGap = 6;
    private const nuint SubclassId = 1;
    private const string TooltipText =
        "Selects this parser automatically when opening a file whose full name, including the extension, matches. " +
        @"Ignores case. Example: orders-.*\.log. Leave blank to disable.";

    private readonly IntPtr _labelFont;
    private IntPtr _iconFont;
    private IntPtr _tooltip;
    private NativeMethods.TOOLINFOW _tool;
    private NativeMethods.SubclassProc? _labelSubclass;
    private bool _trackingMouse;
    private bool _tooltipVisible;

    public IntPtr Label { get; }

    public FileNameRegexHelp(IntPtr owner, IntPtr font)
    {
        _labelFont = font;
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        Label = NativeMethods.CreateWindowExW(
            0, "STATIC", LabelText,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_NOTIFY,
            0, 0, 0, 0, owner, IntPtr.Zero, instance, IntPtr.Zero);
        if (Label == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.SendMessageW(Label, NativeMethods.WM_SETFONT, font, IntPtr.Zero);
        _tooltip = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_TOPMOST, NativeMethods.TOOLTIPS_CLASS, string.Empty,
            NativeMethods.WS_POPUP | NativeMethods.TTS_ALWAYSTIP | NativeMethods.TTS_NOPREFIX,
            0, 0, 0, 0, owner, IntPtr.Zero, instance, IntPtr.Zero);
        if (_tooltip == IntPtr.Zero)
        {
            return;
        }

        // The native visual style would override the configured tooltip colors.
        NativeMethods.SetWindowTheme(_tooltip, string.Empty, string.Empty);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETMAXTIPWIDTH, IntPtr.Zero, new IntPtr(320));

        _tool = new()
        {
            // Use the v2 size, which also works without a version 6 common-controls manifest.
            cbSize = (uint)Marshal.OffsetOf<NativeMethods.TOOLINFOW>(nameof(NativeMethods.TOOLINFOW.lpReserved)).ToInt32(),
            uFlags = NativeMethods.TTF_IDISHWND | NativeMethods.TTF_TRACK | NativeMethods.TTF_ABSOLUTE,
            hwnd = owner,
            uId = (nuint)Label,
            lpszText = Marshal.StringToHGlobalUni(TooltipText)
        };
        if (NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_ADDTOOLW, IntPtr.Zero, ref _tool) == IntPtr.Zero)
        {
            Dispose();
            return;
        }

        _labelSubclass = OnLabelMessage;
        if (!NativeMethods.SetWindowSubclass(Label, _labelSubclass, SubclassId, 0))
        {
            _labelSubclass = null;
            Dispose();
            return;
        }

        _iconFont = NativeMethods.CreateFontW(
            -IconSize, 0, 0, 0, NativeMethods.FW_NORMAL, 0, 0, 0,
            NativeMethods.DEFAULT_CHARSET, NativeMethods.OUT_DEFAULT_PRECIS, NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeMethods.CLEARTYPE_QUALITY, 0, "Segoe MDL2 Assets");
    }

    private IntPtr OnLabelMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint subclassId, nuint referenceData)
    {
        switch (message)
        {
            case NativeMethods.WM_ERASEBKGND:
                return new IntPtr(1);
            case NativeMethods.WM_PAINT:
                IntPtr hdc = NativeMethods.BeginPaint(hwnd, out NativeMethods.PAINTSTRUCT paint);
                try
                {
                    PaintLabel(hdc);
                }
                finally
                {
                    NativeMethods.EndPaint(hwnd, ref paint);
                }

                return IntPtr.Zero;
            case NativeMethods.WM_PRINTCLIENT:
                PaintLabel(wParam);
                return IntPtr.Zero;
            case NativeMethods.WM_MOUSEMOVE when !_trackingMouse:
                NativeMethods.TRACKMOUSEEVENT tracking = new()
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.TRACKMOUSEEVENT>(),
                    dwFlags = NativeMethods.TME_HOVER | NativeMethods.TME_LEAVE,
                    hwndTrack = hwnd,
                    dwHoverTime = NativeMethods.HOVER_DEFAULT
                };
                _trackingMouse = NativeMethods.TrackMouseEvent(ref tracking);
                break;
            case NativeMethods.WM_MOUSEHOVER when _trackingMouse:
                ShowTooltip();
                break;
            case NativeMethods.WM_MOUSELEAVE:
            case NativeMethods.WM_SHOWWINDOW when wParam == IntPtr.Zero:
            case NativeMethods.WM_ENABLE when wParam == IntPtr.Zero:
                HideTooltip();
                break;
            case NativeMethods.WM_NCDESTROY:
                Dispose();
                break;
        }

        return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private void PaintLabel(IntPtr hdc)
    {
        if (hdc == IntPtr.Zero || !NativeMethods.GetClientRect(Label, out NativeMethods.RECT bounds))
        {
            return;
        }

        int saved = NativeMethods.SaveDC(hdc);
        try
        {
            IntPtr background = AppTheme.HandleControlColor(NativeMethods.WM_CTLCOLORSTATIC, hdc, Label, AppTheme.SurfaceBrush);
            NativeMethods.FillRect(hdc, ref bounds, background);
            NativeMethods.SelectObject(hdc, _labelFont);
            const int textFormat = NativeMethods.DT_SINGLELINE | NativeMethods.DT_VCENTER | NativeMethods.DT_NOPREFIX;
            NativeMethods.DrawTextW(hdc, LabelText, LabelText.Length, ref bounds, textFormat | NativeMethods.DT_END_ELLIPSIS);

            if (_iconFont != IntPtr.Zero &&
                NativeMethods.GetTextExtentPoint32W(hdc, LabelText, LabelText.Length, out NativeMethods.SIZE size))
            {
                bounds.left += size.cx + IconGap;
                if (bounds.left + IconSize <= bounds.right)
                {
                    bounds.right = bounds.left + IconSize;
                    NativeMethods.SelectObject(hdc, _iconFont);
                    NativeMethods.DrawTextW(hdc, InfoGlyph, InfoGlyph.Length, ref bounds, textFormat | NativeMethods.DT_CENTER);
                }
            }
        }
        finally
        {
            NativeMethods.RestoreDC(hdc, saved);
        }
    }

    private void ShowTooltip()
    {
        if (!NativeMethods.GetWindowRect(Label, out NativeMethods.RECT bounds))
        {
            return;
        }

        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETTIPBKCOLOR, new IntPtr(AppTheme.TooltipBackgroundColor), IntPtr.Zero);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETTIPTEXTCOLOR, new IntPtr(AppTheme.TooltipTextColor), IntPtr.Zero);
        // Anchor the tooltip below the label so it does not intercept the hover target.
        IntPtr position = new((bounds.left & 0xFFFF) | ((bounds.bottom & 0xFFFF) << 16));
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKPOSITION, IntPtr.Zero, position);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKACTIVATE, new IntPtr(1), ref _tool);
        _tooltipVisible = true;
    }

    private void HideTooltip()
    {
        _trackingMouse = false;
        if (_tooltipVisible)
        {
            _tooltipVisible = false;
            NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKACTIVATE, IntPtr.Zero, ref _tool);
        }
    }

    public void Dispose()
    {
        if (_labelSubclass is not null)
        {
            NativeMethods.RemoveWindowSubclass(Label, _labelSubclass, SubclassId);
            _labelSubclass = null;
        }

        if (_tooltip != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_tooltip);
            _tooltip = IntPtr.Zero;
        }

        Marshal.FreeHGlobal(_tool.lpszText);
        _tool.lpszText = IntPtr.Zero;

        if (_iconFont != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(_iconFont);
            _iconFont = IntPtr.Zero;
        }
    }
}
