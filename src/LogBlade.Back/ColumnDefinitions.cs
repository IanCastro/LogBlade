using System;
using System.Collections.Generic;

/// <summary>Column names and value meanings, written as one key=name per line with indented value=meaning lines below it.</summary>
public sealed class ColumnDefinitions
{
    public static readonly ColumnDefinitions Empty = new();

    private readonly Dictionary<string, (string Name, Dictionary<string, string> Meanings)> _columns = new(StringComparer.Ordinal);

    private ColumnDefinitions()
    {
    }

    public static ColumnDefinitions Parse(string? text)
    {
        var definitions = new ColumnDefinitions();
        Dictionary<string, string>? meanings = null;
        int number = 0;
        foreach (ReadOnlySpan<char> line in (text ?? string.Empty).AsSpan().EnumerateLines())
        {
            number++;
            ReadOnlySpan<char> content = line.Trim();
            if (content.IsEmpty)
            {
                continue;
            }

            bool isValue = char.IsWhiteSpace(line[0]);
            int separator = content.IndexOf('=');
            if (separator <= 0)
            {
                throw Error(number, isValue ? "write the value as value=meaning." : "write the column as key=name.");
            }

            string key = content[..separator].TrimEnd().ToString();
            string name = content[(separator + 1)..].TrimStart().ToString();
            if (!isValue)
            {
                meanings = new Dictionary<string, string>(StringComparer.Ordinal);
                if (!definitions._columns.TryAdd(key, (name, meanings)))
                {
                    throw Error(number, $"key \"{key}\" is repeated.");
                }
            }
            else if (meanings is null)
            {
                throw Error(number, "a value must be below a column. Remove the spaces before a key.");
            }
            else if (!meanings.TryAdd(key, name))
            {
                throw Error(number, $"value \"{key}\" is repeated in this column.");
            }
        }

        return definitions;
    }

    /// <summary>Saved lists are not validated when they are read. An invalid one must not block the log.</summary>
    public static ColumnDefinitions ParseOrEmpty(string? text)
    {
        try
        {
            return Parse(text);
        }
        catch (ArgumentException)
        {
            return Empty;
        }
    }

    public string GetName(string key) =>
        _columns.TryGetValue(key, out var column) && column.Name.Length > 0 ? column.Name : key;

    public string GetMeaning(string key, string value) =>
        _columns.TryGetValue(key, out var column) &&
        column.Meanings.TryGetValue(value, out string? meaning) &&
        meaning.Length > 0
            ? meaning
            : value;

    private static ArgumentException Error(int line, string message) => new($"Line {line}: {message}");
}
