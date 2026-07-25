using System;

internal static class RegexRuntimeConfiguration
{
    internal const string MaxAutomataSizeKey = "REGEX_NONBACKTRACKING_MAX_AUTOMATA_SIZE";

    public static void Apply(int maxAutomataSize)
    {
        if (maxAutomataSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAutomataSize));
        }

        AppContext.SetData(MaxAutomataSizeKey, maxAutomataSize);
    }
}
