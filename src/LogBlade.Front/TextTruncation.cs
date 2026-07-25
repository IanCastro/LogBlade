using System;

internal static class TextTruncation
{
    public static string WithEllipsis(string value, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (maxLength < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(maxLength), "Maximum length must allow an ellipsis.");
        }

        if (value.Length <= maxLength)
        {
            return value;
        }

        int prefixLength = maxLength - 3;
        if (prefixLength > 0 &&
            prefixLength < value.Length &&
            char.IsHighSurrogate(value[prefixLength - 1]) &&
            char.IsLowSurrogate(value[prefixLength]))
        {
            prefixLength--;
        }

        return value[..prefixLength] + "...";
    }
}
