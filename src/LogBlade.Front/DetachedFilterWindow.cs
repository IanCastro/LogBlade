using System;
using System.Runtime.InteropServices;

internal sealed class DetachedFilterWindow : IDisposable
{
    private const string WindowClassName = "LogBladeDetachedFilterWindow";
    private const int FooterHeight = 30;
    private const int WindowPadding = 5;

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static bool s_registered;

    private readonly ViewerWindow _owner;
    private readonly IntPtr _ownerHwnd;
    private readonly long _branchId;
    private readonly int _branchNumber;
    private readonly WindowFocusRestore _focusRestore = new();
    private IntPtr _hwnd;
    private GCHandle _selfHandle;
    private bool _registeredAuxiliary;
    private bool _suppressCloseRequest;
    private NativeMethods.RECT _footerRect;

    public DetachedFilterWindow(
        ViewerWindow owner,
        IntPtr ownerHwnd,
        long branchId,
        int branchNumber)
    {
        _owner = owner;
        _ownerHwnd = ownerHwnd;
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

    public void Show(SavedDetachedBranch? savedBranch = null, bool activate = true, bool deferShow = false)
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.ShowWindow(_hwnd, activate ? NativeMethods.SW_SHOW : NativeMethods.SW_SHOWNOACTIVATE);
            if (activate)
            {
                NativeMethods.SetActiveWindow(_hwnd);
            }
            return;
        }

        SavedWindowPlacement? placement = savedBranch?.Window;
        SavedWindowPlacement? bounds = WindowStateStore.CanRestoreSessionPlacement(placement) ? placement : null;
        bool maximized = bounds?.WindowState == WindowStateStore.MaximizedState;
        RegisterClass();
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            WindowClassName,
            $"Detached filters {_branchNumber}",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~NativeMethods.WS_MINIMIZEBOX) |
                NativeMethods.WS_CLIPCHILDREN | (deferShow && maximized ? NativeMethods.WS_MAXIMIZE : 0),
            bounds?.Left ?? NativeMethods.CW_USEDEFAULT,
            bounds?.Top ?? NativeMethods.CW_USEDEFAULT,
            bounds?.Width ?? 900,
            bounds?.Height ?? 620,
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
        if (savedBranch is not null)
        {
            _owner.InitializeRestoredDetachedBranch(this, savedBranch);
            Layout();
        }

        AuxiliaryWindowRegistry.Register(_hwnd);
        _registeredAuxiliary = true;
        if (deferShow)
        {
            // The registry shows this window when the minimized owner is restored.
            return;
        }

        int showCommand = maximized
            ? NativeMethods.SW_SHOWMAXIMIZED
            : activate ? NativeMethods.SW_SHOWNORMAL : NativeMethods.SW_SHOWNOACTIVATE;
        NativeMethods.ShowWindow(_hwnd, showCommand);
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

    public bool TryHandleTabNavigation(NativeMethods.MSG message)
    {
        if (_hwnd == IntPtr.Zero ||
            !IsTabNavigationMessage(message.message, message.wParam, IsControlKeyDown()) ||
            !Contains(message.hwnd))
        {
            return false;
        }

        bool backwards = (NativeMethods.GetKeyState(NativeMethods.VK_SHIFT) & unchecked((short)0x8000)) != 0;
        IntPtr current = GetDirectChild(message.hwnd);
        IntPtr next = NativeMethods.GetNextDlgTabItem(_hwnd, current, backwards);
        if (next != IntPtr.Zero && next != current)
        {
            _owner.FocusKeyboardTabTarget(_hwnd, next);
        }

        return true;
    }

    internal static bool IsTabNavigationMessage(
        uint message,
        IntPtr wParam,
        bool controlDown) =>
        message == NativeMethods.WM_KEYDOWN &&
        wParam == new IntPtr(NativeMethods.VK_TAB) &&
        !controlDown;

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
        if (_hwnd == IntPtr.Zero || IsZeroRect(_footerRect))
        {
            return;
        }

        NativeMethods.RECT footer = _footerRect;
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
            hbrBackground = IntPtr.Zero,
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
                    self.RequestLayout();
                    return IntPtr.Zero;
                case NativeMethods.WM_ACTIVATE:
                    self._focusRestore.OnActivate(hwnd, wParam);
                    break;
                case NativeMethods.WM_ENABLE when wParam != IntPtr.Zero:
                    self._focusRestore.OnEnable(hwnd);
                    break;
                case NativeMethods.WM_ACTIVATEAPP when wParam == IntPtr.Zero:
                    self._focusRestore.OnDeactivate(hwnd);
                    break;
                case NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS:
                    if (!self._suppressCloseRequest)
                    {
                        self._focusRestore.Restore(hwnd, wParam);
                    }

                    return IntPtr.Zero;
                case NativeMethods.WM_COMMAND:
                    NativeMethods.SendMessageW(self._ownerHwnd, msg, wParam, lParam);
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
        _footerRect = _owner.LayoutDetachedFilterBranch(_branchId, client);
    }

    internal static DetachedFilterLayoutBounds CalculateVirtualLayoutBounds(
        NativeMethods.RECT clientRect,
        int minimumContentHeight)
    {
        int actualHeight = Math.Max(0, clientRect.bottom - clientRect.top);
        int minimumHeight = Math.Max(0, minimumContentHeight) + FooterHeight;
        int layoutHeight = Math.Max(actualHeight, minimumHeight);
        int footerTop = clientRect.top + layoutHeight - FooterHeight;
        return new DetachedFilterLayoutBounds(
            new NativeMethods.RECT
            {
                left = clientRect.left,
                top = clientRect.top,
                right = clientRect.right,
                bottom = footerTop
            },
            new NativeMethods.RECT
            {
                left = clientRect.left,
                top = footerTop,
                right = clientRect.right,
                bottom = footerTop + FooterHeight
            });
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

    private static bool IsControlKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_CONTROL) & unchecked((short)0x8000)) != 0;

    private void PaintBackground(IntPtr hwnd)
    {
        IntPtr hdc = NativeMethods.BeginPaint(hwnd, out NativeMethods.PAINTSTRUCT paint);
        NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT client);
        NativeMethods.FillRect(hdc, ref client, AppTheme.BackgroundBrush);
        NativeMethods.RECT footer = new()
        {
            left = _footerRect.left + WindowPadding,
            top = _footerRect.top + 3,
            right = Math.Max(_footerRect.left + WindowPadding, _footerRect.right - WindowPadding),
            bottom = Math.Max(_footerRect.top + 3, _footerRect.bottom - 3)
        };
        if (!IsZeroRect(footer))
        {
            _owner.PaintDetachedFilterFooter(_branchId, hdc, footer);
        }

        NativeMethods.EndPaint(hwnd, ref paint);
    }

    private static bool IsZeroRect(NativeMethods.RECT rect) =>
        rect.right <= rect.left || rect.bottom <= rect.top;

    private void OnNcDestroy(IntPtr hwnd)
    {
        if (_registeredAuxiliary)
        {
            AuxiliaryWindowRegistry.Unregister(hwnd);
            _registeredAuxiliary = false;
        }

        NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
        _hwnd = IntPtr.Zero;
        if (_selfHandle.IsAllocated)
        {
            _selfHandle.Free();
        }

        _owner.OnDetachedFilterWindowDestroyed(this);
    }
}

internal readonly record struct DetachedFilterLayoutBounds(
    NativeMethods.RECT ContentRect,
    NativeMethods.RECT FooterRect);
