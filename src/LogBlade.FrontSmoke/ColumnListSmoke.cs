using System;
using System.IO;
using System.Linq;
using System.Text.Json;

internal static partial class Program
{
    private static void RunColumnListTests(string tempRoot)
    {
        Run("column list store", () => RunColumnListStore(tempRoot));
        Run("column list errors", () => RunColumnListsWindowErrors(tempRoot));
    }

    private static void RunColumnListStore(string tempRoot)
    {
        string folder = Path.Combine(tempRoot, "column-lists");
        ColumnListStore store = ColumnListStore.ForRules(Path.Combine(folder, "parser-rules.json"));
        AssertEqual("lists are stored beside the rules", store.FilePath, Path.Combine(folder, "column-lists.json"));
        AssertEqual("a missing file has no lists", store.TryReload(out _), true);
        AssertEqual("no lists yet", store.Lists.Count, 0);

        ColumnList fix = ColumnList.Create("FIX") with { Definitions = "35=MsgType\r\n  D=New Order Single" };
        store.Save([fix, ColumnList.Create("Other")]);
        ColumnListStore other = ColumnListStore.ForRules(Path.Combine(folder, "parser-rules.json"));
        AssertEqual("saved lists are read", other.TryReload(out _), true);
        AssertEqual("saved lists are complete", other.Lists.SequenceEqual(store.Lists), true);
        AssertEqual("a list is found by its ID", other.Find(fix.Id.ToUpperInvariant()), fix);
        AssertEqual("a parser without a list finds none", other.Find(null), null);
        AssertEqual("no temporary file remains", Directory.GetFiles(folder).Length, 1);

        DisplayParserRule rule = TableRule("35");
        rule.Stages[0].ColumnListId = fix.Id;
        other.Resolve(rule);
        AssertEqual("the rule receives the definitions", rule.Stages[0].ColumnDefinitions, fix.Definitions);
        AssertEqual("a clone keeps them", rule.Clone().Stages[0].ColumnDefinitions, fix.Definitions);
        string json = JsonSerializer.Serialize(rule, LogBladeJsonSerializerContext.Default.DisplayParserRule);
        AssertContentContains("the rule saves the list ID", json, fix.Id);
        AssertEqual("the rule does not save the definitions", json.Contains("MsgType", StringComparison.Ordinal), false);

        DisplayParserRule changed = rule.Clone();
        other.Save([fix with { Definitions = "35=Type" }]);
        other.Resolve(changed);
        AssertEqual("a changed list changes the table", DisplayParserRuleProcessingComparer.AreEquivalent(rule, changed), false);
        AssertEqual("a changed list does not change the parser",
            ConfigurationSnapshotComparer.AreEquivalent(rule.Stages[0], changed.Stages[0]), true);
        changed.Stages[0].ColumnListId = null;
        AssertEqual("another list changes the parser",
            ConfigurationSnapshotComparer.AreEquivalent(rule.Stages[0], changed.Stages[0]), false);
        other.Save([]);
        other.Resolve(rule);
        AssertEqual("a deleted list leaves no definitions", rule.Stages[0].ColumnDefinitions, null);
        other.Resolve(new DisplayParserRule { Stages = [null!] });

        foreach (string invalid in new[] { "{", "null", "[null]", """[{"Name":"No ID"}]""" })
        {
            File.WriteAllText(store.FilePath, invalid);
            AssertEqual("invalid file is reported: " + invalid, store.TryReload(out Exception? error) || error is null, false);
            AssertEqual("invalid file keeps the lists in memory", store.Lists.Count, 2);
        }

        File.WriteAllText(store.FilePath, """[{"Id":"a"}]""");
        AssertEqual("a list without text is accepted", store.TryReload(out _) && store.Lists[0] == new ColumnList("a", "", ""), true);
    }

    private static void RunColumnListsWindowErrors(string tempRoot)
    {
        ColumnListStore store = ColumnListStore.ForRules(Path.Combine(tempRoot, "column-list-errors", "parser-rules.json"));
        ColumnList fix = ColumnList.Create("FIX") with { Definitions = "35=MsgType" };
        Check("Name is required.", fix, ColumnList.Create(" "));
        Check("There is already a list named \"fix\".", fix, ColumnList.Create("fix "));
        Check("Empty. Add at least one column, as key=name.", fix, ColumnList.Create("Empty"));
        Check("Blank. Add at least one column, as key=name.", fix, ColumnList.Create("Blank") with { Definitions = " \r\n\r\n  " });
        Check("Bad. Line 1: write the column as key=name, or add values below it.", fix, ColumnList.Create("Bad") with { Definitions = "MsgType" });

        void Check(string expected, params ColumnList[] lists)
        {
            store.Save(lists);
            // A window that was not created reads empty fields, so only the other lists can be checked here.
            var window = new ColumnListsWindow(store, null);
            typeof(ColumnListsWindow).GetField("_index", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(window, -1);
            byte[] before = File.ReadAllBytes(store.FilePath);
            AssertEqual("column list error", window.TrySave(), expected);
            AssertEqual("an invalid list is not saved", window.Saved, false);
            AssertEqual("an invalid list does not change the file", File.ReadAllBytes(store.FilePath).SequenceEqual(before), true);
        }
    }
}
