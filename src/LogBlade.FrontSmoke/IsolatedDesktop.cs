using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

// Many tests check which window has the focus, and Windows takes it away when the user works
// in another program. A separate desktop has its own focus and does not show any window.
internal static class IsolatedDesktop
{
    internal const string VisibleArgument = "--visible";

    // Set for the test process and inherited by the processes that it starts.
    private const string DesktopVariable = "LOGBLADE_TEST_DESKTOP";

    // Returns the exit code of the tests, or null if this process must run them itself.
    internal static int? Run(ref string[] args)
    {
        if (args is [VisibleArgument, ..])
        {
            args = args[1..];
            Environment.SetEnvironmentVariable(DesktopVariable, "visible");
        }

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable(DesktopVariable)))
        {
            return null;
        }

        string name = "LogBlade.FrontSmoke." + Guid.NewGuid().ToString("N");
        IntPtr desktop = CreateDesktopW(name, IntPtr.Zero, IntPtr.Zero, 0, GENERIC_ALL, IntPtr.Zero);
        if (desktop == IntPtr.Zero)
        {
            throw new Win32Exception();
        }

        Console.WriteLine($"Test windows are on a hidden desktop. Use {VisibleArgument} to see them.");
        Environment.SetEnvironmentVariable(DesktopVariable, name);
        try
        {
            EndChildrenWithThisProcess();
            return RunProcess(name, args);
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    private static int RunProcess(string desktop, string[] args)
    {
        var startup = new STARTUPINFOW
        {
            cb = Marshal.SizeOf<STARTUPINFOW>(),
            lpDesktop = desktop,
            dwFlags = STARTF_USESTDHANDLES,
            hStdInput = InheritableStandardHandle(-10),
            hStdOutput = InheritableStandardHandle(-11),
            hStdError = InheritableStandardHandle(-12)
        };
        string executable = Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe");
        string command = string.Join(' ', args.Prepend(executable).Select(argument => $"\"{argument}\"")) + "\0";
        if (!CreateProcessW(executable, command.ToCharArray(), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null,
            ref startup, out PROCESS_INFORMATION process))
        {
            throw new Win32Exception();
        }

        try
        {
            if (WaitForSingleObject(process.hProcess, INFINITE) != 0 ||
                !GetExitCodeProcess(process.hProcess, out int exitCode))
            {
                throw new Win32Exception();
            }

            return exitCode;
        }
        finally
        {
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
        }
    }

    // Nobody would notice a test process left behind on a hidden desktop. Processes created
    // from here on start in this job, and Windows ends them all when it closes the only handle.
    // That happens when this process ends, even if it is killed, so the handle stays open.
    private static void EndChildrenWithThisProcess()
    {
        IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
        var limits = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE };
        if (job == IntPtr.Zero || !SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits,
            Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>()) ||
            !AssignProcessToJobObject(job, GetCurrentProcess()))
        {
            throw new Win32Exception();
        }
    }

    private static IntPtr InheritableStandardHandle(int id)
    {
        IntPtr handle = GetStdHandle(id);
        SetHandleInformation(handle, HANDLE_FLAG_INHERIT, HANDLE_FLAG_INHERIT);
        return handle;
    }

    private const uint GENERIC_ALL = 0x10000000;
    private const int STARTF_USESTDHANDLES = 0x00000100;
    private const int HANDLE_FLAG_INHERIT = 1;
    private const int INFINITE = -1;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFOW
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    // JOBOBJECT_BASIC_LIMIT_INFORMATION and IO_COUNTERS are included in place.
    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessW(string application, char[] commandLine, IntPtr processSecurity,
        IntPtr threadSecurity, bool inheritHandles, int flags, IntPtr environment, string? directory,
        ref STARTUPINFOW startup, out PROCESS_INFORMATION process);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int id);

    [DllImport("kernel32.dll")]
    private static extern bool SetHandleInformation(IntPtr handle, int mask, int flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int WaitForSingleObject(IntPtr handle, int milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr job, int kind,
        ref JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
