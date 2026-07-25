using System;
using System.IO;

internal static class PortableConfigurationPaths
{
    private const string ParserRulesFileName = "parser-rules.json";
    private const string HighlightRulesFileName = "highlighting-rules.json";

    public static string ParserRulesPath => ResolveParserRulesPath(AppContext.BaseDirectory);

    public static string HighlightRulesPath => ResolveHighlightRulesPath(AppContext.BaseDirectory);

    internal static string ResolveParserRulesPath(string applicationBaseDirectory) =>
        Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            ParserRulesFileName);

    internal static string ResolveHighlightRulesPath(string applicationBaseDirectory) =>
        Path.Combine(
            ResolveConfigurationDirectory(applicationBaseDirectory),
            HighlightRulesFileName);

    private static string ResolveConfigurationDirectory(string applicationBaseDirectory) =>
        Path.Combine(Path.GetFullPath(applicationBaseDirectory), ".local");
}
