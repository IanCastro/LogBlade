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

    public void OnDeactivate(IntPtr host)
    {
        _activationVersion = unchecked(_activationVersion + 1);
        IntPtr focused = NativeMethods.GetFocus();
        if (NativeMethods.IsChild(host, focused))
        {
            _lastFocusedChild = focused;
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
