using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

internal class SavedWindowPlacement
{
    public int Left { get; set; }
    public int Top { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string WindowState { get; set; } = WindowStateStore.NormalState;
}

internal sealed class WindowStateSettings : SavedWindowPlacement
{
    public string? LastOpenedFilePath { get; set; }
    public string? LastOpenedParserRuleName { get; set; }
    public JsonElement? LastOpenedParserRuleId { get; set; }
    public JsonElement? LastOpenedSessionId { get; set; }
    public JsonElement? LastOpenedSession { get; set; }
}

internal readonly record struct LastOpenedFileState(
    string FilePath,
    string? ParserRuleName,
    string? SessionId = null,
    JsonElement? Session = null,
    Guid? ParserRuleId = null)
{
    [JsonIgnore]
    public ParserSelection Parser => new(ParserRuleName, ParserRuleId);
}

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

    public static WindowStateSettings? Load(string? path = null)
        => Load(path ?? StorePath, RectIntersectsAnyMonitor);

    public static LastOpenedFileState? LoadLastOpenedFileState()
        => LoadLastOpenedFileState(StorePath);

    public static bool ClearLastOpenedFileStateIfMatches(LastOpenedFileState expectedState)
        => ClearLastOpenedFileStateIfMatches(StorePath, expectedState);

    internal static WindowStateSettings? Load(string path, Func<NativeMethods.RECT, bool> rectValidator)
    {
        WindowStateSettings? settings = LoadUnvalidated(path);
        return IsValidForRestore(settings, rectValidator) ? settings : null;
    }

    internal static void Save(string path, WindowStateSettings settings, Action<int>? waitBeforeRetry = null)
        => WithWriteLock(path, () =>
        {
            Write(path, settings, waitBeforeRetry);
            return true;
        });

    private static void Write(string path, WindowStateSettings settings, Action<int>? waitBeforeRetry = null)
        => WriteJson(path, JsonSerializer.Serialize(settings, LogBladeJsonSerializerContext.Default.WindowStateSettings), waitBeforeRetry);

