using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

internal enum ThemeNativeMode
{
    Dark,
    Light
}

internal sealed class ThemeSettings
{
    public string? NativeMode { get; set; }

    public string? Background { get; set; }

    public string? Surface { get; set; }

    public string? Control { get; set; }

    public string? Button { get; set; }

    public string? Border { get; set; }

    public string? GridLine { get; set; }

    public string? Text { get; set; }

    public string? MutedText { get; set; }

    public string? DisabledText { get; set; }

    public string? SecondaryText { get; set; }

    public string? TooltipBackground { get; set; }

    public string? TooltipText { get; set; }

    public string? TrailingArea { get; set; }

    public string? Selection { get; set; }

    public string? SelectionText { get; set; }

    public string? InactiveSelection { get; set; }

    public string? Accent { get; set; }

    public string? Progress { get; set; }

    public string? Link { get; set; }

    public string? LinkFocus { get; set; }

    public string? Hover { get; set; }

    public string? InteractiveBorder { get; set; }

    public string? DataRow { get; set; }

    public string? Header { get; set; }

    public string? Pressed { get; set; }

    public string? Focus { get; set; }
}

internal sealed record ThemePalette(
    ThemeNativeMode NativeMode,
    int Background,
    int Surface,
    int Control,
    int Button,
    int Border,
    int GridLine,
    int Text,
    int MutedText,
    int DisabledText,
    int SecondaryText,
    int TooltipBackground,
    int TooltipText,
    int TrailingArea,
    int Selection,
    int SelectionText,
    int InactiveSelection,
    int Accent,
    int Progress,
    int Link,
    int LinkFocus,
    int Hover,
    int InteractiveBorder,
    int DataRow,
    int Header,
    int Pressed,
    int Focus);

internal static class ThemeSettingsStore
{
    public const string DefaultThemeName = "dark-theme";
    public const string LightThemeName = "light-theme";

    public static ThemePalette DefaultPalette { get; } = ParseDefaultPalette();

    public static ThemePalette LightPalette { get; } = ParseBuiltInPalette(CreateLightSettings(), LightThemeName);

    public static string GetStorePath(string themeName) =>
        PortableConfigurationPaths.ResolveThemeSettingsPath(AppContext.BaseDirectory, themeName);

    public static ThemePalette LoadOrCreate(string themeName, out string? error)
    {
        string path;
        try
        {
            path = GetStorePath(themeName);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return DefaultPalette;
        }

        return LoadOrCreate(themeName, path, out error);
    }

    public static void EnsureBuiltInThemeFiles(out string? error) =>
        EnsureBuiltInThemeFiles(AppContext.BaseDirectory, out error);

    internal static void EnsureBuiltInThemeFiles(string applicationBaseDirectory, out string? error)
    {
        List<string>? errors = null;
        EnsureBuiltInThemeFile(applicationBaseDirectory, DefaultThemeName, CreateDefaultSettings(), ref errors);
        EnsureBuiltInThemeFile(applicationBaseDirectory, LightThemeName, CreateLightSettings(), ref errors);
        error = errors is null ? null : string.Join(Environment.NewLine, errors);
    }

    internal static ThemePalette LoadOrCreate(string themeName, string path, out string? error)
    {
        error = null;
        if (!File.Exists(path))
        {
            ThemeSettings? builtInSettings = CreateBuiltInSettings(themeName);
            if (builtInSettings is null)
            {
                error = "Theme settings file was not found: " + path;
                return DefaultPalette;
            }

            try
            {
                Create(path, builtInSettings);
                return GetBuiltInPalette(themeName);
            }
            catch (IOException) when (File.Exists(path))
            {
                return LoadExisting(themeName, path, out error);
            }
            catch (Exception ex) when (IsRecoverableFileError(ex))
            {
                error = "Could not create theme settings: " + ex.Message;
                return DefaultPalette;
            }
        }

        return LoadExisting(themeName, path, out error);
    }

    internal static ThemeSettings CreateDefaultSettings() => new()
    {
        NativeMode = "Dark",
        Background = "#1E1E1E",
        Surface = "#252526",
        Control = "#2D2D30",
        Button = "#2D2D30",
        Border = "#3F3F46",
        GridLine = "#38383C",
        Text = "#F1F1F1",
        MutedText = "#A0A0A0",
        DisabledText = "#A0A0A0",
        SecondaryText = "#A0A0A0",
        TooltipBackground = "#2D2D30",
        TooltipText = "#F1F1F1",
        TrailingArea = "#181818",
        Selection = "#094771",
        SelectionText = "#FFFFFF",
        InactiveSelection = "#37373D",
        Accent = "#0078D4",
        Progress = "#0078D4",
        Link = "#4EA1FF",
        LinkFocus = "#F1F1F1",
        Hover = "#333337",
        InteractiveBorder = "#73737A",
        DataRow = "#2D2D30",
        Header = "#333337",
        Pressed = "#3F3F46",
        Focus = "#F1F1F1"
    };

