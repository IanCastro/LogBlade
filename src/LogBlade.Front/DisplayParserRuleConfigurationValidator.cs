internal static class DisplayParserRuleConfigurationValidator
{
    public static void Validate(DisplayParserRule rule)
    {
        DisplayParserFileNameMatcher.ValidatePattern(rule.FileNameRegex);
        DisplayParserEvaluator.ValidateRule(rule);
    }
}
