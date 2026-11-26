using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

internal enum ThemeNativeMode
{
    Dark,
    Light,
    System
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

internal readonly record struct ThemeColorSource(int Value, bool IsSystemColor)
{
    public int Resolve(Func<int, int> systemColorResolver) =>
        IsSystemColor ? systemColorResolver(Value) : Value;
}

internal sealed record ThemeDefinition(
    ThemeNativeMode NativeMode,
    ThemeColorSource Background,
    ThemeColorSource Surface,
    ThemeColorSource Control,
    ThemeColorSource Button,
    ThemeColorSource Border,
    ThemeColorSource GridLine,
    ThemeColorSource Text,
    ThemeColorSource MutedText,
    ThemeColorSource DisabledText,
    ThemeColorSource SecondaryText,
    ThemeColorSource TooltipBackground,
    ThemeColorSource TooltipText,
    ThemeColorSource TrailingArea,
    ThemeColorSource Selection,
    ThemeColorSource SelectionText,
    ThemeColorSource InactiveSelection,
    ThemeColorSource Accent,
    ThemeColorSource Progress,
    ThemeColorSource Link,
    ThemeColorSource LinkFocus,
    ThemeColorSource Hover,
    ThemeColorSource InteractiveBorder,
    ThemeColorSource DataRow,
    ThemeColorSource Header,
    ThemeColorSource Pressed,
    ThemeColorSource Focus)
{
    public bool FollowsWindowsHighContrast { get; init; }

    public bool UsesSystemColors =>
        Background.IsSystemColor ||
        Surface.IsSystemColor ||
        Control.IsSystemColor ||
        Button.IsSystemColor ||
        Border.IsSystemColor ||
        GridLine.IsSystemColor ||
        Text.IsSystemColor ||
        MutedText.IsSystemColor ||
        DisabledText.IsSystemColor ||
        SecondaryText.IsSystemColor ||
        TooltipBackground.IsSystemColor ||
        TooltipText.IsSystemColor ||
        TrailingArea.IsSystemColor ||
        Selection.IsSystemColor ||
        SelectionText.IsSystemColor ||
        InactiveSelection.IsSystemColor ||
        Accent.IsSystemColor ||
        Progress.IsSystemColor ||
        Link.IsSystemColor ||
        LinkFocus.IsSystemColor ||
        Hover.IsSystemColor ||
        InteractiveBorder.IsSystemColor ||
        DataRow.IsSystemColor ||
        Header.IsSystemColor ||
        Pressed.IsSystemColor ||
        Focus.IsSystemColor;

    public ThemePalette ResolveEffectivePalette(
        bool? windowsHighContrastEnabled,
        Func<int, int>? systemColorResolver = null) =>
        FollowsWindowsHighContrast && windowsHighContrastEnabled != true
            ? ThemeSettingsStore.HighContrastFallbackPalette
            : ResolvePalette(systemColorResolver);

    public ThemePalette ResolvePalette(Func<int, int>? systemColorResolver = null)
    {
        systemColorResolver ??= NativeMethods.GetSysColor;
        return new ThemePalette(
            NativeMode,
            Background.Resolve(systemColorResolver),
            Surface.Resolve(systemColorResolver),
            Control.Resolve(systemColorResolver),
            Button.Resolve(systemColorResolver),
            Border.Resolve(systemColorResolver),
            GridLine.Resolve(systemColorResolver),
            Text.Resolve(systemColorResolver),
            MutedText.Resolve(systemColorResolver),
            DisabledText.Resolve(systemColorResolver),
            SecondaryText.Resolve(systemColorResolver),
            TooltipBackground.Resolve(systemColorResolver),
            TooltipText.Resolve(systemColorResolver),
            TrailingArea.Resolve(systemColorResolver),
            Selection.Resolve(systemColorResolver),
            SelectionText.Resolve(systemColorResolver),
            InactiveSelection.Resolve(systemColorResolver),
            Accent.Resolve(systemColorResolver),
            Progress.Resolve(systemColorResolver),
            Link.Resolve(systemColorResolver),
            LinkFocus.Resolve(systemColorResolver),
            Hover.Resolve(systemColorResolver),
            InteractiveBorder.Resolve(systemColorResolver),
            DataRow.Resolve(systemColorResolver),
            Header.Resolve(systemColorResolver),
            Pressed.Resolve(systemColorResolver),
            Focus.Resolve(systemColorResolver));
    }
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
    public const string HighContrastThemeName = "high-contrast-theme";

    private static readonly Dictionary<string, int> s_systemColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Scrollbar"] = NativeMethods.COLOR_SCROLLBAR,
        ["Desktop"] = NativeMethods.COLOR_DESKTOP,
        ["ActiveCaption"] = NativeMethods.COLOR_ACTIVECAPTION,
        ["InactiveCaption"] = NativeMethods.COLOR_INACTIVECAPTION,
        ["Menu"] = NativeMethods.COLOR_MENU,
        ["Window"] = NativeMethods.COLOR_WINDOW,
        ["WindowFrame"] = NativeMethods.COLOR_WINDOWFRAME,
        ["MenuText"] = NativeMethods.COLOR_MENUTEXT,
        ["WindowText"] = NativeMethods.COLOR_WINDOWTEXT,
        ["CaptionText"] = NativeMethods.COLOR_CAPTIONTEXT,
        ["ActiveBorder"] = NativeMethods.COLOR_ACTIVEBORDER,
        ["InactiveBorder"] = NativeMethods.COLOR_INACTIVEBORDER,
        ["AppWorkspace"] = NativeMethods.COLOR_APPWORKSPACE,
        ["Highlight"] = NativeMethods.COLOR_HIGHLIGHT,
        ["HighlightText"] = NativeMethods.COLOR_HIGHLIGHTTEXT,
        ["ButtonFace"] = NativeMethods.COLOR_BTNFACE,
        ["ButtonShadow"] = NativeMethods.COLOR_BTNSHADOW,
        ["GrayText"] = NativeMethods.COLOR_GRAYTEXT,
        ["ButtonText"] = NativeMethods.COLOR_BTNTEXT,
        ["InactiveCaptionText"] = NativeMethods.COLOR_INACTIVECAPTIONTEXT,
        ["ButtonHighlight"] = NativeMethods.COLOR_BTNHIGHLIGHT,
        ["ButtonDarkShadow"] = NativeMethods.COLOR_3DDKSHADOW,
        ["ButtonLight"] = NativeMethods.COLOR_3DLIGHT,
        ["InfoText"] = NativeMethods.COLOR_INFOTEXT,
        ["InfoBackground"] = NativeMethods.COLOR_INFOBK,
        ["HotLight"] = NativeMethods.COLOR_HOTLIGHT,
        ["GradientActiveCaption"] = NativeMethods.COLOR_GRADIENTACTIVECAPTION,
        ["GradientInactiveCaption"] = NativeMethods.COLOR_GRADIENTINACTIVECAPTION,
        ["MenuHighlight"] = NativeMethods.COLOR_MENUHILIGHT,
        ["MenuBar"] = NativeMethods.COLOR_MENUBAR
    };

