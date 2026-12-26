using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Filter by window class before querying a process that may belong to another
// account. The pipe still authenticates the peer independently of this name.
internal sealed class CoordinationScope(int sessionId, string userSid)
{
    private readonly string _key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{DocumentSessionStore.InstallationId}:{sessionId}:{userSid}")));

    internal int SessionId { get; } = sessionId;
    internal string ViewerClassName => $"LogBladeNativeAotWindow.{_key}";
    internal string MutexName => $@"Local\LogBlade.Coordination.{_key}";
    internal string PipeName(int pid) => $"LogBlade.Coordination.{_key}.{pid}";
}

// Commands and replies are sent as a single byte and use distinct values. The 16 bytes
// after Close identify the operation, so that its windows save one session together.
internal enum ReservationCommand : byte
{
    Reserve = 1,
    Release = 2,
    Close = 6
}

internal enum ReservationReply : byte
{
    Accepted = 3,
    Busy = 4,
    UnsavedChanges = 5
}

internal static class CloseAllCoordination
{
    private const PipeOptions Options = PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);
    internal static readonly CoordinationScope Scope = GetCurrentScope();

    private static CoordinationScope GetCurrentScope()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
        using var process = Process.GetCurrentProcess();
        return new CoordinationScope(process.SessionId,
            identity.User?.Value ?? throw new InvalidOperationException("Cannot identify the current Windows account."));
    }

    internal static bool IsParticipant(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.SessionId == Scope.SessionId && Environment.ProcessPath is string executable &&
                string.Equals(executable, process.MainModule?.FileName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // The process ended after its window was found.
            return false;
        }
        catch (Win32Exception ex)
        {
            // A process that is ending can also deny access.
            if (!IsRunning(pid))
            {
                return false;
            }

            throw AccessRefused(ex);
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            return true;
        }
    }

    // Skipping the window would leave a document open without telling the user.
    private static InvalidOperationException AccessRefused(Exception inner) => new(
        "LogBlade windows are running with different permissions. Close any window running as administrator and try again.", inner);

    internal static int[] FindParticipants() => SelectParticipants(FindViewerWindows());

    private static int[] SelectParticipants(List<(int Pid, IntPtr Hwnd)> windows) =>
        windows.Select(window => window.Pid).Distinct().Where(IsParticipant).Order().ToArray();

    private static List<(int Pid, IntPtr Hwnd)> FindViewerWindows()
    {
        var windows = new List<(int, IntPtr)>();
        string viewerClass = Scope.ViewerClassName;
        var name = new char[256];
        if (!NativeMethods.EnumWindows((hwnd, _) =>
        {
            int length = NativeMethods.GetClassNameW(hwnd, name, name.Length);
            if (name.AsSpan(0, length).SequenceEqual(viewerClass))
            {
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != 0)
                {
                    windows.Add(((int)pid, hwnd));
                }
            }

            return true;
        }, IntPtr.Zero))
        {
            throw new InvalidOperationException("Could not enumerate LogBlade windows.");
        }

        return windows;
    }

    // Throws without closing anything unless every viewer accepts the reservation.
    internal static Task CloseAllAsync() => RunAsync(static _ => { }, close: true);

    // The calling viewer is also a participant. Keep its message loop available and
    // acquire and release the thread-affine mutex on the same worker.
    internal static Task RunAsync(Action<IReadOnlyList<int>> whileReserved, CancellationToken stop = default,
        bool close = false) =>
        Task.Run(() =>
        {
            using var mutex = OpenMutex();
            try
            {
                if (!mutex.WaitOne(0))
                {
                    throw new InvalidOperationException("Another Close All operation is already running.");
                }
            }
            catch (AbandonedMutexException) { }

            try
            {
                ReserveAllAsync(whileReserved, close, stop).GetAwaiter().GetResult();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }, stop);

    private static Mutex OpenMutex()
    {
        try
        {
            return new Mutex(false, Scope.MutexName);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw AccessRefused(ex);
        }
    }

    private static async Task ReserveAllAsync(Action<IReadOnlyList<int>> whileReserved, bool close, CancellationToken stop)
    {
        List<(int Pid, IntPtr Hwnd)> windows = FindViewerWindows();
        int[] participants = SelectParticipants(windows);
        if (participants.Length == 0)
        {
            throw new InvalidOperationException("No LogBlade windows are available.");
        }

        // Restart any listener that stopped. Connecting waits for its pipe to appear.
        foreach (var (pid, hwnd) in windows)
        {
            if (participants.Contains(pid))
            {
                NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_COORDINATION_LISTEN, IntPtr.Zero, IntPtr.Zero);
            }
        }

        var connections = new List<(int Pid, NamedPipeClientStream Pipe)>();
        var decision = ReservationCommand.Release;
        var operation = Guid.NewGuid();
        try
        {
            foreach (int pid in participants)
            {
                connections.Add((pid, await ReserveAsync(pid, stop).ConfigureAwait(false)));
            }

            stop.ThrowIfCancellationRequested();
            if (!FindParticipants().SequenceEqual(participants))
            {
                throw new InvalidOperationException("The set of open documents changed.");
            }

            whileReserved(participants);
            stop.ThrowIfCancellationRequested();
            if (close)
            {
                decision = ReservationCommand.Close;
            }
        }
        finally
        {
            // A broken connection is also a release. One lost peer must not strand the others.
            // Closing the calling viewer ends this process, so tell the others first.
            foreach (var group in connections.ToLookup(connection => connection.Pid == Environment.ProcessId)
                .OrderBy(group => group.Key))
            {
                await Task.WhenAll(group.Select(connection => FinishAsync(connection.Pipe, decision, operation))).ConfigureAwait(false);
            }
        }
    }

    private static async Task<NamedPipeClientStream> ReserveAsync(int pid, CancellationToken stop)
    {
        var pipe = new NamedPipeClientStream(".", Scope.PipeName(pid), PipeDirection.InOut, Options);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(RequestTimeout);
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            if (!NativeMethods.GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint server) || server != pid)
            {
                throw new IOException("The LogBlade process changed while connecting.");
            }

            await ExchangeAsync(pipe, ReservationCommand.Reserve, default, timeout.Token).ConfigureAwait(false);
            return pipe;
        }
        catch (Exception ex)
        {
            pipe.Dispose();
            if (ex is OperationCanceledException && !stop.IsCancellationRequested)
            {
                throw new TimeoutException("A LogBlade window did not respond in time.", ex);
            }

            if (ex is UnauthorizedAccessException)
            {
                throw AccessRefused(ex);
            }

            throw;
        }
    }

    private static async Task FinishAsync(NamedPipeClientStream pipe, ReservationCommand command, Guid operation)
    {
        using (pipe)
        {
            if (pipe.IsConnected)
            {
                using var timeout = new CancellationTokenSource(RequestTimeout);
                try { await ExchangeAsync(pipe, command, operation, timeout.Token).ConfigureAwait(false); }
                catch (IOException) when (command == ReservationCommand.Close)
                {
                    // The viewer can finish closing before its reply arrives.
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException)
                {
                    AppLog.Instance.Error(command == ReservationCommand.Close ? "coordination.close" : "coordination.release",
                        "disconnected", new LogField("reason", ex.Message));
                }
            }
        }
    }

    private static async Task ExchangeAsync(PipeStream pipe, ReservationCommand command, Guid operation, CancellationToken token)
    {
        byte[] request = command == ReservationCommand.Close
            ? [(byte)command, .. operation.ToByteArray()]
            : [(byte)command];
        await pipe.WriteAsync(request, token).ConfigureAwait(false);
        var reply = (ReservationReply)await ReadAsync(pipe, token).ConfigureAwait(false);
        if (command == ReservationCommand.Reserve && reply is ReservationReply.Busy or ReservationReply.UnsavedChanges)
        {
            throw new InvalidOperationException(reply == ReservationReply.UnsavedChanges
                ? "A LogBlade window has unsaved configuration changes. Save or discard them and try again."
                : "A LogBlade window cannot be reserved right now.");
        }

        if (reply != ReservationReply.Accepted)
        {
            throw new IOException("Invalid LogBlade coordination response.");
        }
    }

    private static async Task<byte> ReadAsync(PipeStream pipe, CancellationToken token)
    {
        var buffer = new byte[1];
        await pipe.ReadExactlyAsync(buffer, token).ConfigureAwait(false);
        return buffer[0];
    }

    private static async Task<ReservationCommand> ReadCommandAsync(PipeStream pipe, CancellationToken token) =>
        (ReservationCommand)await ReadAsync(pipe, token).ConfigureAwait(false);

    // An error ends the listener. The next coordinator asks the viewer to start it again.
    internal static async Task ListenAsync(
        Func<ReservationCommand, Guid, CancellationToken, Task<ReservationReply>> handle, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(Scope.PipeName(Environment.ProcessId), PipeDirection.InOut,
                    1, PipeTransmissionMode.Byte, Options);
                try
                {
                    await pipe.WaitForConnectionAsync(stop).ConfigureAwait(false);
                    await ServeAsync(pipe, handle, stop).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
                    or Win32Exception or OperationCanceledException or UnauthorizedAccessException)
                {
                    if (!stop.IsCancellationRequested)
                    {
                        AppLog.Instance.Error("coordination.peer", "disconnected", new LogField("reason", ex.Message));
                    }
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                AppLog.Instance.Error("coordination.listen", "failed",
                    new LogField("type", ex.GetType().Name), new LogField("reason", ex.Message));
                return;
            }
        }
    }

    private static async Task ServeAsync(NamedPipeServerStream pipe,
        Func<ReservationCommand, Guid, CancellationToken, Task<ReservationReply>> handle, CancellationToken stop)
    {
        if (!NativeMethods.GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint client) || !IsParticipant((int)client))
        {
            return;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
        timeout.CancelAfter(RequestTimeout);
        if (await ReadCommandAsync(pipe, timeout.Token).ConfigureAwait(false) != ReservationCommand.Reserve)
        {
            return;
        }

        ReservationReply reply = await handle(ReservationCommand.Reserve, default, timeout.Token).ConfigureAwait(false);
        if (reply != ReservationReply.Accepted)
        {
            await pipe.WriteAsync(new[] { (byte)reply }, timeout.Token).ConfigureAwait(false);
            return;
        }

        // One connection owns one reservation. No timeout on the decision itself.
        // Only a received command closes the viewer. Losing the coordinator releases it.
        var decision = ReservationCommand.Release;
        Guid operation = default;
        try
        {
            await pipe.WriteAsync(new[] { (byte)ReservationReply.Accepted }, timeout.Token).ConfigureAwait(false);
            ReservationCommand received = await ReadCommandAsync(pipe, stop).ConfigureAwait(false);
            if (received is not (ReservationCommand.Release or ReservationCommand.Close))
            {
                return;
            }

            if (received == ReservationCommand.Close)
            {
                var id = new byte[16];
                await pipe.ReadExactlyAsync(id, stop).ConfigureAwait(false);
                operation = new Guid(id);
            }

            decision = received;
        }
        finally
        {
            await handle(decision, operation, stop).ConfigureAwait(false);
        }

        await pipe.WriteAsync(new[] { (byte)ReservationReply.Accepted }, stop).ConfigureAwait(false);
    }
}
