using System;
using System.Collections.Generic;

internal static class DisplayParserRuleConfigurationValidator
{
    internal static string? GetNameError(
        string name, IReadOnlyList<DisplayParserRule> rules, ParserRuleTarget target = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Name is required.";
        }

        foreach (DisplayParserRule rule in rules)
        {
            if (!target.Matches(rule) && string.Equals(rule.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return "A rule with this name already exists.";
            }
        }

        return null;
    }

    public static void Validate(DisplayParserRule rule)
    {
        DisplayParserFileNameMatcher.ValidatePattern(rule.FileNameRegex);
        DisplayParserEvaluator.ValidateRule(rule);
    }
}
