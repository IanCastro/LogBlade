using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

internal enum ThemeNativeMode
{
    Dark,
    Light,
    System
}

internal sealed record ThemeSettings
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

    public static bool IsBuiltInThemeName(string? themeName) => GetBuiltInThemeName(themeName) is not null;

    private static string? GetBuiltInThemeName(string? themeName) =>
        string.Equals(themeName, DefaultThemeName, StringComparison.OrdinalIgnoreCase) ? DefaultThemeName :
        string.Equals(themeName, LightThemeName, StringComparison.OrdinalIgnoreCase) ? LightThemeName :
        string.Equals(themeName, HighContrastThemeName, StringComparison.OrdinalIgnoreCase) ? HighContrastThemeName : null;

    internal static string[] GetEditorThemeNames(string applicationBaseDirectory) =>
        [DefaultThemeName, LightThemeName, HighContrastThemeName, .. GetCustomThemeNames(applicationBaseDirectory)];

    internal static string[] AddEditorThemeName(IEnumerable<string> names, string themeName) =>
        [DefaultThemeName, LightThemeName, HighContrastThemeName, .. OrderCustomThemeNames(names.Append(themeName))];

    internal static (int Index, ThemeSettings? Settings, ThemeDefinition Definition) FindThemeAfterRemoval(
        string applicationBaseDirectory, string[] names, int removedIndex)
    {
        foreach (int index in Enumerable.Range(removedIndex + 1, names.Length - removedIndex - 1)
                     .Concat(Enumerable.Range(0, removedIndex).Reverse()))
        {
            string name = names[index];
            string path = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, name);
            if (TryReadThemeFile(name, path, out ThemeSettings settings, out ThemeDefinition definition, out _))
            {
                return (index, settings, definition);
            }
        }

        return (0, null, DefaultDefinition);
    }

    internal static string[] GetCustomThemeNames(string applicationBaseDirectory)
    {
        string directory = PortableConfigurationPaths.ResolveConfigurationDirectory(applicationBaseDirectory);
        return OrderCustomThemeNames(EnumerateThemeNames(directory)).ToArray();
    }

    private static IEnumerable<string> OrderCustomThemeNames(IEnumerable<string> names) =>
        names.Where(name => !IsBuiltInThemeName(name))
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> EnumerateThemeNames(string directory) =>
        !Directory.Exists(directory)
            ? []
            : Directory.EnumerateFiles(directory, "*.lbt")
                .Select(path => Path.GetFileNameWithoutExtension(path))
                .Where(PortableConfigurationPaths.IsValidThemeName);

    internal static bool TrySuggestThemeCopyName(
        string applicationBaseDirectory, string sourceName, IEnumerable<string> editorThemeNames,
        out string copyName, out string? error)
    {
        copyName = "";
        string prefix = sourceName + "-copy";
        string name = prefix;
        try
        {
            string directory = PortableConfigurationPaths.ResolveConfigurationDirectory(applicationBaseDirectory);
            var names = EnumerateThemeNames(directory).Concat(editorThemeNames).ToHashSet(StringComparer.OrdinalIgnoreCase);
            for (int suffix = 2; names.Contains(name); suffix++)
            {
                name = prefix + "-" + suffix.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            error = "Could not list saved themes: " + ex.Message;
            return false;
        }

        error = null;
        copyName = name;
        return true;
    }

    internal static bool TryDeleteCustomTheme(
        string applicationBaseDirectory, string themeName, string replacementName,
        out bool selectionReplaced, out string? error)
    {
        selectionReplaced = false;
        if (!PortableConfigurationPaths.IsValidThemeName(themeName) || IsBuiltInThemeName(themeName))
        {
            error = "Only saved custom themes can be deleted.";
            return false;
        }

        if (string.Equals(themeName, replacementName, StringComparison.OrdinalIgnoreCase))
        {
            error = "Choose a different replacement theme.";
            return false;
        }

        string path = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, themeName);
        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(applicationBaseDirectory);
        if (!ApplicationSettingsStore.TryReplaceTheme(settingsPath, themeName, replacementName, out selectionReplaced, out error))
        {
            return false;
        }

        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            error = "Could not delete theme: " + ex.Message;
            if (selectionReplaced)
            {
                if (ApplicationSettingsStore.TryReplaceTheme(settingsPath, replacementName, themeName, out _, out string? restoreError))
                {
                    selectionReplaced = false;
                }
                else
                {
                    error += Environment.NewLine + "Could not restore the previous theme selection: " + restoreError;
                }
            }

            return false;
        }
    }

    internal static bool TryRenameCustomTheme(
        string applicationBaseDirectory, string oldName, string newName, ThemeSettings originalSettings, ThemeSettings? editedSettings,
        bool select, out bool selectionChanged, out string? error)
    {
        selectionChanged = false;
        if (!PortableConfigurationPaths.IsValidThemeName(oldName) || IsBuiltInThemeName(oldName) ||
            !PortableConfigurationPaths.IsValidThemeName(newName) || IsBuiltInThemeName(newName) || oldName == newName)
        {
            error = "Choose a different, non-reserved name with letters, numbers, '_' or '-'.";
            return false;
        }

        if (editedSettings is not null && !TryCreateDefinition(editedSettings, out _, out error))
        {
            return false;
        }

        string oldPath = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, oldName);
        string newPath = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, newName);
        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(applicationBaseDirectory);
        string? stagedOriginal = null;
        string? previousSelection = null;
        byte[]? publishedBytes = null;
        try
        {
            if (EnumerateThemeNames(Path.GetDirectoryName(oldPath)!).Any(name =>
                    name != oldName && string.Equals(name, newName, StringComparison.OrdinalIgnoreCase)))
            {
                error = "A theme with this name already exists.";
                return false;
            }

            if (!TryReadUnchangedTheme(oldName, oldPath, originalSettings, out byte[]? original, out error))
            {
                return false;
            }

            // Keep the old name readable during the settings update unless both names alias the same file.
            if (string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
            {
                string temporaryPath = oldPath + ".rename-" + Guid.NewGuid().ToString("N");
                File.Move(oldPath, temporaryPath);
                stagedOriginal = temporaryPath;
            }

            byte[] bytes = editedSettings is null ? original : Serialize(editedSettings);
            WriteThemeFile(newPath, bytes, overwrite: false);
            publishedBytes = bytes;

            if (ApplicationSettingsStore.TryUpdateThemeSelection(
                    settingsPath, newName, select ? null : oldName, out previousSelection, out error))
            {
                DeleteThemeVersion(stagedOriginal ?? oldPath, original);
                selectionChanged = previousSelection is not null;
                return true;
            }
        }
        catch (Exception ex) when (IsRecoverableFileError(ex) || ex is JsonException)
        {
            error = "Could not rename theme: " + ex.Message;
        }

        try
        {
            if (stagedOriginal is not null)
            {
                if (publishedBytes is not null)
                {
                    DeleteThemeVersion(newPath, publishedBytes);
                }

                File.Move(stagedOriginal, oldPath);
            }

            if (previousSelection is not null && !ApplicationSettingsStore.TryReplaceTheme(
                    settingsPath, newName, previousSelection, out _, out string? restoreError))
            {
                error += Environment.NewLine + "Could not restore the previous theme selection: " + restoreError;
                return false;
            }

            if (stagedOriginal is null && publishedBytes is not null)
            {
                DeleteThemeVersion(newPath, publishedBytes);
            }
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            error += Environment.NewLine + "Could not roll back the rename: " + ex.Message;
            if (stagedOriginal is not null && File.Exists(stagedOriginal))
            {
                error += Environment.NewLine + "Original theme: " + stagedOriginal;
            }
        }

        return false;
    }

    private static void DeleteThemeVersion(string path, byte[] expected)
    {
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(expected))
        {
            throw new IOException("The theme file changed during the rename: " + path);
        }

        File.Delete(path);
    }

    internal static bool TrySaveCustomThemeAndSelect(
        string applicationBaseDirectory,
        string themeName,
        ThemeSettings settings,
        ThemeSettings? originalSettings,
        out string? error) =>
        TrySaveCustomTheme(applicationBaseDirectory, themeName, settings, originalSettings, select: true, out error);

    internal static bool TrySaveCustomTheme(
        string applicationBaseDirectory,
        string themeName,
        ThemeSettings settings,
        ThemeSettings? originalSettings,
        out string? error) =>
        TrySaveCustomTheme(applicationBaseDirectory, themeName, settings, originalSettings, select: false, out error);

    private static bool TrySaveCustomTheme(
        string applicationBaseDirectory,
        string themeName,
        ThemeSettings settings,
        ThemeSettings? originalSettings,
        bool select,
        out string? error)
    {
        if (!PortableConfigurationPaths.IsValidThemeName(themeName) || IsBuiltInThemeName(themeName))
        {
            error = "Choose a non-reserved name with letters, numbers, '_' or '-'.";
            return false;
        }

        if (!TryCreateDefinition(settings, out _, out error))
        {
            return false;
        }

        string path = PortableConfigurationPaths.ResolveThemeSettingsPath(applicationBaseDirectory, themeName);
        byte[] bytes = Serialize(settings);
        byte[]? previous = null;
        bool isNew = originalSettings is null;
        try
        {
            if (originalSettings is null)
            {
                string directory = Path.GetDirectoryName(path)!;
                if (EnumerateThemeNames(directory).Contains(themeName, StringComparer.OrdinalIgnoreCase))
                {
                    error = "A theme with this name already exists.";
                    return false;
                }

                Directory.CreateDirectory(directory);
            }
            else if (!TryReadUnchangedTheme(themeName, path, originalSettings, out previous, out error))
            {
                return false;
            }

            WriteThemeFile(path, bytes, overwrite: !isNew);
        }
        catch (Exception ex) when (IsRecoverableFileError(ex) || ex is JsonException)
        {
            error = "Could not save theme: " + ex.Message;
            return false;
        }

        if (!select)
        {
            return true;
        }

        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(applicationBaseDirectory);
        if (ApplicationSettingsStore.TrySetTheme(settingsPath, themeName, out error))
        {
            return true;
        }

        // Roll back only the version written by this save attempt.
        try
        {
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                throw new IOException("The theme file changed while it was being saved.");
            }

            if (previous is null)
            {
                File.Delete(path);
            }
            else
            {
                WriteThemeFile(path, previous, overwrite: true);
            }
        }
        catch (Exception ex) when (IsRecoverableFileError(ex))
        {
            error += Environment.NewLine + "Could not roll back the theme file: " + ex.Message;
        }

        return false;
    }

    private static bool TryReadUnchangedTheme(
        string themeName, string path, ThemeSettings expected, [NotNullWhen(true)] out byte[]? bytes, out string? error)
    {
        try
        {
            bytes = File.ReadAllBytes(path);
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8);
            if (TryParseTheme(themeName, reader.ReadToEnd(), out ThemeSettings current, out _, out _) && current == expected)
            {
                error = null;
                return true;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
        }

        bytes = null;
        error = "The theme was changed or removed outside the editor. Reopen it before saving your changes.";
        return false;
    }

    public static string GetStorePath(string themeName) =>
        PortableConfigurationPaths.ResolveThemeSettingsPath(AppContext.BaseDirectory, GetBuiltInThemeName(themeName) ?? themeName);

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
        themeName = GetBuiltInThemeName(themeName) ?? themeName;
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

        IReadOnlyList<ThemeColorField> fields = ThemeColorField.All;
        ThemeColorSource[] colors = new ThemeColorSource[fields.Count];
        for (int index = 0; index < fields.Count; index++)
        {
            ThemeColorField field = fields[index];
            if (!TryParseColorSource(field.Read(settings), out colors[index]))
            {
                error = field.PropertyName + " must use #RRGGBB or System:<name>.";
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
        if (TryReadThemeFile(themeName, path, out _, out ThemeDefinition definition, out error))
        {
            return definition;
        }

        error = RecoverInvalidBuiltInTheme(themeName, path, error!);
        return DefaultDefinition;
    }

    internal static bool TryReadThemeFile(
        string themeName,
        string path,
        out ThemeSettings settings,
        out ThemeDefinition definition,
        out string? error)
    {
        try
        {
            return TryParseTheme(themeName, File.ReadAllText(path, Encoding.UTF8), out settings, out definition, out error);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            settings = null!;
            definition = null!;
            error = "Could not read theme settings: " + ex.Message;
            return false;
        }
    }

    private static bool TryParseTheme(
        string themeName,
        string json,
        out ThemeSettings settings,
        out ThemeDefinition definition,
        out string? error)
    {
        settings = JsonSerializer.Deserialize(json, LogBladeJsonSerializerContext.Default.ThemeSettings)!;
        if (settings is null)
        {
            definition = null!;
            error = "Theme settings must contain a complete palette.";
            return false;
        }

        if (!TryCreateDefinition(settings, out definition, out error))
        {
            return false;
        }

        definition = SetThemeBehavior(definition, themeName);
        return true;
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

    private static void Replace(string path, ThemeSettings settings) =>
        WriteThemeFile(path, Serialize(settings), overwrite: true);

    private static void WriteThemeFile(string path, byte[] bytes, bool overwrite)
    {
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

            File.Move(temporaryPath, path, overwrite);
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
        string.Equals(themeName, HighContrastThemeName, StringComparison.OrdinalIgnoreCase)
            ? definition with { FollowsWindowsHighContrast = true }
            : definition;

    internal static bool TryParseColorSource(string? value, out ThemeColorSource color)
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
