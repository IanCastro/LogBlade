using System;
using System.IO;
using System.Text;
using System.Text.Json;

internal sealed class ApplicationSettings
{
    public int RegexNonBacktrackingMaxAutomataSize { get; set; }

    public string? Theme { get; set; }
}

internal static class ApplicationSettingsStore
{
    internal const int DefaultRegexNonBacktrackingMaxAutomataSize = 10_000;

    public static string StorePath => PortableConfigurationPaths.ApplicationSettingsPath;

    public static ApplicationSettings LoadOrCreate(out string? error)
        => LoadOrCreate(StorePath, out error);

    public static bool TrySetTheme(string themeName, out string? error)
        => TrySetTheme(StorePath, themeName, out error);

    internal static ApplicationSettings LoadOrCreate(string path, out string? error)
    {
        error = null;
        if (!File.Exists(path))
        {
            ApplicationSettings defaultSettings = CreateDefault();
            try
            {
                Create(path, defaultSettings);
                return defaultSettings;
            }
            catch (IOException) when (File.Exists(path))
            {
                return LoadExisting(path, out error);
            }
            catch (Exception ex) when (IsRecoverableFileError(ex))
            {
                error = "Could not create application settings: " + ex.Message;
                return defaultSettings;
            }
        }

        return LoadExisting(path, out error);
    }

    internal static bool TrySetTheme(string path, string themeName, out string? error) =>
        TryUpdateThemeSelection(path, themeName, expectedTheme: null, out _, out error);

    internal static bool TryReplaceTheme(
        string path, string expectedTheme, string themeName, out bool replaced, out string? error)
    {
        bool success = TryUpdateThemeSelection(path, themeName, expectedTheme, out string? previousTheme, out error);
        replaced = previousTheme is not null;
        return success;
    }

    internal static bool TryUpdateThemeSelection(
        string path, string themeName, string? expectedTheme, out string? previousTheme, out string? error)
    {
        previousTheme = null;
        if (!PortableConfigurationPaths.IsValidThemeName(themeName))
        {
            error = "Invalid theme name: " + themeName;
            return false;
        }

        if (!ThemeSettingsStore.IsBuiltInThemeName(themeName) &&
            !File.Exists(Path.Combine(Path.GetDirectoryName(path) ?? ".", themeName + ".lbt")))
        {
            error = "Theme file was not found: " + themeName + ".lbt";
            return false;
        }

        ApplicationSettings settings = LoadOrCreate(path, out error);
        if (error is not null)
        {
            return false;
        }

        if (expectedTheme is not null && !string.Equals(settings.Theme, expectedTheme, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string originalTheme = settings.Theme ?? ThemeSettingsStore.DefaultThemeName;
        settings.Theme = themeName;
        try
        {
            Save(path, settings);
            previousTheme = originalTheme;
            return true;
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            error = "Could not update application settings: " + ex.Message;
            return false;
        }
    }

    private static ApplicationSettings LoadExisting(string path, out string? error)
    {
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            ApplicationSettings? settings = JsonSerializer.Deserialize(
                json,
                LogBladeJsonSerializerContext.Default.ApplicationSettings);
            if (settings is null || settings.RegexNonBacktrackingMaxAutomataSize <= 0)
            {
                error = "RegexNonBacktrackingMaxAutomataSize must be a positive integer.";
                return CreateDefault();
            }

            if (string.IsNullOrWhiteSpace(settings.Theme))
            {
                settings.Theme = ThemeSettingsStore.DefaultThemeName;
                try
                {
                    Save(path, settings);
                }
                catch (Exception ex) when (IsRecoverableFileError(ex))
                {
                    error = "Could not update application settings: " + ex.Message;
                    return settings;
                }
            }

            error = null;
            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            error = "Could not read application settings: " + ex.Message;
            return CreateDefault();
        }
    }

    private static void Create(string path, ApplicationSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        string json = JsonSerializer.Serialize(
            settings,
            LogBladeJsonSerializerContext.Default.ApplicationSettings);
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        stream.Write(bytes);
    }

    private static void Save(string path, ApplicationSettings settings)
    {
        string json = JsonSerializer.Serialize(
            settings,
            LogBladeJsonSerializerContext.Default.ApplicationSettings);
        byte[] bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporaryPath, bytes);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception ex) when (IsRecoverableFileError(ex))
            {
            }
        }
    }

    private static ApplicationSettings CreateDefault() => new()
    {
        RegexNonBacktrackingMaxAutomataSize = DefaultRegexNonBacktrackingMaxAutomataSize,
        Theme = ThemeSettingsStore.DefaultThemeName
    };

    private static bool IsRecoverableFileError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or NotSupportedException;
}
