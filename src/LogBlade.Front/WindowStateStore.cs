using System;
using System.IO;
using System.Text;
using System.Text.Json;

internal sealed class WindowStateSettings
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string WindowState { get; set; } = WindowStateStore.NormalState;
    public string? LastOpenedFilePath { get; set; }
    public string? LastOpenedParserRuleName { get; set; }
}

internal readonly record struct LastOpenedFileState(
    string FilePath,
    string? ParserRuleName);

internal static class WindowStateStore
{
    internal const string NormalState = "Normal";
    internal const string MaximizedState = "Maximized";
    private const int MinRestoredWidth = 320;
    private const int MinRestoredHeight = 240;

    public static string StorePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LogBlade",
        "window-state.json");

    public static WindowStateSettings? Load()
        => Load(StorePath, RectIntersectsAnyMonitor);

    public static void Save(WindowStateSettings settings)
        => Save(StorePath, settings);

    public static LastOpenedFileState? LoadLastOpenedFileState()
        => LoadLastOpenedFileState(StorePath);

    public static void ClearLastOpenedFileState()
        => ClearLastOpenedFileState(StorePath);

    public static bool ClearLastOpenedFileStateIfMatches(LastOpenedFileState expectedState)
        => ClearLastOpenedFileStateIfMatches(StorePath, expectedState);

    public static void SavePreservingLastOpenedFileState(
        WindowStateSettings settings,
        LastOpenedFileState? successfullyOpenedFileState)
        => SavePreservingLastOpenedFileState(StorePath, settings, successfullyOpenedFileState);

    internal static WindowStateSettings? Load(string path, Func<NativeMethods.RECT, bool> rectValidator)
    {
        WindowStateSettings? settings = LoadUnvalidated(path);
        return IsValidForRestore(settings, rectValidator) ? settings : null;
    }

    internal static void Save(string path, WindowStateSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        string json = JsonSerializer.Serialize(settings, LogBladeJsonSerializerContext.Default.WindowStateSettings);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    internal static LastOpenedFileState? LoadLastOpenedFileState(string path)
    {
        WindowStateSettings? settings = LoadUnvalidated(path);
        return settings?.LastOpenedFilePath is string filePath
            ? new LastOpenedFileState(filePath, settings.LastOpenedParserRuleName)
            : null;
    }

    internal static void ClearLastOpenedFileState(string path)
    {
        WindowStateSettings? settings = LoadUnvalidated(path);
        if (settings is null ||
            (settings.LastOpenedFilePath is null && settings.LastOpenedParserRuleName is null))
        {
            return;
        }

        settings.LastOpenedFilePath = null;
        settings.LastOpenedParserRuleName = null;
        Save(path, settings);
    }

    internal static bool ClearLastOpenedFileStateIfMatches(
        string path,
        LastOpenedFileState expectedState)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedState.FilePath);
        WindowStateSettings? settings = LoadUnvalidated(path);
        if (settings?.LastOpenedFilePath is not string savedPath ||
            !string.Equals(
                Path.GetFullPath(savedPath),
                Path.GetFullPath(expectedState.FilePath),
                StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(
                settings.LastOpenedParserRuleName,
                expectedState.ParserRuleName,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        settings.LastOpenedFilePath = null;
        settings.LastOpenedParserRuleName = null;
        Save(path, settings);
        return true;
    }

    internal static void SavePreservingLastOpenedFileState(
        string path,
        WindowStateSettings settings,
        LastOpenedFileState? successfullyOpenedFileState)
    {
        if (successfullyOpenedFileState is LastOpenedFileState openedFileState)
        {
            settings.LastOpenedFilePath = Path.GetFullPath(openedFileState.FilePath);
            settings.LastOpenedParserRuleName = openedFileState.ParserRuleName;
        }
        else
        {
            LastOpenedFileState? preservedState = LoadLastOpenedFileState(path);
            settings.LastOpenedFilePath = preservedState?.FilePath;
            settings.LastOpenedParserRuleName = preservedState?.ParserRuleName;
        }

        Save(path, settings);
    }

    internal static bool IsValidForRestore(WindowStateSettings? settings, Func<NativeMethods.RECT, bool> rectValidator)
    {
        if (settings is null ||
            settings.Width < MinRestoredWidth ||
            settings.Height < MinRestoredHeight ||
            (settings.WindowState != NormalState && settings.WindowState != MaximizedState))
        {
            return false;
        }

        long right = (long)settings.Left + settings.Width;
        long bottom = (long)settings.Top + settings.Height;
        if (right > int.MaxValue || bottom > int.MaxValue)
        {
            return false;
        }

        NativeMethods.RECT rect = new()
        {
            left = settings.Left,
            top = settings.Top,
            right = (int)right,
            bottom = (int)bottom
        };

        if (rect.right <= rect.left || rect.bottom <= rect.top)
        {
            return false;
        }

        return rectValidator(rect);
    }

    private static bool RectIntersectsAnyMonitor(NativeMethods.RECT rect)
        => NativeMethods.MonitorFromRect(ref rect, NativeMethods.MONITOR_DEFAULTTONULL) != IntPtr.Zero;

    private static WindowStateSettings? LoadUnvalidated(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize(json, LogBladeJsonSerializerContext.Default.WindowStateSettings);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
