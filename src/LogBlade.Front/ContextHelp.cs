using System;
using System.Runtime.InteropServices;

internal sealed class ContextHelp : IDisposable
{
    public const int IconSize = 12;
    private const string InfoGlyph = "\uE946";
    private const int IconGap = 6;
    private const int TextFormat = NativeMethods.DT_SINGLELINE | NativeMethods.DT_VCENTER | NativeMethods.DT_NOPREFIX;
    private const nuint SubclassId = 1;

    public readonly record struct Tip(string Text, int Left, int Bottom);

    private readonly IntPtr _font;
    private readonly Func<NativeMethods.POINT, Tip?>? _findTip;
    private string? _label;
    private string? _labelTip;
    private IntPtr _iconFont;
    private IntPtr _tooltip;
    private NativeMethods.TOOLINFOW _tool;
    private NativeMethods.SubclassProc? _subclass;
    private Tip? _hovered;
    private bool _visible;

    public IntPtr Target { get; }

    public ContextHelp(IntPtr owner, IntPtr font, string label, string? tooltip)
        : this(owner, CreateLabel(owner, font, label), font, label, tooltip, null)
    {
    }

    public ContextHelp(IntPtr owner, IntPtr target, Func<NativeMethods.POINT, Tip?> findTip)
        : this(owner, target, IntPtr.Zero, null, null, findTip)
    {
    }

