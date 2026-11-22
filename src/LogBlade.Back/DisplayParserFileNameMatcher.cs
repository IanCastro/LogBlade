using System;
using System.Text.RegularExpressions;

public static class DisplayParserFileNameMatcher
{
    public static void ValidatePattern(string? pattern)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return;
        }

        _ = CreateRegex(pattern);
    }

    public static bool IsMatch(string? pattern, string fileName)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(fileName);
        return CreateRegex(pattern).IsMatch(fileName);
    }

    private static Regex CreateRegex(string pattern)
    {
        try
        {
            return LogRegex.Create("\\A(?:" + pattern + ")\\z", ignoreCase: true);
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentException("File name Regex error: " + ex.Message, nameof(pattern), ex);
        }
    }
}
