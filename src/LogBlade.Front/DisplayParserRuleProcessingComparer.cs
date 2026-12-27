using System;

internal static class DisplayParserRuleProcessingComparer
{
    public static bool AreEquivalent(DisplayParserRule? left, DisplayParserRule? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left?.Stages is null || right?.Stages is null || left.Stages.Count != right.Stages.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Stages.Count; i++)
        {
            if (!AreEquivalent(left.Stages[i], right.Stages[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreEquivalent(DisplayParserStage? left, DisplayParserStage? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null ||
            left.Mode != right.Mode ||
            !AreEquivalentText(left.Rule, right.Rule))
        {
            return false;
        }

        return left.Mode switch
        {
            DisplayParserMode.Regex or DisplayParserMode.RegexReplace =>
                AreEquivalentText(left.Template, right.Template),
            DisplayParserMode.Table => AreEquivalentText(left.Template, right.Template) &&
                AreEquivalentText(left.ColumnDefinitions, right.ColumnDefinitions),
            DisplayParserMode.Json => true,
            DisplayParserMode.Filter => SameFilterOptions(left, right),
            // Local files can contain a mode from another version. Compare all its fields.
            _ => AreEquivalentText(left.Template, right.Template) && SameFilterOptions(left, right)
        };
    }

    private static bool SameFilterOptions(DisplayParserStage left, DisplayParserStage right) =>
        left.UseRegex == right.UseRegex && left.IgnoreCase == right.IgnoreCase && left.InvertMatch == right.InvertMatch;

    private static bool AreEquivalentText(string? left, string? right) =>
        string.Equals(left ?? string.Empty, right ?? string.Empty, StringComparison.Ordinal);
}