    internal static void WriteJson(string path, string json, Action<int>? waitBeforeRetry = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            ReplaceStateFile(temporaryPath, path, waitBeforeRetry ?? Thread.Sleep);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static void ReplaceStateFile(string temporaryPath, string path, Action<int> waitBeforeRetry)
    {
        // A reader without delete sharing can briefly block the rename. Keep the same snapshot and lock.
        const int SharingViolation = unchecked((int)0x80070020);
        const int LockViolation = unchecked((int)0x80070021);
        for (int delay = 10; ; delay *= 2)
        {
            try
            {
                File.Move(temporaryPath, path, overwrite: true);
                return;
            }
            catch (Exception ex) when (delay <= 80 &&
                (ex is UnauthorizedAccessException || ex is IOException { HResult: SharingViolation or LockViolation }))
            {
                waitBeforeRetry(delay);
            }
        }
    }

    internal static LastOpenedFileState? LoadLastOpenedFileState(string path)
        => GetLastOpenedFileState(LoadUnvalidated(path));

    private static LastOpenedFileState? GetLastOpenedFileState(WindowStateSettings? settings)
    {
        if (settings?.LastOpenedFilePath is not string filePath)
        {
            return null;
        }

        string? name = settings.LastOpenedParserRuleName;
        Guid? parserId = null;
        if (settings.LastOpenedParserRuleId is JsonElement value)
        {
            if (Guid.TryParse(ReadOptionalString(value), out Guid id) && id != Guid.Empty)
            {
                parserId = id;
            }
            else
            {
                // Only an absent ID represents a legacy name-based selection.
                name = null;
            }
        }

        return new LastOpenedFileState(filePath, name, ReadOptionalString(settings.LastOpenedSessionId),
            settings.LastOpenedSession, parserId);
    }

    private static void SetLastOpenedFileState(
        WindowStateSettings settings,
        LastOpenedFileState? state)
    {
        settings.LastOpenedFilePath = state?.FilePath;
        settings.LastOpenedParserRuleName = state?.ParserRuleName;
        settings.LastOpenedParserRuleId = state?.ParserRuleId is Guid parserId
            ? JsonSerializer.SerializeToElement(parserId.ToString("D"), LogBladeJsonSerializerContext.Default.String)
            : null;
        settings.LastOpenedSessionId = state?.SessionId is string id
            ? JsonSerializer.SerializeToElement(id, LogBladeJsonSerializerContext.Default.String)
            : null;
        settings.LastOpenedSession = state?.Session;
    }

    internal static bool ClearLastOpenedFileStateIfMatches(
        string path,
        LastOpenedFileState expectedState) =>
        WithWriteLock(path, () =>
        {
            WindowStateSettings? settings = LoadUnvalidated(path);
            if (settings is null || GetLastOpenedFileState(settings) is not LastOpenedFileState saved ||
                !PathsMatch(saved.FilePath, expectedState.FilePath) ||
                !saved.Parser.HasSameIdentity(expectedState.Parser) ||
                !string.Equals(saved.SessionId, expectedState.SessionId, StringComparison.Ordinal))
            {
                return false;
            }

            SetLastOpenedFileState(settings, null);
            Write(path, settings);
            return true;
        });

    private static bool PathsMatch(string savedPath, string expectedPath)
    {
        if (string.Equals(savedPath, expectedPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(savedPath) &&
            !string.IsNullOrWhiteSpace(expectedPath) &&
            string.Equals(Path.GetFullPath(savedPath), Path.GetFullPath(expectedPath), StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadOptionalString(JsonElement? value)
    {
        try
        {
            return value is JsonElement { ValueKind: JsonValueKind.String } id ? id.GetString() : null;
        }
        catch (InvalidOperationException)
        {
            // An invalid Unicode escape in an optional ID must not discard the rest of the session.
            return null;
        }
    }

    internal static void SavePreservingLastOpenedFileState(
        string path,
        WindowStateSettings settings,
        LastOpenedFileState? successfullyOpenedFileState,
        Action<int>? waitBeforeRetry = null) =>
        WithWriteLock(path, () =>
        {
            LastOpenedFileState? state = successfullyOpenedFileState is LastOpenedFileState openedFileState
                ? openedFileState with { FilePath = Path.GetFullPath(openedFileState.FilePath) }
                : GetLastOpenedFileState(Read(path));
            SetLastOpenedFileState(settings, state);
            Write(path, settings, waitBeforeRetry);
            return true;
        });

    internal static T WithWriteLock<T>(string path, Func<T> action, string prefix = "Local\\LogBlade.WindowState.")
    {
        // Match and update the candidate under the same lock, including across instances.
        using var mutex = new Mutex(initiallyOwned: false, KernelObjectName(prefix, path));
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
            {
                throw new IOException("Timed out waiting to update the window state.");
            }
        }
        catch (AbandonedMutexException)
        {
        }

        try
        {
            return action();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    internal static string KernelObjectName(string prefix, string path) =>
        prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    internal static NativeMethods.WINDOWPLACEMENT? GetNativePlacement(IntPtr hwnd)
    {
        NativeMethods.WINDOWPLACEMENT placement = new()
        {
            length = (uint)Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>()
        };
        return hwnd != IntPtr.Zero && NativeMethods.GetWindowPlacement(hwnd, ref placement) ? placement : null;
    }

    internal static bool RestoresMaximized(NativeMethods.WINDOWPLACEMENT placement) =>
        placement.showCmd == NativeMethods.SW_SHOWMAXIMIZED ||
        (placement.showCmd == NativeMethods.SW_SHOWMINIMIZED && (placement.flags & NativeMethods.WPF_RESTORETOMAXIMIZED) != 0);

    internal static WindowStateSettings? CapturePlacement(IntPtr hwnd)
    {
        if (GetNativePlacement(hwnd) is not { } placement)
        {
            return null;
        }

        NativeMethods.RECT rect = placement.rcNormalPosition;
        return new WindowStateSettings
        {
            Left = rect.left,
            Top = rect.top,
            Width = rect.right - rect.left,
            Height = rect.bottom - rect.top,
            WindowState = RestoresMaximized(placement) ? MaximizedState : NormalState
        };
    }

    internal static bool CanRestoreSessionPlacement(SavedWindowPlacement? settings) =>
        IsValidForRestore(settings, RectIntersectsAnyMonitor, minimumWidth: 1, minimumHeight: 1);

    internal static bool IsValidForRestore(
        SavedWindowPlacement? settings,
        Func<NativeMethods.RECT, bool> rectValidator,
        int minimumWidth = MinRestoredWidth,
        int minimumHeight = MinRestoredHeight)
    {
        if (settings is null ||
            settings.Width < minimumWidth ||
            settings.Height < minimumHeight ||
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
        try
        {
            return Read(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A missing or invalid file has nothing to keep. One that cannot be read may have, so it throws.
    private static WindowStateSettings? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string json = reader.ReadToEnd();
            return JsonSerializer.Deserialize(json, LogBladeJsonSerializerContext.Default.WindowStateSettings);
        }
        catch (Exception ex) when (ex is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }
}
