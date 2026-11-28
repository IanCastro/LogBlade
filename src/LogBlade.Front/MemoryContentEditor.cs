using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal readonly record struct MemoryContentEditResult(
    byte[] Content,
    long AnchorOffset,
    long ViewportOffset);

internal readonly record struct MemoryContentUndoPoint(LogContentSource Source, long? ViewportOffset)
{
    // Memory edits only add or remove bytes; unchanged length means there was no edit.
    public static MemoryContentUndoPoint? Capture(LogContentSource source, byte[] editedContent, long? viewportOffset)
        => !source.IsFile && source.Length != editedContent.LongLength
            ? new MemoryContentUndoPoint(source, viewportOffset)
            : null;
}

internal static class MemoryContentEditor
{
    private readonly record struct ByteRange(int Start, int End);

    public static byte[] Append(
        LogContentSource source,
        DetectedEncodingInfo detectedEncoding,
        string text)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(text);
        EnsureMemorySource(source);

        byte[] current = ReadAllBytes(source);
        if (current.Length == 0)
        {
            byte[] preamble = Encoding.UTF8.GetPreamble();
            byte[] utf8Text = Encoding.UTF8.GetBytes(text);
            byte[] initial = new byte[checked(preamble.Length + utf8Text.Length)];
            Buffer.BlockCopy(preamble, 0, initial, 0, preamble.Length);
            Buffer.BlockCopy(utf8Text, 0, initial, preamble.Length, utf8Text.Length);
            return initial;
        }

        byte[] appended = detectedEncoding.Encoding.GetBytes(text);
        bool addSeparator = current.Length > detectedEncoding.DataOffset &&
            !EndsWithLineBreak(current, detectedEncoding.Kind) &&
            text.Length > 0 &&
            text[0] is not ('\r' or '\n');
        byte[] separator = addSeparator
            ? detectedEncoding.Encoding.GetBytes("\r\n")
            : Array.Empty<byte>();