    public static ThemeDefinition DefaultDefinition { get; } =
        ParseBuiltInDefinition(CreateDefaultSettings(), DefaultThemeName);

    public static ThemeDefinition LightDefinition { get; } =
        ParseBuiltInDefinition(CreateLightSettings(), LightThemeName);

    public static ThemeDefinition HighContrastDefinition { get; } =
        ParseBuiltInDefinition(CreateHighContrastSettings(), HighContrastThemeName);

    public static ThemePalette DefaultPalette { get; } = DefaultDefinition.ResolvePalette();

    public static ThemePalette LightPalette { get; } = LightDefinition.ResolvePalette();

    public static ThemePalette HighContrastPalette => HighContrastDefinition.ResolvePalette();

    internal static ThemePalette HighContrastFallbackPalette { get; } =
        ParseBuiltInDefinition(CreateHighContrastFallbackSettings(), "high-contrast-fallback").ResolvePalette();

    public static bool IsBuiltInThemeName(string? themeName) =>
        string.Equals(themeName, DefaultThemeName, StringComparison.Ordinal) ||
        string.Equals(themeName, LightThemeName, StringComparison.Ordinal) ||
        string.Equals(themeName, HighContrastThemeName, StringComparison.Ordinal);

    public static string GetStorePath(string themeName) =>
        PortableConfigurationPaths.ResolveThemeSettingsPath(AppContext.BaseDirectory, themeName);

