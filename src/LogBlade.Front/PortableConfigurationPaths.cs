using System;
using System.IO;

internal static class PortableConfigurationPaths
{
    private const string ApplicationSettingsFileName = "app-settings.json";
    private const string ParserRulesFileName = "parser-rules.json";
    private const string HighlightRulesFileName = "highlighting-rules.json";

    public static string ApplicationSettingsPath => ResolveApplicationSettingsPath(AppContext.BaseDirectory);

    public static string ParserRulesPath => ResolveParserRulesPath(AppContext.BaseDirectory);

    public static string HighlightRulesPath => ResolveHighlightRulesPath(AppContext.BaseDirectory);

    internal static string ResolveApplicationSettingsPath(string applicationBaseDirectory) =>
        Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            ApplicationSettingsFileName);

    internal static string ResolveParserRulesPath(string applicationBaseDirectory) =>
        Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            ParserRulesFileName);

    internal static string ResolveHighlightRulesPath(string applicationBaseDirectory) =>
        Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            HighlightRulesFileName);

    internal static string ResolveThemeSettingsPath(string applicationBaseDirectory, string themeName)
    {
        if (!IsValidThemeName(themeName))
        {
            throw new ArgumentException("Theme names may contain only letters, numbers, '_' and '-'.", nameof(themeName));
        }

        return Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            themeName + ".lbt");
    }

    internal static bool IsValidThemeName(string themeName)
    {
        if (string.IsNullOrEmpty(themeName))
        {
            return false;
        }

        foreach (char value in themeName)
        {
            bool valid = value is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-';
            if (!valid)
            {
                return false;
            }
        }

        return !string.Equals(themeName, "CON", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(themeName, "PRN", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(themeName, "AUX", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(themeName, "NUL", StringComparison.OrdinalIgnoreCase) &&
            !(themeName.Length == 4 && themeName[3] is >= '1' and <= '9' &&
                (themeName.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                    themeName.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)));
    }

    internal static string ResolveConfigurationDirectory(string applicationBaseDirectory) =>
        Path.Combine(Path.GetFullPath(applicationBaseDirectory), ".local");
}
