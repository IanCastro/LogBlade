using System;

internal sealed class WindowFocusRestore
{
    private IntPtr _lastFocusedChild;
    private int _activationVersion;

    public void OnActivate(IntPtr host, IntPtr activationState)
    {
        long state = activationState.ToInt64();
        if ((state & 0xFFFF) == NativeMethods.WA_INACTIVE)
        {
            OnDeactivate(host);
            return;
        }

        int version = unchecked(++_activationVersion);
        if (_lastFocusedChild != IntPtr.Zero && (state & 0xFFFF0000) == 0)
        {
            // Let native activation assign focus before attempting to restore it.
            NativeMethods.PostMessageW(host, NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS, new IntPtr(version), IntPtr.Zero);
        }
    }

    // Activation cannot restore focus while the window is disabled.
    public void OnEnable(IntPtr host)
    {
        if (_lastFocusedChild != IntPtr.Zero && NativeMethods.GetActiveWindow() == host)
        {
            NativeMethods.PostMessageW(host, NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS, new IntPtr(_activationVersion), IntPtr.Zero);
        }
    }

    public void OnDeactivate(IntPtr host)
    {
        _activationVersion = unchecked(_activationVersion + 1);
        IntPtr focused = NativeMethods.GetFocus();
        if (NativeMethods.IsChild(host, focused))
        {
            _lastFocusedChild = focused;
        }
    }

    /// <summary>For a window that always wants its focus back. Returns true for the message that nothing else handles.</summary>
    public bool Handle(IntPtr host, uint message, IntPtr wParam)
    {
        switch (message)
        {
            case NativeMethods.WM_ACTIVATE:
                OnActivate(host, wParam);
                return false;
            case NativeMethods.WM_ENABLE when wParam != IntPtr.Zero:
                OnEnable(host);
                return false;
            case NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS:
                Restore(host, wParam);
                return true;
            default:
                return false;
        }
    }

    public void RememberIfEmpty(IntPtr host, IntPtr child)
    {
        if (!NativeMethods.IsChild(host, _lastFocusedChild))
        {
            _lastFocusedChild = child;
        }
    }

    public void Restore(IntPtr host, IntPtr version)
    {
        if (version != new IntPtr(_activationVersion) || NativeMethods.GetActiveWindow() != host ||
            !NativeMethods.IsWindowVisible(host) || !NativeMethods.IsWindowEnabled(host) || NativeMethods.IsIconic(host))
        {
            return;
        }

        IntPtr focused = NativeMethods.GetFocus();
        if (focused != IntPtr.Zero && focused != host)
        {
            return;
        }

        IntPtr target = _lastFocusedChild;
        if (!NativeMethods.IsChild(host, target) || !NativeMethods.IsWindowVisible(target) || !NativeMethods.IsWindowEnabled(target))
        {
            _lastFocusedChild = IntPtr.Zero;
            return;
        }

        NativeMethods.SetFocus(target);
    }
}
