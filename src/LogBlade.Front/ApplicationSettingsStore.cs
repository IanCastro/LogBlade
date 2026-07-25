using System;
using System.IO;
using System.Text;
using System.Text.Json;

internal sealed class ApplicationSettings
{
    public int RegexNonBacktrackingMaxAutomataSize { get; set; }
}

internal static class ApplicationSettingsStore
{
    internal const int DefaultRegexNonBacktrackingMaxAutomataSize = 10_000;

    public static string StorePath => PortableConfigurationPaths.ApplicationSettingsPath;

    public static ApplicationSettings LoadOrCreate(out string? error)
        => LoadOrCreate(StorePath, out error);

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

    private static ApplicationSettings CreateDefault() => new()
    {
        RegexNonBacktrackingMaxAutomataSize = DefaultRegexNonBacktrackingMaxAutomataSize
    };

    private static bool IsRecoverableFileError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or NotSupportedException;
}
