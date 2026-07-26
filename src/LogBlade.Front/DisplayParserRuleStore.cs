using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class DisplayParserRuleStore
{
    public static string StorePath => PortableConfigurationPaths.ParserRulesPath;

    public static List<DisplayParserRule> Load()
    {
        return TryLoad(StorePath, out List<DisplayParserRule> rules, out _)
            ? rules
            : new List<DisplayParserRule>();
    }

    public static bool TryLoad(out List<DisplayParserRule> rules, out Exception? error) =>
        TryLoad(StorePath, out rules, out error);

    internal static bool TryLoad(string path, out List<DisplayParserRule> rules, out Exception? error)
    {
        if (!File.Exists(path))
        {
            rules = new List<DisplayParserRule>();
            error = null;
            return true;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            rules = JsonSerializer.Deserialize(json, LogBladeJsonSerializerContext.Default.ListDisplayParserRule) ?? new List<DisplayParserRule>();
            rules.RemoveAll(rule => rule.Stages is null || rule.Stages.Count == 0);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            rules = new List<DisplayParserRule>();
            error = ex;
            return false;
        }
    }

    public static void Save(IReadOnlyList<DisplayParserRule> rules)
    {
        string path = StorePath;
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        string json = JsonSerializer.Serialize(new List<DisplayParserRule>(rules), LogBladeJsonSerializerContext.Default.ListDisplayParserRule);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

}