    internal static ThemeSettings CreateLightSettings() => new()
    {
        NativeMode = "Light",
        Background = "#FFFFFF",
        Surface = "#F0F0F0",
        Control = "#FFFFFF",
        Button = "#F0F0F0",
        Border = "#A0A0A0",
        GridLine = "#E3E3E3",
        Text = "#000000",
        MutedText = "#969696",
        DisabledText = "#6D6D6D",
        SecondaryText = "#606060",
        TooltipBackground = "#FFFFE1",
        TooltipText = "#000000",
        TrailingArea = "#C8C8C8",
        Selection = "#0078D7",
        SelectionText = "#FFFFFF",
        InactiveSelection = "#E8F0FA",
        Accent = "#0078D7",
        Progress = "#80C4F4",
        Link = "#00529B",
        LinkFocus = "#002D64",
        Hover = "#E5F1FB",
        InteractiveBorder = "#000000",
        DataRow = "#FFFFFF",
        Header = "#F0F0F0",
        Pressed = "#DADADA",
        Focus = "#000000"
    };

    internal static bool TryCreatePalette(ThemeSettings settings, out ThemePalette palette, out string? error)
    {
        palette = null!;
        error = null;
        if (!Enum.TryParse(settings.NativeMode, ignoreCase: true, out ThemeNativeMode nativeMode))
        {
            error = "NativeMode must be 'Dark' or 'Light'.";
            return false;
        }

        string[] names =
        [
            nameof(settings.Background),
            nameof(settings.Surface),
            nameof(settings.Control),
            nameof(settings.Button),
            nameof(settings.Border),
            nameof(settings.GridLine),
            nameof(settings.Text),
            nameof(settings.MutedText),
            nameof(settings.DisabledText),
            nameof(settings.SecondaryText),
            nameof(settings.TooltipBackground),
            nameof(settings.TooltipText),
            nameof(settings.TrailingArea),
            nameof(settings.Selection),
            nameof(settings.SelectionText),
            nameof(settings.InactiveSelection),
            nameof(settings.Accent),
            nameof(settings.Progress),
            nameof(settings.Link),
            nameof(settings.LinkFocus),
            nameof(settings.Hover),
            nameof(settings.InteractiveBorder),
            nameof(settings.DataRow),
            nameof(settings.Header),
            nameof(settings.Pressed),
            nameof(settings.Focus)
        ];
        string?[] values =
        [
            settings.Background,
            settings.Surface,
            settings.Control,
            settings.Button,
            settings.Border,
            settings.GridLine,
            settings.Text,
            settings.MutedText,
            settings.DisabledText,
            settings.SecondaryText,
            settings.TooltipBackground,
            settings.TooltipText,
            settings.TrailingArea,
            settings.Selection,
            settings.SelectionText,
            settings.InactiveSelection,
            settings.Accent,
            settings.Progress,
            settings.Link,
            settings.LinkFocus,
            settings.Hover,
            settings.InteractiveBorder,
            settings.DataRow,
            settings.Header,
            settings.Pressed,
            settings.Focus
        ];
        int[] colors = new int[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            if (!TryParseColor(values[index], out colors[index]))
            {
                error = names[index] + " must use the format #RRGGBB.";
                return false;
            }
        }

        palette = new ThemePalette(
            nativeMode,
            colors[0],
            colors[1],
            colors[2],
            colors[3],
            colors[4],
            colors[5],
            colors[6],
            colors[7],
            colors[8],
            colors[9],
            colors[10],
            colors[11],
            colors[12],
            colors[13],
            colors[14],
            colors[15],
            colors[16],
            colors[17],
            colors[18],
            colors[19],
            colors[20],
            colors[21],
            colors[22],
            colors[23],
            colors[24],
            colors[25]);
        return true;
    }

