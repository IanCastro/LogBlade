using System;
using System.Globalization;

internal readonly record struct FileSizeText(string Compact, string Detailed);

internal readonly record struct ContentFileSizeState(
    long ConfirmedSize,
    long ObservedSize,
    bool IsObservedKnown)
{
    public static ContentFileSizeState Known(long size)
    {
        size = Math.Max(0, size);
        return new ContentFileSizeState(size, size, IsObservedKnown: true);
    }

    public ContentFileSizeState Observe(long size)
    {
        size = Math.Max(0, size);
        long confirmedSize = size > 0 || ConfirmedSize == 0
            ? size
            : ConfirmedSize;
        return new ContentFileSizeState(confirmedSize, size, IsObservedKnown: true);
    }
}

internal static class FileSizeFormatter
{
    private static readonly string[] s_units = { "B", "KB", "MB", "GB", "TB" };

    public static FileSizeText Format(long byteCount)
    {
        byteCount = Math.Max(0, byteCount);
        double value = byteCount;
        int unitIndex = 0;
        while (value >= 1024d && unitIndex < s_units.Length - 1)
        {
            value /= 1024d;
            unitIndex++;
        }

        string compact = unitIndex == 0
            ? byteCount.ToString(CultureInfo.InvariantCulture) + " B"
            : value.ToString("0.#", CultureInfo.InvariantCulture) + " " + s_units[unitIndex];
        string exactUnit = byteCount == 1 ? "byte" : "bytes";
        string detailed = compact + " (" +
            byteCount.ToString("N0", CultureInfo.InvariantCulture) +
            " " + exactUnit + ")";
        return new FileSizeText(compact, detailed);
    }

    public static string SelectForWidth(long byteCount, int maxWidth, Func<string, int> measureText)
    {
        ArgumentNullException.ThrowIfNull(measureText);
        FileSizeText text = Format(byteCount);
        return measureText(text.Detailed) <= Math.Max(0, maxWidth)
            ? text.Detailed
            : text.Compact;
    }
}