    private ContextHelp(IntPtr owner, IntPtr target, IntPtr font, string? label, string? tooltip,
        Func<NativeMethods.POINT, Tip?>? findTip)
    {
        Target = target;
        _font = font;
        _label = label;
        _labelTip = tooltip;
        _findTip = findTip;
        if (target == IntPtr.Zero)
        {
            return;
        }

        _tooltip = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_TOPMOST, NativeMethods.TOOLTIPS_CLASS, string.Empty,
            NativeMethods.WS_POPUP | NativeMethods.TTS_ALWAYSTIP | NativeMethods.TTS_NOPREFIX,
            0, 0, 0, 0, owner, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        if (_tooltip == IntPtr.Zero)
        {
            return;
        }

        // The native visual style would override the configured tooltip colors.
        NativeMethods.SetWindowTheme(_tooltip, string.Empty, string.Empty);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETMAXTIPWIDTH, IntPtr.Zero, new IntPtr(320));
        _tool = new()
        {
            // Common controls without a version 6 manifest use the v2 structure size.
            cbSize = (uint)Marshal.OffsetOf<NativeMethods.TOOLINFOW>(nameof(NativeMethods.TOOLINFOW.lpReserved)).ToInt32(),
            uFlags = NativeMethods.TTF_IDISHWND | NativeMethods.TTF_TRACK | NativeMethods.TTF_ABSOLUTE,
            hwnd = owner,
            uId = (nuint)target,
            lpszText = Marshal.StringToHGlobalUni(string.Empty)
        };
        if (NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_ADDTOOLW, IntPtr.Zero, ref _tool) == IntPtr.Zero)
        {
            Dispose();
            return;
        }

        _subclass = OnTargetMessage;
        if (!NativeMethods.SetWindowSubclass(target, _subclass, SubclassId, 0))
        {
            _subclass = null;
            Dispose();
            return;
        }

        _iconFont = NativeMethods.CreateFontW(
            -IconSize, 0, 0, 0, NativeMethods.FW_NORMAL, 0, 0, 0,
            NativeMethods.DEFAULT_CHARSET, NativeMethods.OUT_DEFAULT_PRECIS, NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeMethods.CLEARTYPE_QUALITY, 0, "Segoe MDL2 Assets");
    }

    private static IntPtr CreateLabel(IntPtr owner, IntPtr font, string label)
    {
        IntPtr hwnd = NativeMethods.CreateWindowExW(
            0, "STATIC", label,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.SS_NOTIFY | NativeMethods.SS_CENTERIMAGE,
            0, 0, 0, 0, owner, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        NativeMethods.SendMessageW(hwnd, NativeMethods.WM_SETFONT, font, IntPtr.Zero);
        return hwnd;
    }

    public void SetLabel(string label, string? tooltip)
    {
        if (_label == label && _labelTip == tooltip)
        {
            return;
        }

        ResetHover();
        _label = label;
        _labelTip = tooltip;
        NativeMethods.SetWindowTextW(Target, label);
        NativeMethods.InvalidateRect(Target, IntPtr.Zero, false);
    }

    private IntPtr OnTargetMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint subclassId, nuint referenceData)
    {
        switch (message)
        {
            case NativeMethods.WM_ERASEBKGND when _label is not null:
                return new IntPtr(1);
            case NativeMethods.WM_PAINT when _label is not null:
                IntPtr hdc = NativeMethods.BeginPaint(hwnd, out NativeMethods.PAINTSTRUCT paint);
                try
                {
                    PaintLabel(hdc, _label);
                }
                finally
                {
                    NativeMethods.EndPaint(hwnd, ref paint);
                }

                return IntPtr.Zero;
            case NativeMethods.WM_PRINTCLIENT when _label is not null:
                PaintLabel(wParam, _label);
                return IntPtr.Zero;
            case NativeMethods.WM_MOUSEMOVE:
                Tip? tip = FindTip(lParam);
                if (_hovered != tip)
                {
                    ResetHover();
                    if (tip is not null && TrackMouse(NativeMethods.TME_HOVER | NativeMethods.TME_LEAVE))
                    {
                        _hovered = tip;
                    }
                }

                break;
            case NativeMethods.WM_MOUSEHOVER when _hovered is Tip hovered && !_visible:
                if (FindTip(lParam) == hovered)
                {
                    ShowTooltip(hovered);
                }
                else
                {
                    ResetHover();
                }

                break;
            case NativeMethods.WM_MOUSELEAVE:
            case NativeMethods.WM_SIZE:
            case NativeMethods.WM_MOUSEWHEEL:
            case NativeMethods.WM_VSCROLL:
            case NativeMethods.WM_KEYDOWN:
            case NativeMethods.WM_LBUTTONDOWN when _findTip is not null:
            case NativeMethods.WM_KILLFOCUS:
            case NativeMethods.WM_SHOWWINDOW when wParam == IntPtr.Zero:
            case NativeMethods.WM_ENABLE when wParam == IntPtr.Zero:
                ResetHover();
                break;
            case NativeMethods.WM_NCDESTROY:
                Dispose();
                break;
        }

        return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private Tip? FindTip(IntPtr mousePosition)
    {
        if (_findTip is not null)
        {
            return _findTip(new NativeMethods.POINT { x = NativeMethods.LowWord(mousePosition), y = NativeMethods.HighWord(mousePosition) });
        }

        return _labelTip is not null && NativeMethods.GetWindowRect(Target, out NativeMethods.RECT bounds)
            ? new Tip(_labelTip, bounds.left, bounds.bottom)
            : null;
    }

    private bool TrackMouse(uint flags)
    {
        NativeMethods.TRACKMOUSEEVENT tracking = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.TRACKMOUSEEVENT>(),
            dwFlags = flags,
            hwndTrack = Target,
            dwHoverTime = NativeMethods.HOVER_DEFAULT
        };
        return NativeMethods.TrackMouseEvent(ref tracking);
    }

    private void PaintLabel(IntPtr hdc, string label)
    {
        if (hdc == IntPtr.Zero || !NativeMethods.GetClientRect(Target, out NativeMethods.RECT bounds))
        {
            return;
        }

        int saved = NativeMethods.SaveDC(hdc);
        try
        {
            IntPtr background = AppTheme.HandleControlColor(NativeMethods.WM_CTLCOLORSTATIC, hdc, Target, AppTheme.SurfaceBrush);
            NativeMethods.FillRect(hdc, ref bounds, background);
            NativeMethods.SelectObject(hdc, _font);
            int iconLeft = Math.Max(bounds.left, (bounds.right - IconSize) / 2);
            if (label.Length != 0)
            {
                NativeMethods.DrawTextW(hdc, label, label.Length, ref bounds, TextFormat | NativeMethods.DT_END_ELLIPSIS);
                if (!NativeMethods.GetTextExtentPoint32W(hdc, label, label.Length, out NativeMethods.SIZE size))
                {
                    return;
                }

                iconLeft = bounds.left + size.cx + IconGap;
            }

            if (_labelTip is not null && iconLeft + IconSize <= bounds.right)
            {
                DrawIcon(hdc, iconLeft, bounds.top, bounds.bottom, AppTheme.TextColor);
            }
        }
        finally
        {
            NativeMethods.RestoreDC(hdc, saved);
        }
    }

    public void DrawIcon(IntPtr hdc, int left, int top, int bottom, int textColor)
    {
        if (_iconFont == IntPtr.Zero)
        {
            return;
        }

        IntPtr previousFont = NativeMethods.SelectObject(hdc, _iconFont);
        int previousColor = NativeMethods.SetTextColor(hdc, textColor);
        int previousMode = NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        NativeMethods.RECT bounds = new() { left = left, top = top, right = left + IconSize, bottom = bottom };
        NativeMethods.DrawTextW(hdc, InfoGlyph, InfoGlyph.Length, ref bounds, TextFormat | NativeMethods.DT_CENTER);
        NativeMethods.SetBkMode(hdc, previousMode);
        NativeMethods.SetTextColor(hdc, previousColor);
        NativeMethods.SelectObject(hdc, previousFont);
    }

    private void ShowTooltip(Tip tip)
    {
        IntPtr previousText = _tool.lpszText;
        _tool.lpszText = Marshal.StringToHGlobalUni(tip.Text);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_UPDATETIPTEXTW, IntPtr.Zero, ref _tool);
        Marshal.FreeHGlobal(previousText);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETTIPBKCOLOR, new IntPtr(AppTheme.TooltipBackgroundColor), IntPtr.Zero);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_SETTIPTEXTCOLOR, new IntPtr(AppTheme.TooltipTextColor), IntPtr.Zero);
        // Put the tooltip below its target so it does not intercept the hover.
        IntPtr position = new((tip.Left & 0xFFFF) | ((tip.Bottom & 0xFFFF) << 16));
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKPOSITION, IntPtr.Zero, position);
        NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKACTIVATE, new IntPtr(1), ref _tool);
        _visible = true;
    }

    public void ResetHover()
    {
        if (_hovered is not null)
        {
            _hovered = null;
            TrackMouse(NativeMethods.TME_CANCEL | NativeMethods.TME_HOVER | NativeMethods.TME_LEAVE);
        }

        if (_visible)
        {
            _visible = false;
            NativeMethods.SendMessageW(_tooltip, NativeMethods.TTM_TRACKACTIVATE, IntPtr.Zero, ref _tool);
        }
    }

    public void Dispose()
    {
        ResetHover();
        if (_subclass is not null)
        {
            NativeMethods.RemoveWindowSubclass(Target, _subclass, SubclassId);
            _subclass = null;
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
