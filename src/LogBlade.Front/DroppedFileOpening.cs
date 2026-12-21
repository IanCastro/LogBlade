using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

internal enum DroppedFileOpenTarget
{
    CurrentWindow,
    NewWindow
}

internal readonly record struct DroppedFileOpenFailure(
    string Path,
    DroppedFileOpenTarget? Target,
    string Message);

internal static class DroppedFileOpening
{
    public static IReadOnlyList<DroppedFileOpenFailure> Open(
        IReadOnlyList<string> paths,
        Func<string, string?> openInCurrentWindow,
        Func<string, string?> openInNewWindow)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(openInCurrentWindow);
        ArgumentNullException.ThrowIfNull(openInNewWindow);

        var failures = new List<DroppedFileOpenFailure>();
        bool currentWindowAssigned = false;
        for (int i = 0; i < paths.Count; i++)
        {
            string path = paths[i];
            if (string.IsNullOrWhiteSpace(path))
            {
                failures.Add(new DroppedFileOpenFailure(path, null, "The path is empty."));
                continue;
            }

            if (Directory.Exists(path))
            {
                failures.Add(new DroppedFileOpenFailure(path, null, "Directories are not supported."));
                continue;
            }

            if (!File.Exists(path))
            {
                failures.Add(new DroppedFileOpenFailure(path, null, "File not found."));
                continue;
            }

            DroppedFileOpenTarget target = currentWindowAssigned
                ? DroppedFileOpenTarget.NewWindow
                : DroppedFileOpenTarget.CurrentWindow;
            currentWindowAssigned = true;
            string? error = target == DroppedFileOpenTarget.CurrentWindow
                ? openInCurrentWindow(path)
                : openInNewWindow(path);
            if (error is not null)
            {
                failures.Add(new DroppedFileOpenFailure(path, target, error));
            }
        }

        return failures;
    }
}

internal readonly record struct FileWindowLaunchResult(
    bool Success,
    int ProcessId,
    string? ErrorType,
    string? ErrorMessage);

internal static class FileWindowLauncher
{
    public static FileWindowLaunchResult Launch(string executable, params string[] arguments)
    {
        try
        {
            using Process? process = Process.Start(CreateStartInfo(executable, arguments));
            if (process is null)
            {
                throw new InvalidOperationException("Process.Start returned null.");
            }

            return new FileWindowLaunchResult(
                Success: true,
                ProcessId: process.Id,
                ErrorType: null,
                ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new FileWindowLaunchResult(
                Success: false,
                ProcessId: 0,
                ErrorType: ex.GetType().FullName ?? ex.GetType().Name,
                ErrorMessage: ex.Message);
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }
}
