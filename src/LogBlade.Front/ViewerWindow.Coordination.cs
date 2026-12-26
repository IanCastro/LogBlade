using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

internal sealed partial class ViewerWindow
{
    private readonly CancellationTokenSource _coordinationStop = new();
    private Task? _coordinationListener;
    private Action? _coordinationRequest;
    private WindowReservation? _windowReservation;
    private readonly Queue<(string Message, Func<IntPtr> Owner)> _deferredNotices = new();
    private bool _resumingAfterReservation;
    // Identifies the operation from the decision to close until the window closes or an
    // error keeps it open.
    private string? _closeAllGroup;
    private bool _closeAllPending => _closeAllGroup is not null;
    private int _closeAllRunning;
    private string? _closeAllError;
    private IntPtr _closeAllOrigin;

    private void RequestCloseAll(IntPtr origin)
    {
        if (Interlocked.Exchange(ref _closeAllRunning, 1) == 0)
        {
            _closeAllOrigin = NativeMethods.GetAncestor(origin, NativeMethods.GA_ROOT);
            _ = CloseAllAsync(_hwnd);
        }
    }

    private async Task CloseAllAsync(IntPtr hwnd)
    {
        try
        {
            await CloseAllCoordination.CloseAllAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            AppLog.Instance.Error("coordination.close_all", "refused",
                new LogField("type", ex.GetType().Name), new LogField("reason", ex.Message));
            Interlocked.Exchange(ref _closeAllError, ex.Message);
            NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_CLOSE_ALL_FAILED, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            Interlocked.Exchange(ref _closeAllRunning, 0);
        }
    }

    private void ShowCloseAllError()
    {
        if (Interlocked.Exchange(ref _closeAllError, null) is { } reason && !_closing)
        {
            IntPtr origin = _closeAllOrigin;
            ShowErrorNotice(reason + Environment.NewLine + Environment.NewLine + "No windows were closed.",
                () => NativeMethods.IsWindow(origin) ? origin : _hwnd);
        }
    }

    private void StartCoordinationListener() =>
        _coordinationListener = CloseAllCoordination.ListenAsync(RequestReservationAsync, _coordinationStop.Token);

    // A coordinator sends this before connecting, in case an earlier error ended the listener.
    private void ResumeCoordinationListener()
    {
        if (_coordinationListener is { IsCompleted: true } && !_closing && !_resourcesDisposed)
        {
            StartCoordinationListener();
        }
    }

    // The listener awaits each request before accepting the next one. The window
    // message only wakes the UI thread; no pointers or commands come from its sender.
    private Task<ReservationReply> RequestReservationAsync(ReservationCommand command, Guid group, CancellationToken token)
    {
        var completion = new TaskCompletionSource<ReservationReply>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Dispatch()
        {
            try
            {
                if (_closing || _resourcesDisposed || token.IsCancellationRequested)
                {
                    completion.TrySetResult(ReservationReply.Busy);
                    return;
                }

                if (command == ReservationCommand.Reserve)
                {
                    completion.TrySetResult(TryReserveWindows());
                }
                else
                {
                    ReleaseWindows(command == ReservationCommand.Close ? group.ToString("N") : null);
                    completion.TrySetResult(ReservationReply.Accepted);
                }
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        }

        IntPtr hwnd = _hwnd;
        Interlocked.Exchange(ref _coordinationRequest, Dispatch);
        if (hwnd == IntPtr.Zero || !NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_COORDINATION, IntPtr.Zero, IntPtr.Zero))
        {
            // A full message queue must not strand an already disabled window.
            if (command != ReservationCommand.Reserve && hwnd != IntPtr.Zero)
            {
                NativeMethods.SendMessageW(hwnd, NativeMethods.WM_APP_COORDINATION, IntPtr.Zero, IntPtr.Zero);
            }

            Interlocked.Exchange(ref _coordinationRequest, null);
            completion.TrySetResult(ReservationReply.Busy);
        }

        return completion.Task.WaitAsync(_coordinationStop.Token);
    }

    private void DispatchCoordinationRequest() => Interlocked.Exchange(ref _coordinationRequest, null)?.Invoke();

