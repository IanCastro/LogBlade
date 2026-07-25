using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal enum LogExportFormat
{
    Text,
    Tsv,
    Csv
}

internal readonly record struct LogExportOptions(
    LogExportFormat Format,
    bool IncludeLineNumber,
    bool IncludeHeaders,
    bool IncludeText = true);

internal static class LogOutputExporter
{
    private static readonly Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
    private static readonly char[] s_csvSpecialCharacters = { ',', '"', '\r', '\n' };

    public static void SaveParsedLog(ILogRecordSource source, string outputPath)
    {
        Save(
            source,
            outputPath,
            new LogExportOptions(
                LogExportFormat.Text,
                IncludeLineNumber: false,
                IncludeHeaders: false,
                IncludeText: true));
    }

    public static void SaveSearchResults(ILogRecordSource source, string outputPath)
    {
        Save(
            source,
            outputPath,
            new LogExportOptions(
                LogExportFormat.Tsv,
                IncludeLineNumber: false,
                IncludeHeaders: true,
                IncludeText: true));
    }

    public static void Save(ILogRecordSource source, string outputPath, LogExportOptions options)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(options.Format))
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Unsupported export format.");
        }

        if (options.Format == LogExportFormat.Text)
        {
            SaveAtomically(outputPath, writer => WriteText(writer, source));
            return;
        }

        SaveAtomically(outputPath, writer => WriteDelimited(writer, source, options));
    }

    private static void WriteText(TextWriter writer, ILogRecordSource source)
    {
        bool first = true;
        foreach (LogViewportRecord record in source.EnumerateRecords(null, null))
        {
            if (!first)
            {
                writer.Write("\r\n");
            }

            writer.Write(record.DisplayText);
            first = false;
        }
    }

    private static void WriteDelimited(
        TextWriter writer,
        ILogRecordSource source,
        LogExportOptions options)
    {
        IReadOnlyList<string> sourceHeaders = source.ColumnHeaders;
        IReadOnlyList<string> headers = sourceHeaders.Count > 0
            ? sourceHeaders
            : new[] { "Text" };
        int lineNumberColumnIndex = headers.Count > 0 &&
            string.Equals(headers[0], "#", StringComparison.Ordinal)
                ? 0
                : -1;
        int textColumnIndex = FindTextColumnIndex(headers);
        char delimiter = options.Format == LogExportFormat.Csv ? ',' : '\t';
        bool wroteRow = false;
        if (options.IncludeHeaders)
        {
            WriteDelimitedRow(
                writer,
                headers,
                delimiter,
                options,
                lineNumberColumnIndex,
                textColumnIndex);
            wroteRow = true;
        }

        foreach (LogViewportRecord record in source.EnumerateRecords(null, null))
        {
            if (wroteRow)
            {
                writer.Write("\r\n");
            }

            WriteRecord(
                writer,
                record,
                headers,
                delimiter,
                options,
                lineNumberColumnIndex,
                textColumnIndex);
            wroteRow = true;
        }
    }

    private static void WriteRecord(
        TextWriter writer,
        LogViewportRecord record,
        IReadOnlyList<string> headers,
        char delimiter,
        LogExportOptions options,
        int lineNumberColumnIndex,
        int textColumnIndex)
    {
        IReadOnlyList<string>? cells = record.Cells;
        bool wroteCell = false;
        for (int i = 0; i < headers.Count; i++)
        {
            if (!ShouldIncludeColumn(i, options, lineNumberColumnIndex, textColumnIndex))
            {
                continue;
            }

            if (wroteCell)
            {
                writer.Write(delimiter);
            }

            string value = cells is not null && i < cells.Count
                ? cells[i]
                : string.Equals(headers[i], "Text", StringComparison.Ordinal)
                    ? record.DisplayText
                    : string.Empty;
            WriteDelimitedCell(writer, value, options.Format);
            wroteCell = true;
        }
    }

    private static void WriteDelimitedRow(
        TextWriter writer,
        IReadOnlyList<string> values,
        char delimiter,
        LogExportOptions options,
        int lineNumberColumnIndex,
        int textColumnIndex)
    {
        bool wroteCell = false;
        for (int i = 0; i < values.Count; i++)
        {
            if (!ShouldIncludeColumn(i, options, lineNumberColumnIndex, textColumnIndex))
            {
                continue;
            }

            if (wroteCell)
            {
                writer.Write(delimiter);
            }

            WriteDelimitedCell(writer, values[i], options.Format);
            wroteCell = true;
        }
    }

    private static bool ShouldIncludeColumn(
        int columnIndex,
        LogExportOptions options,
        int lineNumberColumnIndex,
        int textColumnIndex)
    {
        if (!options.IncludeLineNumber && columnIndex == lineNumberColumnIndex)
        {
            return false;
        }

        return options.IncludeText || columnIndex != textColumnIndex;
    }

    private static int FindTextColumnIndex(IReadOnlyList<string> headers)
    {
        for (int i = 0; i < headers.Count; i++)
        {
            if (string.Equals(headers[i], "Text", StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static void WriteDelimitedCell(TextWriter writer, string value, LogExportFormat format)
    {
        if (format == LogExportFormat.Tsv)
        {
            writer.Write(NormalizeTsvCell(value));
            return;
        }

        WriteCsvCell(writer, value);
    }

    private static void WriteCsvCell(TextWriter writer, string value)
    {
        bool quote = value.IndexOfAny(s_csvSpecialCharacters) >= 0;
        if (!quote)
        {
            writer.Write(value);
            return;
        }

        writer.Write('"');
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '"')
            {
                writer.Write("\"\"");
            }
            else
            {
                writer.Write(value[i]);
            }
        }

        writer.Write('"');
    }

    private static void SaveAtomically(string outputPath, Action<TextWriter> writeContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string fullPath = Path.GetFullPath(outputPath);
        string directory = Path.GetDirectoryName(fullPath) ?? throw new ArgumentException("Output path has no directory.", nameof(outputPath));
        string temporaryPath = Path.Combine(
            directory,
            "." + Path.GetFileName(fullPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, Utf8WithBom))
            {
                writeContent(writer);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static string NormalizeTsvCell(string value) =>
        value.Replace('\t', ' ').Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
}