        int length = checked(current.Length + separator.Length + appended.Length);
        byte[] result = new byte[length];
        Buffer.BlockCopy(current, 0, result, 0, current.Length);
        Buffer.BlockCopy(separator, 0, result, current.Length, separator.Length);
        Buffer.BlockCopy(appended, 0, result, current.Length + separator.Length, appended.Length);
        return result;
    }

    public static MemoryContentEditResult DeleteRows(
        LogContentSource source,
        DetectedEncodingInfo detectedEncoding,
        IReadOnlyList<ViewportRowSelectionKey> selectedRows,
        long? viewportOffset = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(selectedRows);
        EnsureMemorySource(source);

        byte[] current = ReadAllBytes(source);
        if (selectedRows.Count == 0)
        {
            long unchangedOffset = Math.Clamp(
                viewportOffset ?? detectedEncoding.DataOffset,
                detectedEncoding.DataOffset,
                current.LongLength);
            return new MemoryContentEditResult(
                current,
                detectedEncoding.DataOffset,
                unchangedOffset);
        }

        List<ByteRange> ranges = BuildDeletionRanges(
            current,
            checked((int)detectedEncoding.DataOffset),
            detectedEncoding.Kind,
            selectedRows);
        if (ranges.Count == 0)
        {
            long unchangedOffset = Math.Clamp(
                viewportOffset ?? detectedEncoding.DataOffset,
                detectedEncoding.DataOffset,
                current.LongLength);
            return new MemoryContentEditResult(
                current,
                detectedEncoding.DataOffset,
                unchangedOffset);
        }

        int removedLength = 0;
        for (int i = 0; i < ranges.Count; i++)
        {
            removedLength = checked(removedLength + ranges[i].End - ranges[i].Start);
        }

        byte[] result = new byte[current.Length - removedLength];
        int sourceOffset = 0;
        int destinationOffset = 0;
        for (int i = 0; i < ranges.Count; i++)
        {
            ByteRange range = ranges[i];
            int preservedLength = range.Start - sourceOffset;
            Buffer.BlockCopy(current, sourceOffset, result, destinationOffset, preservedLength);
            destinationOffset += preservedLength;
            sourceOffset = range.End;
        }

        int tailLength = current.Length - sourceOffset;
        Buffer.BlockCopy(current, sourceOffset, result, destinationOffset, tailLength);
        long anchorOffset = Math.Clamp(ranges[0].Start, detectedEncoding.DataOffset, result.LongLength);
        long mappedViewportOffset = MapPreservedOffset(
            viewportOffset,
            ranges,
            detectedEncoding.DataOffset,
            result.LongLength,
            anchorOffset);
        return new MemoryContentEditResult(result, anchorOffset, mappedViewportOffset);
    }

    private static long MapPreservedOffset(
        long? requestedOffset,
        IReadOnlyList<ByteRange> ranges,
        long dataOffset,
        long resultLength,
        long fallbackOffset)
    {
        if (requestedOffset is not long originalOffset || originalOffset < dataOffset)
        {
            return fallbackOffset;
        }

        long removedBefore = 0;
        for (int i = 0; i < ranges.Count; i++)
        {
            ByteRange range = ranges[i];
            if (originalOffset < range.Start)
            {
                break;
            }

            if (originalOffset < range.End)
            {
                return fallbackOffset;
            }

            removedBefore += range.End - range.Start;
        }

        return Math.Clamp(originalOffset - removedBefore, dataOffset, resultLength);
    }

    private static List<ByteRange> BuildDeletionRanges(
        byte[] content,
        int dataOffset,
        LogEncodingKind encodingKind,
        IReadOnlyList<ViewportRowSelectionKey> selectedRows)
    {
        List<ByteRange> ranges = new(selectedRows.Count);
        for (int i = 0; i < selectedRows.Count; i++)
        {
            ViewportRowSelectionKey key = selectedRows[i];
            if (key.StartOffset < dataOffset ||
                key.EndOffset < key.StartOffset ||
                key.EndOffset > content.LongLength)
            {
                throw new InvalidOperationException("The selected row no longer matches the in-memory content.");
            }

            int start = checked((int)key.StartOffset);
            int end = IncludeFollowingLineTerminator(
                content,
                checked((int)key.EndOffset),
                encodingKind);
            ranges.Add(new ByteRange(start, end));
        }

        ranges.Sort(static (left, right) =>
        {
            int start = left.Start.CompareTo(right.Start);
            return start != 0 ? start : left.End.CompareTo(right.End);
        });

        List<ByteRange> merged = new(ranges.Count);
        ByteRange current = ranges[0];
        for (int i = 1; i < ranges.Count; i++)
        {
            ByteRange next = ranges[i];
            if (next.Start <= current.End)
            {
                current = new ByteRange(current.Start, Math.Max(current.End, next.End));
                continue;
            }

            merged.Add(current);
            current = next;
        }

        merged.Add(current);
        return merged;
    }

    private static int IncludeFollowingLineTerminator(
        byte[] content,
        int offset,
        LogEncodingKind encodingKind)
    {
        if (encodingKind is LogEncodingKind.Utf16Le or LogEncodingKind.Utf16Be)
        {
            if (!TryReadUtf16CodeUnit(content, offset, encodingKind, out ushort first) ||
                first is not (0x000D or 0x000A))
            {
                return offset;
            }

            offset += 2;
            if (first == 0x000D &&
                TryReadUtf16CodeUnit(content, offset, encodingKind, out ushort second) &&
                second == 0x000A)
            {
                offset += 2;
            }

            return offset;
        }

        if (offset >= content.Length || content[offset] is not (0x0D or 0x0A))
        {
            return offset;
        }

        byte firstByte = content[offset++];
        if (firstByte == 0x0D && offset < content.Length && content[offset] == 0x0A)
        {
            offset++;
        }

        return offset;
    }

    private static bool EndsWithLineBreak(byte[] content, LogEncodingKind encodingKind)
    {
        if (encodingKind is LogEncodingKind.Utf16Le or LogEncodingKind.Utf16Be)
        {
            return TryReadUtf16CodeUnit(content, content.Length - 2, encodingKind, out ushort unit) &&
                unit is 0x000D or 0x000A;
        }

        return content.Length > 0 && content[^1] is 0x0D or 0x0A;
    }

    private static bool TryReadUtf16CodeUnit(
        byte[] content,
        int offset,
        LogEncodingKind encodingKind,
        out ushort unit)
    {
        unit = 0;
        if (offset < 0 || offset > content.Length - 2)
        {
            return false;
        }

        unit = encodingKind == LogEncodingKind.Utf16Le
            ? (ushort)(content[offset] | (content[offset + 1] << 8))
            : (ushort)((content[offset] << 8) | content[offset + 1]);
        return true;
    }

    private static byte[] ReadAllBytes(LogContentSource source)
    {
        int length = checked((int)source.Length);
        byte[] content = new byte[length];
        using Stream stream = source.OpenRead();
        stream.ReadExactly(content);
        return content;
    }

    private static void EnsureMemorySource(LogContentSource source)
    {
        if (source.IsFile)
        {
            throw new InvalidOperationException("File-backed content is read-only.");
        }
    }
}