    private ReservationReply TryReserveWindows()
    {
        // Disabling a window mid-drag can release capture without delivering the button-up.
        if (_windowReservation is not null || _closeAllPending || _restorePauseDepth != 0 ||
            !NativeMethods.IsWindow(_hwnd) || NativeMethods.GetCapture() != IntPtr.Zero)
        {
            return ReservationReply.Busy;
        }

        // Check before the dialogs: an open Save, Discard and Cancel prompt has the same cause.
        if (AuxiliaryWindowRegistry.HasUnsavedChanges())
        {
            return ReservationReply.UnsavedChanges;
        }

        // The Export window has its own class, so the dialog search does not find it.
        if (_exportWindowOpen || HasOpenDialog())
        {
            return ReservationReply.Busy;
        }

        IntPtr[] windows = [_hwnd, .. AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()];

        foreach (IntPtr window in windows)
        {
            IntPtr popup = NativeMethods.GetLastActivePopup(window);
            if (popup != IntPtr.Zero && !windows.Contains(popup) && NativeMethods.IsWindowVisible(popup))
            {
                // Other native popups do not participate in the registry.
                return ReservationReply.Busy;
            }
        }

        // The other windows would replace entries that this one is restoring but does not hold.
        if (_documentStartup is { } startup && _restoredEntry is null && !startup.TryHold())
        {
            return ReservationReply.Busy;
        }

        _windowReservation = new WindowReservation(windows);
        if (_windowReservation.Block())
        {
            return ReservationReply.Accepted;
        }

        ReleaseWindows();
        return ReservationReply.Busy;
    }

    // GetLastActivePopup misses a dialog behind another popup or owned by an auxiliary
    // window. Include hidden dialogs: minimizing the viewer hides them without closing them.
    // Include LogBlade's own prompts too, although they are in the registry.
    private static bool HasOpenDialog()
    {
        const string DialogClass = "#32770";
        var name = new char[DialogClass.Length + 2];
        bool found = false;
        NativeMethods.EnumThreadWindows(NativeMethods.GetCurrentThreadId(), (hwnd, _) =>
        {
            int length = NativeMethods.GetClassNameW(hwnd, name, name.Length);
            found = name.AsSpan(0, length).SequenceEqual(DialogClass);
            return !found;
        }, IntPtr.Zero);
        return found;
    }