    public static ThemePalette LoadOrCreate(string themeName, out string? error)
        => LoadDefinitionOrCreate(themeName, out error).ResolvePalette();

    public static ThemeDefinition LoadDefinitionOrCreate(string themeName, out string? error)
    {
        string path;
        try
        {
            path = GetStorePath(themeName);
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return DefaultDefinition;
        }

        return LoadDefinitionOrCreate(themeName, path, out error);
    }

    public static void EnsureBuiltInThemeFiles(out string? error) =>
        EnsureBuiltInThemeFiles(AppContext.BaseDirectory, out error);

    internal static void EnsureBuiltInThemeFiles(string applicationBaseDirectory, out string? error)
    {
        List<string>? errors = null;
        EnsureBuiltInThemeFile(applicationBaseDirectory, DefaultThemeName, CreateDefaultSettings(), ref errors);
        EnsureBuiltInThemeFile(applicationBaseDirectory, LightThemeName, CreateLightSettings(), ref errors);
        EnsureBuiltInThemeFile(
            applicationBaseDirectory,
            HighContrastThemeName,
            CreateHighContrastSettings(),
            ref errors);
        error = errors is null ? null : string.Join(Environment.NewLine, errors);
    }

    internal static ThemePalette LoadOrCreate(string themeName, string path, out string? error)
        => LoadDefinitionOrCreate(themeName, path, out error).ResolvePalette();

