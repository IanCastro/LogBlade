using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Column names and value meanings shared by the parsers that point to this list.</summary>
internal sealed record ColumnList(string Id, string Name, string Definitions)
{
    public static ColumnList Create(string name) => new(Guid.NewGuid().ToString("N"), name, string.Empty);
}

/// <summary>The lists in memory. The viewer and its editors share one instance, so a saved list reaches all of them.</summary>
internal sealed class ColumnListStore
{
    private const string FileName = "column-lists.json";

    public ColumnListStore(string path) => FilePath = path;

    public string FilePath { get; }
    public IReadOnlyList<ColumnList> Lists { get; private set; } = [];

    /// <summary>The lists are stored beside the parser rules.</summary>
    public static ColumnListStore ForRules(string rulesPath) =>
        new(Path.Combine(Path.GetDirectoryName(rulesPath) ?? string.Empty, FileName));

    /// <summary>Keeps the current lists when the file cannot be read.</summary>
    public bool TryReload(out Exception? error)
    {
        error = null;
        try
        {
            Lists = Read();
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Lists = [];
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            error = ex;
            return false;
        }
    }

    public void Save(IReadOnlyList<ColumnList> lists)
    {
        List<ColumnList> saved = [.. lists];
        JsonNode entries = JsonSerializer.SerializeToNode(saved, LogBladeJsonSerializerContext.Default.ListColumnList)!;
        DisplayParserRuleStore.WithWriteLock(FilePath, () => DisplayParserRuleStore.WriteAtomic(FilePath, entries));
        Lists = saved;
    }

    public ColumnList? Find(string? id)
    {
        foreach (ColumnList list in Lists)
        {
            if (string.Equals(list.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                return list;
            }
        }

        return null;
    }

    /// <summary>Copies the current definitions to the Table stage, so a changed list also changes the rule in memory.</summary>
    public void Resolve(DisplayParserRule? rule)
    {
        if (rule?.Stages is { Count: > 0 } stages)
        {
            Resolve(stages[^1]);
        }
    }

    public void Resolve(DisplayParserStage? stage)
    {
        if (stage?.Mode == DisplayParserMode.Table)
        {
            stage.ColumnDefinitions = Find(stage.ColumnListId)?.Definitions;
        }
    }

    private List<ColumnList> Read()
    {
        using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        List<ColumnList>? entries = JsonSerializer.Deserialize(stream, LogBladeJsonSerializerContext.Default.ListColumnList);
        var lists = new List<ColumnList>();
        foreach (ColumnList? entry in entries ?? throw new JsonException("Expected a list of column lists."))
        {
            if (string.IsNullOrEmpty(entry?.Id))
            {
                throw new JsonException("A column list has no ID.");
            }

            lists.Add(new ColumnList(entry.Id, entry.Name ?? string.Empty, entry.Definitions ?? string.Empty));
        }

        return lists;
    }
}
