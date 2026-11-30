using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed class SavedFileSession
{
    public const int CurrentVersion = 1;

    public int Version { get; init; }
    public SavedWindowPlacement? MainWindow { get; init; }
    public SavedViewportState? MainView { get; init; }
    public double? SearchAreaRatio { get; init; }
    public SavedFilterLevel[]? ParserFilters { get; init; }
    public SavedFilterLevel[]? ManualFilters { get; init; }
    public SavedFilterLevel? EmptyFilter { get; init; }
    public JsonElement[]? DetachedBranches { get; init; }

    public static SavedFileSession? FromJson(JsonElement? json)
    {
        if (json is not JsonElement { ValueKind: JsonValueKind.Object } element)
        {
            return null;
        }

        try
        {
            SavedFileSession? session = element.Deserialize(LogBladeJsonSerializerContext.Default.SavedFileSession);
            return session?.Version == CurrentVersion ? session : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public JsonElement ToJson() =>
        JsonSerializer.SerializeToElement(this, LogBladeJsonSerializerContext.Default.SavedFileSession);

    public IReadOnlyList<SavedDetachedBranch> GetRestorableBranches(int rootManualFilterCount)
    {
        if (DetachedBranches is not { Length: > 0 } branches)
        {
            return Array.Empty<SavedDetachedBranch>();
        }

        var seen = new HashSet<int>();
        var duplicates = new HashSet<int>();
        var valid = new List<SavedDetachedBranch>();
        foreach (JsonElement element in branches)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            SavedDetachedBranch? branch;
            try
            {
                branch = element.Deserialize(LogBladeJsonSerializerContext.Default.SavedDetachedBranch);
            }
            catch (JsonException)
            {
                continue;
            }

            if (branch is null || branch.Number <= 0 || branch.Number == int.MaxValue)
            {
                continue;
            }

            if (!seen.Add(branch.Number))
            {
                duplicates.Add(branch.Number);
            }

            if (branch.ParentNumber >= 0 &&
                branch.ParentNumber != branch.Number &&
                branch.ParentManualPrefixCount >= 0 &&
                IsValidFilterChain(branch.Filters))
            {
                valid.Add(branch);
            }
        }

        var children = valid
            .Where(branch => !duplicates.Contains(branch.Number))
            .OrderBy(branch => branch.Number)
            .ToLookup(branch => branch.ParentNumber);
        var ordered = new List<SavedDetachedBranch>();
        AddChildren(0, rootManualFilterCount);
        for (int i = 0; i < ordered.Count; i++)
        {
            SavedDetachedBranch parent = ordered[i];
            AddChildren(parent.Number, parent.Filters!.Length);
        }

        return ordered;

        void AddChildren(int parentNumber, int parentFilterCount)
        {
            foreach (SavedDetachedBranch branch in children[parentNumber])
            {
                if (branch.ParentManualPrefixCount <= parentFilterCount)
                {
                    ordered.Add(branch);
                }
            }
        }
    }

    public static bool IsValidFilterChain(SavedFilterLevel[]? filters) =>
        filters is not null && filters.All(filter => !string.IsNullOrEmpty(filter?.Query));

    public static double? ValidRatio(double? value) => value is >= 0d and <= 1d ? value : null;
}

internal sealed class SavedDetachedBranch
{
    public required int Number { get; init; }
    public required int ParentNumber { get; init; }
    public required int ParentManualPrefixCount { get; init; }
    public SavedWindowPlacement? Window { get; init; }
    public required SavedFilterLevel[]? Filters { get; init; }
    public SavedFilterLevel? EmptyFilter { get; init; }

    public JsonElement ToJson() =>
        JsonSerializer.SerializeToElement(this, LogBladeJsonSerializerContext.Default.SavedDetachedBranch);
}

internal sealed class SavedFilterLevel
{
    public string? Query { get; init; }
    public bool UseRegex { get; init; } = true;
    public bool IgnoreCase { get; init; }
    public bool InvertMatch { get; init; }
    public bool ShowInputPane { get; init; } = true;
    public double? ResultRatio { get; init; }
    public SavedViewportState? View { get; init; }

    [JsonIgnore]
    public SearchOptions Options => new(Query ?? string.Empty, UseRegex, IgnoreCase, InvertMatch);
}

internal sealed class SavedViewportState
{
    public long? SourceOffset { get; init; }
    public ViewportRowSelectionKey? TopResult { get; init; }
    public int HorizontalOffset { get; init; }
    public string[]? ColumnHeaders { get; init; }
    public int[]? ColumnWidths { get; init; }

    public long? GetMainOffset(long fileSize) =>
        SourceOffset is long offset && offset >= 0 && offset < fileSize ? offset : null;

    public long GetResultOrdinal(IRowOrdinalViewportReader reader) =>
        TopResult is ViewportRowSelectionKey row && reader.TryGetRowOrdinal(row, out long ordinal)
            ? ordinal
            : 0;

    public int[]? GetMatchingColumnWidths(IReadOnlyList<string> headers, int maxTotalChars)
    {
        if (ColumnWidths is not { } widths ||
            ColumnHeaders is not { } savedHeaders ||
            widths.Length != headers.Count ||
            !savedHeaders.SequenceEqual(headers, StringComparer.Ordinal))
        {
            return null;
        }

        long total = 0;
        foreach (int width in widths)
        {
            if (width < 0 || (total += width) > maxTotalChars)
            {
                return null;
            }
        }

        return (int[])widths.Clone();
    }
}
