using System;
using System.Runtime.InteropServices;

internal sealed class DetachedFilterWindow : IDisposable
{
    private const string WindowClassName = "LogBladeDetachedFilterWindow";
    private const int MinimumWidth = 620;
    private const int MinimumHeight = 320;
    private const int ToolbarHeight = 38;
    private const int FooterHeight = 30;
    private const int ToolbarPadding = 5;
    private const int ReattachButtonWidth = 140;
    private const int ReattachButtonHeight = 28;

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static bool s_registered;

    private readonly ViewerWindow _owner;
    private readonly IntPtr _ownerHwnd;
    private readonly IntPtr _font;
    private readonly long _branchId;
    private readonly int _branchNumber;
    private IntPtr _hwnd;
    private IntPtr _reattachButton;
    private GCHandle _selfHandle;
    private bool _registeredAuxiliary;
    private bool _suppressCloseRequest;
    private bool? _hasParentContinuationAction;
    private bool? _parentIsRootAction;

    public DetachedFilterWindow(
        ViewerWindow owner,
        IntPtr ownerHwnd,
        IntPtr font,
        long branchId,
        int branchNumber)
    {
        _owner = owner;
        _ownerHwnd = ownerHwnd;
        _font = font;
        _branchId = branchId;
        _branchNumber = branchNumber;
    }

    public ViewerWindow Owner => _owner;
    public IntPtr Hwnd => _hwnd;
    public long BranchId => _branchId;

