using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class HighlightRuleStore
{
    public static string StorePath => PortableConfigurationPaths.HighlightRulesPath;

    public static List<HighlightRule> Load()
    {
        return TryLoad(StorePath, out List<HighlightRule> rules, out _)
            ? rules
            : new List<HighlightRule>();
    }

    public static bool TryLoad(out List<HighlightRule> rules, out Exception? error) =>
        TryLoad(StorePath, out rules, out error);

    internal static bool TryLoad(string path, out List<HighlightRule> rules, out Exception? error)
    {
        if (!File.Exists(path))
        {
            rules = new List<HighlightRule>();
            error = null;
            return true;
        }

        try
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            rules = JsonSerializer.Deserialize(json, LogBladeJsonSerializerContext.Default.ListHighlightRule) ?? new List<HighlightRule>();
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            rules = new List<HighlightRule>();
            error = ex;
            return false;
        }
    }

    public static void Save(IReadOnlyList<HighlightRule> rules) => Save(StorePath, rules);

    internal static void Save(string path, IReadOnlyList<HighlightRule> rules)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        AtomicFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(
            new List<HighlightRule>(rules),
            LogBladeJsonSerializerContext.Default.ListHighlightRule));
    }
}