    private void ReleaseWindows(string? closeGroup = null)
    {
        if (_windowReservation is not { } reservation)
        {
            return;
        }

        reservation.Unblock();
        _windowReservation = null;
        // The deferred opening checks focus before moving it to the main pane.
        reservation.RestoreFocus();

        if (closeGroup is not null)
        {
            // Posted messages run before keyboard and mouse input, so nothing can change first.
            _closeAllGroup = closeGroup;
            if (!NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
            {
                NativeMethods.SendMessageW(_hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }

            return;
        }

        // Resuming can show a modal error. Acknowledge the release first.
        PostReservationReleased();
    }

    // Resume what the reservation held when an error keeps this window open.
    private void EndCloseAll()
    {
        if (_closeAllPending)
        {
            _closeAllGroup = null;
            PostReservationReleased();
        }
    }

    private void PostReservationReleased()
    {
        if (!NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_APP_RESERVATION_RELEASED, IntPtr.Zero, IntPtr.Zero))
        {
            ResumeAfterReservation();
        }
    }

    private void ResumeAfterReservation()
    {
        // Another reservation can start first. Its release resumes the same work.
        if (_windowReservation is not null || _closeAllPending)
        {
            return;
        }

        if (_resumingAfterReservation)
        {
            // An open error pumps messages. Its caller shows the notices afterwards.
            ResumeDeferredOpen(discard: false);
            return;
        }

        _resumingAfterReservation = true;
        try
        {
            ResumeDeferredOpen(discard: false);
            if (_windowReservation is null && !_closing && _deferredNotices.TryDequeue(out var notice))
            {
                ShowErrorMessage(notice.Message, notice.Owner());
            }
        }
        finally
        {
            _resumingAfterReservation = false;
        }

        // Return to the message queue so that a reservation can start between notices.
        if (_windowReservation is null && !_closing && _deferredNotices.Count != 0)
        {
            PostReservationReleased();
        }
    }

    // The owner can close while the notice waits, so resolve it when showing the notice.
    private void ShowErrorNotice(string message, Func<IntPtr> owner)
    {
        if (_windowReservation is not null || _closeAllPending || _resumingAfterReservation || _deferredNotices.Count != 0)
        {
            _deferredNotices.Enqueue((message, owner));
            return;
        }

        ShowErrorMessage(message, owner());
    }

    private static void ShowErrorMessage(string message, IntPtr owner) =>
        NativeMethods.MessageBoxW(owner, message, Program.AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONERROR);

    private sealed class WindowReservation(IntPtr[] windows)
    {
        private static readonly NativeMethods.SubclassProc s_guard = Guard;
        private static readonly NativeMethods.HookProc s_discardInput = DiscardInput;
        private readonly IntPtr[] _enabled = windows.Where(NativeMethods.IsWindowEnabled).ToArray();
        private readonly IntPtr _active = NativeMethods.GetActiveWindow();
        private readonly IntPtr _focus = NativeMethods.GetFocus();
        private IntPtr _inputHook;

        public bool Block()
        {
            // A child keeps the keyboard focus when its window is disabled. The hook also
            // covers the message loops of editors and native dialogs.
            _inputHook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_GETMESSAGE, s_discardInput,
                IntPtr.Zero, NativeMethods.GetCurrentThreadId());
            if (_inputHook == IntPtr.Zero)
            {
                return false;
            }

            foreach (IntPtr window in windows)
            {
                if (!NativeMethods.SetWindowSubclass(window, s_guard, 1, 0))
                {
                    return false;
                }
            }

            foreach (IntPtr window in _enabled)
            {
                NativeMethods.EnableWindow(window, false);
            }

            return windows.All(window => NativeMethods.IsWindow(window) && !NativeMethods.IsWindowEnabled(window));
        }

        public void Unblock()
        {
            if (_inputHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_inputHook);
                _inputHook = IntPtr.Zero;
            }

            foreach (IntPtr window in _enabled)
            {
                if (NativeMethods.IsWindow(window))
                {
                    NativeMethods.EnableWindow(window, true);
                }
            }

            foreach (IntPtr window in windows)
            {
                NativeMethods.RemoveWindowSubclass(window, s_guard, 1);
            }
        }

        private static IntPtr DiscardInput(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0)
            {
                var message = Marshal.PtrToStructure<NativeMethods.MSG>(lParam);
                if (message.message is (>= NativeMethods.WM_KEYFIRST and <= NativeMethods.WM_KEYLAST)
                    or NativeMethods.WM_MOUSEWHEEL or NativeMethods.WM_MOUSEHWHEEL)
                {
                    // MSG starts with the window handle, followed by the message.
                    Marshal.WriteInt32(lParam, IntPtr.Size, NativeMethods.WM_NULL);
                }
            }

            return NativeMethods.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        // EnableWindow blocks mouse clicks but not an already posted close or command.
        private static IntPtr Guard(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
        {
            if (message == NativeMethods.WM_DROPFILES)
            {
                NativeMethods.DragFinish(wParam);
                return IntPtr.Zero;
            }

            return message is NativeMethods.WM_CLOSE or NativeMethods.WM_COMMAND or NativeMethods.WM_SYSCOMMAND
                ? IntPtr.Zero
                : NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
        }

        public void RestoreFocus()
        {
            // Keep a window that the user activated during the reservation.
            IntPtr active = NativeMethods.GetActiveWindow();
            if (!_enabled.Contains(_active) || !NativeMethods.IsWindowVisible(_active) ||
                !NativeMethods.IsWindowEnabled(_active) || NativeMethods.IsIconic(_active) ||
                (active != IntPtr.Zero && active != _active))
            {
                return;
            }

            NativeMethods.SetActiveWindow(_active);
            if (NativeMethods.GetActiveWindow() == _active &&
                (_focus == _active || NativeMethods.IsChild(_active, _focus)) &&
                NativeMethods.IsWindowVisible(_focus) && NativeMethods.IsWindowEnabled(_focus))
            {
                NativeMethods.SetFocus(_focus);
            }
        }
    }
}