    public static DetachedFilterWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr pointer = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return WindowHandleTarget.Get<DetachedFilterWindow>(pointer);
    }

    public void Show()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOW);
            NativeMethods.SetActiveWindow(_hwnd);
            return;
        }

        RegisterClass();
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            WindowClassName,
            $"Detached filters {_branchNumber}",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~NativeMethods.WS_MINIMIZEBOX) |
                NativeMethods.WS_CLIPCHILDREN,
            NativeMethods.CW_USEDEFAULT,
            NativeMethods.CW_USEDEFAULT,
            900,
            620,
            _ownerHwnd,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            GCHandle.ToIntPtr(_selfHandle));
        if (_hwnd == IntPtr.Zero)
        {
            _selfHandle.Free();
            throw new InvalidOperationException("CreateWindowExW failed for detached filter window.");
        }

        AppIcon.ApplyToWindow(_hwnd);
        AuxiliaryWindowRegistry.Register(_hwnd);
        _registeredAuxiliary = true;
        NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(_hwnd);
    }

    public void CloseWithoutRemoving()
    {
        _suppressCloseRequest = true;
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }

    public void SetBranchAction(bool hasParentContinuation, bool parentIsRoot)
    {
        if (_reattachButton == IntPtr.Zero ||
            (_hasParentContinuationAction == hasParentContinuation &&
                _parentIsRootAction == parentIsRoot))
        {
            return;
        }

        _hasParentContinuationAction = hasParentContinuation;
        _parentIsRootAction = parentIsRoot;
        NativeMethods.SetWindowTextW(
            _reattachButton,
            GetBranchActionText(hasParentContinuation, parentIsRoot));
        RequestLayout();
    }

    internal static string GetBranchActionText(bool hasParentContinuation, bool parentIsRoot) =>
        hasParentContinuation
            ? parentIsRoot ? "Swap with main" : "Swap with parent"
            : "Reattach";

    public bool TryHandleTabNavigation(NativeMethods.MSG message)
    {
        if (_hwnd == IntPtr.Zero ||
            message.message != NativeMethods.WM_KEYDOWN ||
            message.wParam.ToInt32() != NativeMethods.VK_TAB ||
            !Contains(message.hwnd))
        {
            return false;
        }

        bool backwards = (NativeMethods.GetKeyState(NativeMethods.VK_SHIFT) & unchecked((short)0x8000)) != 0;
        IntPtr current = GetDirectChild(message.hwnd);
        IntPtr next = NativeMethods.GetNextDlgTabItem(_hwnd, current, backwards);
        if (next != IntPtr.Zero && next != current)
        {
            AppTheme.ShowKeyboardFocusCues(_hwnd);
            NativeMethods.SetFocus(next);
        }

        return true;
    }

    public bool Contains(IntPtr hwnd) =>
        hwnd == _hwnd || (_hwnd != IntPtr.Zero && NativeMethods.IsChild(_hwnd, hwnd));

    public void RequestLayout(bool immediate = false)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        Layout();
        uint flags = NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_FRAME | NativeMethods.RDW_ALLCHILDREN;
        if (immediate)
        {
            flags |= NativeMethods.RDW_UPDATENOW;
        }

        NativeMethods.RedrawWindow(_hwnd, IntPtr.Zero, IntPtr.Zero, flags);
    }

    public void InvalidateFooter()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        NativeMethods.RECT footer = new()
        {
            left = client.left,
            top = Math.Max(client.top, client.bottom - FooterHeight),
            right = client.right,
            bottom = client.bottom
        };
        NativeMethods.InvalidateRect(_hwnd, ref footer, false);
    }

    public void Dispose() => CloseWithoutRemoving();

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
            hbrBackground = AppTheme.BackgroundBrush,
            lpszClassName = WindowClassName,
            hIconSm = AppIcon.Small
        };
        if (NativeMethods.RegisterClassExW(ref wc) == 0)
        {
            throw new InvalidOperationException("RegisterClassExW failed for detached filter window.");
        }

        s_registered = true;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        DetachedFilterWindow? self = FromHandle(hwnd);
        if (self is not null)
        {
            switch (msg)
            {
                case NativeMethods.WM_CREATE:
                    self.OnCreate(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_CTLCOLOREDIT:
                case NativeMethods.WM_CTLCOLORLISTBOX:
                case NativeMethods.WM_CTLCOLORBTN:
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return AppTheme.HandleControlColor(msg, wParam, lParam, AppTheme.BackgroundBrush);
                case NativeMethods.WM_SIZE:
                    self.Layout();
                    NativeMethods.RedrawWindow(
                        hwnd,
                        IntPtr.Zero,
                        IntPtr.Zero,
                        NativeMethods.RDW_INVALIDATE |
                            NativeMethods.RDW_FRAME |
                            NativeMethods.RDW_ALLCHILDREN);
                    return IntPtr.Zero;
                case NativeMethods.WM_GETMINMAXINFO:
                    SetMinimumSize(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_COMMAND:
                    if (lParam == self._reattachButton && NativeMethods.HighWord(wParam) == NativeMethods.BN_CLICKED)
                    {
                        self._owner.ReattachDetachedFilterBranch(self._branchId);
                    }
                    else
                    {
                        NativeMethods.SendMessageW(self._ownerHwnd, msg, wParam, lParam);
                    }

                    return IntPtr.Zero;
                case NativeMethods.WM_MOUSEMOVE:
                    self._owner.OnDetachedFilterMouseMove(self._branchId, lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_LBUTTONUP:
                    self._owner.OnDetachedFilterMouseUp(self._branchId);
                    return IntPtr.Zero;
                case NativeMethods.WM_SETCURSOR:
                    if (self._owner.IsSearchPanelResizeActive)
                    {
                        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZENS));
                        return new IntPtr(1);
                    }

                    break;
                case NativeMethods.WM_SYSCOMMAND:
                    if (((int)wParam.ToInt64() & 0xFFF0) == NativeMethods.SC_MINIMIZE)
                    {
                        return IntPtr.Zero;
                    }

                    break;
                case NativeMethods.WM_CLOSE:
                    if (self._suppressCloseRequest ||
                        self._owner.ConfirmRemoveDetachedFilterBranch(self._branchId, hwnd))
                    {
                        NativeMethods.DestroyWindow(hwnd);
                    }

                    return IntPtr.Zero;
                case NativeMethods.WM_ERASEBKGND:
                    return new IntPtr(1);
                case NativeMethods.WM_PAINT:
                    self.PaintBackground(hwnd);
                    return IntPtr.Zero;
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
        AppTheme.ApplyTopLevelWindow(hwnd);
        _reattachButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Reattach",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            hwnd,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            IntPtr.Zero);
        if (_reattachButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for reattach button.");
        }

        NativeMethods.SendMessageW(_reattachButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        AppTheme.ApplyChildren(hwnd);
        Layout();
    }

    private void Layout()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        int buttonTop = ToolbarPadding;
        NativeMethods.MoveWindow(
            _reattachButton,
            Math.Max(ToolbarPadding, client.right - ToolbarPadding - ReattachButtonWidth),
            buttonTop,
            ReattachButtonWidth,
            ReattachButtonHeight,
            false);
        NativeMethods.RECT content = new()
        {
            left = client.left,
            top = Math.Min(client.bottom, client.top + ToolbarHeight),
            right = client.right,
            bottom = Math.Max(client.top + ToolbarHeight, client.bottom - FooterHeight)
        };
        _owner.LayoutDetachedFilterBranch(_branchId, content);
    }

    private IntPtr GetDirectChild(IntPtr hwnd)
    {
        if (hwnd == _hwnd)
        {
            return IntPtr.Zero;
        }

        IntPtr current = hwnd;
        while (current != IntPtr.Zero)
        {
            IntPtr parent = NativeMethods.GetParent(current);
            if (parent == _hwnd)
            {
                return current;
            }

            current = parent;
        }

        return IntPtr.Zero;
    }

    private static void SetMinimumSize(IntPtr lParam)
    {
        NativeMethods.MINMAXINFO info = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
        info.ptMinTrackSize.x = MinimumWidth;
        info.ptMinTrackSize.y = MinimumHeight;
        Marshal.StructureToPtr(info, lParam, fDeleteOld: false);
    }

    private void PaintBackground(IntPtr hwnd)
    {
        IntPtr hdc = NativeMethods.BeginPaint(hwnd, out NativeMethods.PAINTSTRUCT paint);
        NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT client);
        NativeMethods.FillRect(hdc, ref client, AppTheme.BackgroundBrush);
        NativeMethods.RECT footer = new()
        {
            left = ToolbarPadding,
            top = Math.Max(client.top, client.bottom - FooterHeight + 3),
            right = Math.Max(ToolbarPadding, client.right - ToolbarPadding),
            bottom = Math.Max(client.top, client.bottom - 3)
        };
        _owner.PaintDetachedFilterFooter(_branchId, hdc, footer);
        NativeMethods.EndPaint(hwnd, ref paint);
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
        _reattachButton = IntPtr.Zero;
        _hasParentContinuationAction = null;
        _parentIsRootAction = null;
        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        _owner.OnDetachedFilterWindowDestroyed(this);
    }
}