    internal static ThemeDefinition LoadDefinitionOrCreate(string themeName, string path, out string? error)
    {
        error = null;
        if (!File.Exists(path))
        {
            ThemeSettings? builtInSettings = CreateBuiltInSettings(themeName);
            if (builtInSettings is null)
            {
                error = "Theme settings file was not found: " + path;
                return DefaultDefinition;
            }

            try
            {
                Create(path, builtInSettings);
                return GetBuiltInDefinition(themeName);
            }
            catch (IOException) when (File.Exists(path))
            {
                return LoadExistingDefinition(themeName, path, out error);
            }
            catch (Exception ex) when (IsRecoverableFileError(ex))
            {
                error = "Could not create theme settings: " + ex.Message;
                return DefaultDefinition;
            }
        }

        return LoadExistingDefinition(themeName, path, out error);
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

    internal static ThemeSettings CreateHighContrastSettings() => new()
    {
        NativeMode = "System",
        Background = "System:Window",
        Surface = "System:ButtonFace",
        Control = "System:Window",
        Button = "System:ButtonFace",
        Border = "System:ButtonShadow",
        GridLine = "System:ButtonShadow",
        Text = "System:WindowText",
        MutedText = "System:GrayText",
        DisabledText = "System:GrayText",
        SecondaryText = "System:WindowText",
        TooltipBackground = "System:InfoBackground",
        TooltipText = "System:InfoText",
        TrailingArea = "System:ButtonFace",
        Selection = "System:Highlight",
        SelectionText = "System:HighlightText",
        InactiveSelection = "System:ButtonFace",
        Accent = "System:HotLight",
        Progress = "System:Highlight",
        Link = "System:HotLight",
        LinkFocus = "System:WindowText",
        Hover = "System:ButtonFace",
        InteractiveBorder = "System:WindowText",
        DataRow = "System:Window",
        Header = "System:ButtonFace",
        Pressed = "System:ButtonFace",
        Focus = "System:WindowText"
    };

    private static ThemeSettings CreateHighContrastFallbackSettings() => new()
    {
        NativeMode = "Dark",
        Background = "#000000",
        Surface = "#101010",
        Control = "#000000",
        Button = "#000000",
        Border = "#FFFFFF",
        GridLine = "#767676",
        Text = "#FFFFFF",
        MutedText = "#BFBFBF",
        DisabledText = "#BFBFBF",
        SecondaryText = "#FFFFFF",
        TooltipBackground = "#000000",
        TooltipText = "#FFFFFF",
        TrailingArea = "#1A1A1A",
        Selection = "#FFFF00",
        SelectionText = "#000000",
        InactiveSelection = "#303030",
        Accent = "#FFFF00",
        Progress = "#006D78",
        Link = "#00E5FF",
        LinkFocus = "#FFFF00",
        Hover = "#1A1A1A",
        InteractiveBorder = "#FFFFFF",
        DataRow = "#000000",
        Header = "#101010",
        Pressed = "#303030",
        Focus = "#FFFF00"
    };

    internal static bool TryCreatePalette(ThemeSettings settings, out ThemePalette palette, out string? error)
    {
        if (!TryCreateDefinition(settings, out ThemeDefinition definition, out error))
        {
            palette = null!;
            return false;
        }

        palette = definition.ResolvePalette();
        return true;
    }

    internal static bool TryCreateDefinition(
        ThemeSettings settings,
        out ThemeDefinition definition,
        out string? error)
    {
        definition = null!;
        error = null;
        ThemeNativeMode nativeMode;
        if (string.Equals(settings.NativeMode, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            nativeMode = ThemeNativeMode.Dark;
        }
        else if (string.Equals(settings.NativeMode, "Light", StringComparison.OrdinalIgnoreCase))
        {
            nativeMode = ThemeNativeMode.Light;
        }
        else if (string.Equals(settings.NativeMode, "System", StringComparison.OrdinalIgnoreCase))
        {
            nativeMode = ThemeNativeMode.System;
        }
        else
        {
            error = "NativeMode must be 'Dark', 'Light' or 'System'.";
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
        ThemeColorSource[] colors = new ThemeColorSource[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            if (!TryParseColorSource(values[index], out colors[index]))
            {
                error = names[index] + " must use #RRGGBB or System:<name>.";
                return false;
            }
        }

        definition = new ThemeDefinition(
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

    private static ThemeDefinition LoadExistingDefinition(string themeName, string path, out string? error)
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
                TryCreateDefinition(settings, out ThemeDefinition definition, out validationError))
            {
                error = null;
                return SetThemeBehavior(definition, themeName);
            }

            loadError = validationError ?? "Theme settings must contain a complete palette.";
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            loadError = "Could not read theme settings: " + ex.Message;
        }

        error = RecoverInvalidBuiltInTheme(themeName, path, loadError);
        return DefaultDefinition;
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
        HighContrastThemeName => CreateHighContrastSettings(),
        _ => null
    };

    private static ThemeDefinition GetBuiltInDefinition(string themeName) => themeName switch
    {
        LightThemeName => LightDefinition,
        HighContrastThemeName => HighContrastDefinition,
        _ => DefaultDefinition
    };

    private static ThemeDefinition ParseBuiltInDefinition(ThemeSettings settings, string themeName)
    {
        if (!TryCreateDefinition(settings, out ThemeDefinition definition, out _))
        {
            throw new InvalidOperationException("The built-in theme palette is invalid: " + themeName);
        }

        return SetThemeBehavior(definition, themeName);
    }

    private static ThemeDefinition SetThemeBehavior(ThemeDefinition definition, string themeName) =>
        string.Equals(themeName, HighContrastThemeName, StringComparison.Ordinal)
            ? definition with { FollowsWindowsHighContrast = true }
            : definition;

    private static bool TryParseColorSource(string? value, out ThemeColorSource color)
    {
        color = default;
        if (value is not null && value.StartsWith("System:", StringComparison.OrdinalIgnoreCase))
        {
            string systemColorName = value["System:".Length..];
            if (s_systemColors.TryGetValue(systemColorName, out int systemColorIndex))
            {
                color = new ThemeColorSource(systemColorIndex, IsSystemColor: true);
                return true;
            }

            return false;
        }

        if (value is null || value.Length != 7 || value[0] != '#' ||
            !int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb))
        {
            return false;
        }

        color = new ThemeColorSource(
            NativeMethods.RGB(
                (byte)((rgb >> 16) & 0xFF),
                (byte)((rgb >> 8) & 0xFF),
                (byte)(rgb & 0xFF)),
            IsSystemColor: false);
        return true;
    }

    private static bool IsRecoverableFileError(Exception ex)
        => ex is IOException or UnauthorizedAccessException or NotSupportedException;
}
