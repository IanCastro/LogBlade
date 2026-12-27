using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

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

    private DisplayParserTable(DisplayParserStage stage)
    {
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
        }
    }

    public IReadOnlyList<string> Columns => _columns;

    /// <summary>Returns null when the rule does not end with a Table stage.</summary>
    public static DisplayParserTable? Create(DisplayParserRule? rule) =>
        rule?.Stages is { Count: > 0 } stages && stages[^1].Mode == DisplayParserMode.Table
            ? new DisplayParserTable(stages[^1])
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
        Array.Fill(values, string.Empty);
        for (Match match = _regex.Match(text); match.Success; match = match.NextMatch())
        {
            if (!_columnIndices.TryGetValue(match.Groups[_keyGroup].Value, out int index))
            {
                continue;
            }

            string value = match.Groups[_valueGroup].Value;
            values[index] = found[index] ? values[index] + RepeatedValueSeparator + value : value;
            found[index] = true;
        }

        return values;
    }

    internal static void Validate(DisplayParserStage stage) => _ = new DisplayParserTable(stage);

    private static int GetRequiredGroup(Regex regex, string name)
    {
        int group = regex.GroupNumberFromName(name);
        return group >= 0
            ? group
            : throw new ArgumentException($"The Regex must contain the group (?<{name}>...).", nameof(regex));
    }
}
