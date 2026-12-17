using System;
using System.Collections.Generic;

// Unlike session restoration, a pending edit or removal must never follow a reused name.
internal readonly struct ParserRuleTarget(DisplayParserRule? original)
{
    private readonly Guid? _id = original?.Id;
    public string? Name { get; } = original?.Name;

    public bool Matches(DisplayParserRule? rule) =>
        rule is not null && (_id is Guid id ? rule.Id == id : ReferenceEquals(rule, original));
}

internal readonly record struct ParserSelection(string? Name, Guid? Id = null)
{
    internal static ParserSelection From(DisplayParserRule? rule) => new(rule?.Name, rule?.Id);

    public int ResolveIndex(IReadOnlyList<DisplayParserRule> rules)
    {
        for (int i = 0; i < rules.Count; i++)
        {
            // Only a legacy selection can use the name, even if a replacement has the same name.
            if (Id is Guid id ? rules[i].Id == id :
                !string.IsNullOrEmpty(Name) && string.Equals(rules[i].Name, Name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    public bool HasSameIdentity(ParserSelection other) =>
        Id is not null || other.Id is not null
            ? Id == other.Id
            : string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);
}