    private static ThemePalette LoadExisting(string themeName, string path, out string? error)
    {
        string loadError;
        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            ThemeSettings? settings = JsonSerializer.Deserialize(
                json,
                LogBladeJsonSerializerContext.Default.ThemeSettings);
            string? validationError = null;
            if (settings is not null &&
                TryCreatePalette(settings, out ThemePalette palette, out validationError))
            {
                error = null;
                return palette;
            }

            loadError = validationError ?? "Theme settings must contain a complete palette.";
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            loadError = "Could not read theme settings: " + ex.Message;
        }

        error = RecoverInvalidBuiltInTheme(themeName, path, loadError);
        return DefaultPalette;
    }

    private static void Create(string path, ThemeSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        byte[] bytes = Serialize(settings);
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        stream.Write(bytes);
    }

    private static string RecoverInvalidBuiltInTheme(string themeName, string path, string loadError)
    {
        ThemeSettings? builtInSettings = CreateBuiltInSettings(themeName);
        if (builtInSettings is null)
        {
            return loadError;
        }

        string backupPath;
        try
        {
            backupPath = CreateBackup(path);
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            return loadError + Environment.NewLine +
                "Could not back up the invalid theme file: " + ex.Message +
                Environment.NewLine + "The original theme file was not changed.";
        }

        try
        {
            Replace(path, builtInSettings);
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            return loadError + Environment.NewLine +
                "The invalid theme file was backed up to '" + backupPath +
                "', but it could not be replaced: " + ex.Message;
        }

        return loadError + Environment.NewLine +
            "The invalid theme file was backed up to '" + backupPath +
            "' and replaced with the built-in '" + themeName + "' theme.";
    }

    private static string CreateBackup(string path)
    {
        string directory = Path.GetDirectoryName(path) ?? ".";
        string fileName = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture);
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        for (int suffix = 0; ; suffix++)
        {
            string suffixText = suffix == 0 ? string.Empty : "-" + suffix.ToString(CultureInfo.InvariantCulture);
            string backupPath = Path.Combine(
                directory,
                fileName + ".backup-" + timestamp + suffixText + extension);
            FileStream backup;
            try
            {
                backup = new FileStream(
                    backupPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.Read);
            }
            catch (IOException) when (File.Exists(backupPath))
            {
                continue;
            }

            try
            {
                using (backup)
                {
                    source.CopyTo(backup);
                    backup.Flush(flushToDisk: true);
                }

                return backupPath;
            }
            catch
            {
                TryDelete(backupPath);
                throw;
            }
        }
    }

    private static void Replace(string path, ThemeSettings settings)
    {
        byte[] bytes = Serialize(settings);
        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.Read))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            TryDelete(temporaryPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
        }
    }

    private static byte[] Serialize(ThemeSettings settings)
    {
        string json = JsonSerializer.Serialize(
            settings,
            LogBladeJsonSerializerContext.Default.ThemeSettings);
        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
    }

    private static void EnsureBuiltInThemeFile(
        string applicationBaseDirectory,
        string themeName,
        ThemeSettings settings,
        ref List<string>? errors)
    {
        string path = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, themeName);
        if (File.Exists(path))
        {
            return;
        }

        try
        {
            Create(path, settings);
        }
        catch (IOException) when (File.Exists(path))
        {
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            errors ??= [];
            errors.Add(path + ": " + ex.Message);
        }
    }

    private static ThemeSettings? CreateBuiltInSettings(string themeName) => themeName switch
    {
        DefaultThemeName => CreateDefaultSettings(),
        LightThemeName => CreateLightSettings(),
        _ => null
    };

    private static ThemePalette GetBuiltInPalette(string themeName) =>
        string.Equals(themeName, LightThemeName, StringComparison.Ordinal)
            ? LightPalette
            : DefaultPalette;

    private static ThemePalette ParseDefaultPalette()
        => ParseBuiltInPalette(CreateDefaultSettings(), DefaultThemeName);

    private static ThemePalette ParseBuiltInPalette(ThemeSettings settings, string themeName)
    {
        if (!TryCreatePalette(settings, out ThemePalette palette, out _))
        {
            throw new InvalidOperationException("The built-in theme palette is invalid: " + themeName);
        }

        return palette;
    }

    private static bool TryParseColor(string? value, out int color)
    {
        color = 0;
        if (value is null || value.Length != 7 || value[0] != '#' ||
            !int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
        {
            return false;
        }

        color = NativeMethods.RGB(
            (byte)((rgb >> 16) & 0xFF),
            (byte)((rgb >> 8) & 0xFF),
            (byte)(rgb & 0xFF));
        return true;
    }

    private static bool IsRecoverableFileError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or NotSupportedException;
}
