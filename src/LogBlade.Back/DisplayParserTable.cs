using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>One match of the Table Regex. The name and the meaning are null when the column list does not define them.</summary>
public readonly record struct DisplayParserField(string Key, string? Name, string Value, string? Meaning);

/// <summary>Splits a parsed record into the values of the columns chosen by a Table stage.</summary>
public sealed class DisplayParserTable
{
    private const string KeyGroup = "Key";
    private const string ValueGroup = "Value";
    private const string RepeatedValueSeparator = "; ";

    private readonly Regex _regex;
    private readonly int _keyGroup;
    private readonly int _valueGroup;
    private readonly string[] _columns;
    private readonly Dictionary<string, int> _columnIndices;
    private readonly ColumnDefinitions _definitions;

    private DisplayParserTable(DisplayParserStage stage, ColumnDefinitions definitions)
    {
        _definitions = definitions;
        _regex = LogRegex.Create(stage.Rule);
        _keyGroup = GetRequiredGroup(_regex, KeyGroup);
        _valueGroup = GetRequiredGroup(_regex, ValueGroup);
        _columns = (stage.Template ?? string.Empty).Split(
            [',', '\r', '\n'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (_columns.Length == 0)
        {
            throw new ArgumentException("At least one column is required.", nameof(stage));
        }

        _columnIndices = new Dictionary<string, int>(_columns.Length, StringComparer.Ordinal);
        for (int i = 0; i < _columns.Length; i++)
        {
            if (!_columnIndices.TryAdd(_columns[i], i))
            {
                throw new ArgumentException($"Column \"{_columns[i]}\" is repeated.", nameof(stage));
            }

            _columns[i] = definitions.GetName(_columns[i]);
        }
    }

    private DisplayParserTable(DisplayParserTable source, int[] columns)
    {
        _definitions = source._definitions;
        _regex = source._regex;
        _keyGroup = source._keyGroup;
        _valueGroup = source._valueGroup;
        _columns = [.. columns.Select(column => source._columns[column])];
        _columnIndices = new Dictionary<string, int>(columns.Length, StringComparer.Ordinal);
        foreach ((string key, int column) in source._columnIndices)
        {
            int index = Array.IndexOf(columns, column);
            if (index >= 0)
            {
                _columnIndices.Add(key, index);
            }
        }
    }

    /// <summary>Returns a table that reads only these columns, in this order.</summary>
    public DisplayParserTable WithColumns(int[] columns) => new(this, columns);

    /// <summary>The names to show. A key without a name is shown as it is.</summary>
    public IReadOnlyList<string> Columns => _columns;

    /// <summary>The column list has names, also when no column of this table uses them.</summary>
    public bool HasNames => _definitions.HasNames;

    /// <summary>The column list has meanings, also when no column of this table uses them.</summary>
    public bool HasMeanings => _definitions.HasMeanings;

    /// <summary>Returns null when the rule does not end with a Table stage.</summary>
    public static DisplayParserTable? Create(DisplayParserRule? rule) =>
        rule?.Stages is { Count: > 0 } stages && stages[^1].Mode == DisplayParserMode.Table
            ? new DisplayParserTable(stages[^1], ColumnDefinitions.ParseOrEmpty(stages[^1].ColumnDefinitions))
            : null;

    /// <summary>Also returns null when the Table is invalid. Saved rules are not validated when they are read.</summary>
    public static DisplayParserTable? CreateIfValid(DisplayParserRule? rule)
    {
        try
        {
            return Create(rule);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Returns one value per column. Missing keys are empty and repeated keys are joined.</summary>
    public string[] GetValues(string text)
    {
        string[] values = new string[_columns.Length];
        bool[] found = new bool[_columns.Length];
        StringBuilder?[]? repeated = null;
        Array.Fill(values, string.Empty);
        for (Match match = _regex.Match(text); match.Success; match = match.NextMatch())
        {
            string key = match.Groups[_keyGroup].Value;
            if (!_columnIndices.TryGetValue(key, out int index))
            {
                continue;
            }

            string value = _definitions.GetMeaning(key, match.Groups[_valueGroup].Value);
            if (!found[index])
            {
                values[index] = value;
                found[index] = true;
                continue;
            }

            repeated ??= new StringBuilder?[_columns.Length];
            (repeated[index] ??= new StringBuilder(values[index])).Append(RepeatedValueSeparator).Append(value);
        }

        for (int i = 0; i < repeated?.Length; i++)
        {
            values[i] = repeated[i]?.ToString() ?? values[i];
        }

        return values;
    }

    /// <summary>Returns every key of the record in its original order, including the ones that are not columns.</summary>
    public List<DisplayParserField> GetFields(string text)
    {
        var fields = new List<DisplayParserField>();
        for (Match match = _regex.Match(text); match.Success; match = match.NextMatch())
        {
            string key = match.Groups[_keyGroup].Value;
            if (key.Length == 0)
            {
                continue;
            }

            string value = match.Groups[_valueGroup].Value;
            string name = _definitions.GetName(key);
            string meaning = _definitions.GetMeaning(key, value);
            fields.Add(new DisplayParserField(key, name == key ? null : name, value, meaning == value ? null : meaning));
        }

        return fields;
    }

    internal static void Validate(DisplayParserStage stage) => _ = new DisplayParserTable(stage, ColumnDefinitions.Empty);

    private static int GetRequiredGroup(Regex regex, string name)
    {
        int group = regex.GroupNumberFromName(name);
        return group >= 0
            ? group
            : throw new ArgumentException($"The Regex must contain the group (?<{name}>...).", nameof(regex));
    }
}
