using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    private static List<DisplayParserRule> LoadParsers(string path)
    {
        if (!DisplayParserRuleStore.TryLoad(path, out var rules, out var error))
        {
            throw new InvalidOperationException("Could not read parser rules.", error);
        }

        return rules;
    }

    private static int RunParserIdentityPeer(string path)
    {
        Console.WriteLine("ready");
        string? command = Console.ReadLine();
        if (command is not ("load" or "rename"))
        {
            return 1;
        }

        var rules = LoadParsers(path);
        if (command == "rename")
        {
            rules[0].Name = "Renamed";
            rules.Reverse();
            DisplayParserRuleStore.Save(path, rules);
        }

        Console.WriteLine(string.Join(",", rules.Select(rule => rule.Id)));
        return rules.All(rule => rule.Id is not null) ? 0 : 1;
    }

    private static Process StartParserPeer(string path)
    {
        var start = new ProcessStartInfo(Path.ChangeExtension(Assembly.GetExecutingAssembly().Location, ".exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true,
            ArgumentList = { "--parser-id-peer", path }
        };
        var process = Process.Start(start)!;
        AssertEqual("parser process ready", process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)).Result, "ready");
        return process;
    }

    private static string PeerResult(Process process)
    {
        AssertEqual("parser process finished", process.WaitForExit(12000), true);
        AssertEqual("parser process succeeded", process.ExitCode, 0);
        return process.StandardOutput.ReadToEnd().Trim();
    }

    private static void RunParserIdentity(string tempRoot)
    {
        const string legacy = """
            [
              {"Name":"Original","Sample":"42","Stages":[{"Mode":"Regex","Rule":"(.*)","Template":"$1"}]},
              {"Name":"Auto","FileNameRegex":".*\\.log","Stages":[{"Mode":"Json","Template":"$0"}]}
            ]
            """;
        string path = Path.Combine(tempRoot, "parser-identity.json");
        File.WriteAllText(path, legacy, new UTF8Encoding(true));
        byte[] original = File.ReadAllBytes(path);
        List<DisplayParserRule> blocked;
        Func<DisplayParserRule, DisplayParserRule, string?> edit;
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            blocked = LoadParsers(path);
            var manager = new RuleManagerWindow(blocked, "Original", "", null, rulesPath: path);
            edit = typeof(RuleManagerWindow).GetMethod("TrySaveEditedRule", BindingFlags.Instance | BindingFlags.NonPublic)!
                .CreateDelegate<Func<DisplayParserRule, DisplayParserRule, string?>>(manager);
            AssertEqual("failed migration keeps legacy rules usable by name", new ParserSelection("original").ResolveIndex(blocked), 0);
            AssertEqual("failed migration does not expose temporary IDs", blocked.All(rule => rule.Id is null), true);
            var draft = blocked[0].Clone();
            AssertEqual("the editor reports the locked file", edit(blocked[0], draft) is not null, true);
            AssertEqual("failed save keeps the draft without a temporary ID", draft.Id, null);
            AssertEqual("failed save cannot publish IDs either", blocked.All(rule => rule.Id is null), true);
            AssertEqual("failed migration and save preserve all bytes", File.ReadAllBytes(path).SequenceEqual(original), true);
        }

        using (Process first = StartParserPeer(path))
        using (Process second = StartParserPeer(path))
        {
            first.StandardInput.WriteLine("load");
            second.StandardInput.WriteLine("load");
            string ids = PeerResult(first);
            AssertEqual("concurrent migrations agree", PeerResult(second), ids);
            AssertEqual("both instances see the persisted IDs", string.Join(",", LoadParsers(path).Select(rule => rule.Id)), ids);
        }

        var rules = LoadParsers(path);
        AssertEqual("migrated IDs are distinct", rules[0].Id != rules[1].Id, true);
        AssertEqual("migration preserves file name association", rules[1].FileNameRegex, @".*\.log");
        AssertEqual("migration preserves stage content", rules[0].Stages[0].Template, "$1");
        AssertEqual("migration preserves the sample", rules[0].Sample, "42");
        AssertEqual("clone keeps the original ID", rules[0].Clone().Id, rules[0].Id);

        var edited = blocked[0].Clone();
        edited.Name = "Before rename";
        AssertEqual("legacy editor saves after a peer migrated", edit(blocked[0], edited), null);
        AssertEqual("legacy rename keeps the ID assigned by the peer", edited.Id, rules[0].Id);
        AssertEqual("unmodified rule keeps its migrated ID", blocked[1].Id, rules[1].Id);

        // Both editors build a fresh rule from their controls; only the manager knows the target ID.
        var rebuilt = new DisplayParserRule { Name = "Edited", Stages = edited.Stages, Sample = "new sample" };
        AssertEqual("normal edit saved", edit(edited, rebuilt), null);
        AssertEqual("editor keeps the original ID", rebuilt.Id, rules[0].Id);
        AssertEqual("editor persists the original ID", LoadParsers(path)[0].Id, rules[0].Id);
        CheckParserReopen(tempRoot, path, rebuilt);
        CheckSavedParserIds(tempRoot, rebuilt);
        CheckParserCopies(tempRoot, rebuilt);
        CheckParserStorageFormats(tempRoot);
        CheckUnsupportedParserMode(tempRoot);
        CheckRuleNamesAfterReload(tempRoot);
        CheckRuleRemovalAfterReload(tempRoot);
    }

    private static void CheckUnsupportedParserMode(string tempRoot)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const string json = """{"Name":"Future","FileNameRegex":".*","Stages":[{"Mode":42,"Rule":"value"}]}""";
        var metadata = LogBladeJsonSerializerContext.Default;
        var rule = JsonSerializer.Deserialize(json, metadata.DisplayParserRule)!;
        AssertThrows<ArgumentException>("an unknown mode is not a JSON stage",
            () => DisplayParserEvaluator.ValidateStage(rule.Stages[0]));
        AssertEqual("clones of an unknown stage have the same processing",
            DisplayParserRuleProcessingComparer.AreEquivalent(rule, rule.Clone()), true);
        AssertParserProcessingDifferent(rule, other => other.Stages[0].Template = "changed", "unknown mode template");
        AssertParserProcessingDifferent(rule, other => other.Stages[0].Mode = (DisplayParserMode)43, "unknown mode number");

        string path = Path.Combine(tempRoot, "unsupported-parser-mode.json");
        var valid = new DisplayParserRule
        {
            Name = "Valid", FileNameRegex = ".*", Stages = [new() { Mode = DisplayParserMode.Regex, Rule = ".*" }]
        };
        DisplayParserRuleStore.Save(path, [rule, valid]);
        byte[] original = File.ReadAllBytes(path);
        var rules = LoadParsers(path);
        AssertEqual("local rules with an unknown mode remain editable", rules[0].Stages[0].Mode, (DisplayParserMode)42);
        AssertEqual("automatic matching skips unsupported rules", ViewerWindow.ResolveParserRuleIndexForFile(rules, "a.log", -1), 1);
        var missingStage = new DisplayParserRule { FileNameRegex = ".*", Stages = [null!] };
        AssertEqual("checking local modes tolerates a missing stage",
            ViewerWindow.ResolveParserRuleIndexForFile([missingStage, valid], "a.log", -1), 1);
        var viewer = new ViewerWindow(LogContentSource.FromMemory("Untitled", []), ThemeSettingsStore.DefaultThemeName,
            parserRulesPath: path);
        typeof(ViewerWindow).GetField("_parserRules", instance)!.SetValue(viewer, rules);
        typeof(ViewerWindow).GetField("_selectedParserRuleIndex", instance)!.SetValue(viewer, 0);
        AssertEqual("an unsupported local rule is not applied", typeof(ViewerWindow).GetMethod("GetEffectiveParserRule", instance)!
            .Invoke(viewer, null), null);

        var manager = new RuleManagerWindow(rules, valid.Name, "", null, rulesPath: path);
        var package = new DisplayParserRulesExportPackage { ParserRules = [valid, rule] };
        var import = typeof(RuleManagerWindow).GetMethod("TryValidateImportedPackage", instance)!;
        object?[] importArgs = [package, null];
        AssertEqual("reject the complete import containing an unknown mode", import.Invoke(manager, importArgs), false);
        AssertContentContains("import reports the unsupported mode", (string)importArgs[1]!, "42");

        var table = new DisplayParserRule
        {
            Name = "Table", Stages = [new() { Mode = DisplayParserMode.Table, Rule = @"(?<Key>\d+)=(?<Value>.*?)\|", Template = "35, 55" }]
        };
        string tablePath = Path.Combine(tempRoot, "table-parser.json");
        DisplayParserRuleStore.Save(tablePath, [table]);
        AssertContentContains("table mode is stored by name", File.ReadAllText(tablePath), "\"Table\"");
        AssertEqual("stored table keeps its columns",
            DisplayParserRuleProcessingComparer.AreEquivalent(LoadParsers(tablePath)[0], table), true);
        object?[] tableArgs = [new DisplayParserRulesExportPackage { ParserRules = [table] }, null];
        AssertEqual("import accepts a table", import.Invoke(manager, tableArgs), true);
        table.Stages.Add(new() { Mode = DisplayParserMode.Regex, Rule = ".*" });
        AssertEqual("import rejects a table before another stage", import.Invoke(manager, tableArgs), false);
        AssertContentContains("import reports the table position", (string)tableArgs[1]!, "Table must be the last stage");
        var paste = typeof(RuleManagerWindow).GetMethod("TryParseClipboardRules", instance)!;
        foreach (string text in new[] { json, JsonSerializer.Serialize(package, metadata.DisplayParserRulesExportPackage) })
        {
            object?[] args = [text, null, null];
            AssertEqual("cannot paste an unsupported mode", paste.Invoke(manager, args), false);
            AssertEqual("invalid paste returns no partial list", ((List<DisplayParserRule>)args[1]!).Count, 0);
        }

        AssertEqual("cancel stops the export before choosing a file", manager.PrepareRulesExport(errors =>
        {
            AssertContentContains("warning identifies the unsupported parser", errors, "Future");
            AssertContentContains("warning identifies the unsupported mode", errors, "42");
            AssertEqual("the valid parser is not listed", errors.Contains("Valid", StringComparison.Ordinal), false);
            return false;
        }), null);

        var other = new DisplayParserRule { Name = "Missing stages" };
        manager.SynchronizeForFile([valid, rule, other], ParserSelection.From(valid));
        string? exported = manager.PrepareRulesExport(errors =>
        {
            AssertContentContains("warning includes the first invalid rule", errors, "Future");
            AssertContentContains("warning includes subsequent invalid rules", errors, other.Name);
            manager.SynchronizeForFile([valid], ParserSelection.From(valid));
            return true;
        });
        var saved = JsonSerializer.Deserialize(exported!, metadata.DisplayParserRulesExportPackage)!;
        AssertEqual("export anyway retains the complete reviewed package",
            string.Join(",", saved.ParserRules.Select(r => r.Name)), "Valid,Future,Missing stages");
        AssertEqual("export anyway preserves the unknown mode", saved.ParserRules[1].Stages[0].Mode, (DisplayParserMode)42);
        AssertEqual("confirmed export does not bypass import validation", import.Invoke(manager, [saved, null]), false);
        AssertEqual("validation preserves the file", File.ReadAllBytes(path).SequenceEqual(original), true);
    }

    private static void CheckRuleRemovalAfterReload(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "parser-removal.json");
        var a = new DisplayParserRule { Name = "A", Stages = [new()] };
        var b = new DisplayParserRule { Name = "B", Stages = [new()] };
        DisplayParserRuleStore.Save(path, [a, b]);
        var manager = new RuleManagerWindow([a, b], a.Name, "", null, rulesPath: path);
        var target = new ParserRuleTarget(a);
        var active = ParserSelection.From(b);

        Reload([b, a]);
        AssertEqual("confirmation follows A after a reorder", manager.TryRemoveConfirmedRule(target), null);
        AssertEqual("the rule moved into A's old position survives", LoadParsers(path).Single().Id, b.Id);
        AssertEqual("reordering preserves the new active parser", manager.ActiveSelection, active);
        Reject("removed", "The rule was removed or replaced. Nothing was deleted.");

        var replacement = a.Clone();
        DisplayParserRuleStore.AssignNewIdentity(replacement);
        Reload([replacement, b]);
        Reject("same name but different ID", "The rule was removed or replaced. Nothing was deleted.");

        var renamed = a.Clone();
        renamed.Name = "Renamed";
        Reload([b, renamed]);
        Reject("renamed", "The rule was renamed. Confirm removal using its new name.");

        Reload([a, b]);
        typeof(RuleManagerWindow).GetField("_openRuleEditorTarget", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(manager, a);
        Reject("editor opened during confirmation", "Close the editor before removing this rule.");

        var legacy = new DisplayParserRule { Name = "Legacy", Stages = [new()] };
        target = new ParserRuleTarget(legacy);
        manager.SynchronizeForFile([legacy.Clone(), b], active);
        Reject("another legacy object", "The rule was removed or replaced. Nothing was deleted.");
        manager.SynchronizeForFile([b, legacy], active);
        AssertEqual("the original legacy object can be removed", manager.TryRemoveConfirmedRule(target), null);
        AssertEqual("legacy removal preserves the other rule", LoadParsers(path).Single().Id, b.Id);

        void Reload(List<DisplayParserRule> rules)
        {
            DisplayParserRuleStore.Save(path, rules);
            manager.SynchronizeForFile(LoadParsers(path), active);
        }

        void Reject(string scenario, string message)
        {
            byte[] before = File.ReadAllBytes(path);
            AssertEqual(scenario + " cancels removal", manager.TryRemoveConfirmedRule(target), message);
            AssertEqual(scenario + " preserves the file", File.ReadAllBytes(path).SequenceEqual(before), true);
            AssertEqual(scenario + " preserves the selection", manager.ActiveSelection, active);
        }
    }

    private static void CheckRuleNamesAfterReload(string tempRoot)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        string path = Path.Combine(tempRoot, "parser-name-conflict.json");
        var original = new DisplayParserRule { Name = "A", Stages = [new()] };
        DisplayParserRuleStore.Save(path, [original]);
        var manager = new RuleManagerWindow([original], original.Name, "", null, rulesPath: path);
        var edit = typeof(RuleManagerWindow).GetMethod("TrySaveEditedRule", instance)!
            .CreateDelegate<Func<DisplayParserRule, DisplayParserRule, string?>>(manager);
        var add = typeof(RuleManagerWindow).GetMethod("TrySaveNewRule", instance)!
            .CreateDelegate<Func<DisplayParserRule, string?>>(manager);
        var single = new ParserStageEditorWindow(manager.SavedRules, original, null, rule => edit(original, rule));
        var multi = new RuleEditorWindow(manager.SavedRules, original);
        AssertEqual("single stage can keep its name", single.GetRuleNameError("A"), null);
        AssertEqual("multiple stages can keep their name", multi.GetRuleNameError("a"), null);
        var draft = original.Clone();
        var renamed = original.Clone();
        renamed.Name = "B";
        var replacement = new DisplayParserRule { Name = "A", Stages = [new()] };
        DisplayParserRuleStore.AssignNewIdentity(replacement);
        DisplayParserRuleStore.Save(path, [replacement, renamed]);
        var active = ParserSelection.From(renamed);
        manager.SynchronizeForFile(LoadParsers(path), active);
        byte[] before = File.ReadAllBytes(path);

        const string duplicate = "A rule with this name already exists.";
        AssertEqual("single stage detects a reused name", single.GetRuleNameError("A"), duplicate);
        AssertEqual("multiple stages detect a reused name", multi.GetRuleNameError("a"), duplicate);
        AssertEqual("single stage follows the rename by ID", single.GetRuleNameError("b"), null);
        AssertEqual("multiple stages follow the rename by ID", multi.GetRuleNameError("B"), null);
        AssertEqual("editing cannot take another ID's name", edit(original, draft), duplicate);
        AssertEqual("creation rejects a name taken during reload", add(new DisplayParserRule { Name = "a" }), duplicate);
        AssertEqual("conflicts keep the saved rules intact", File.ReadAllBytes(path).SequenceEqual(before), true);
        AssertEqual("conflicts preserve the active ID", manager.ActiveSelection, active);
        draft.Name = "b";
        AssertEqual("the original parser can keep its current name with different casing", edit(original, draft), null);
        AssertEqual("the edit keeps the original ID", LoadParsers(path).Single(rule => rule.Name == "b").Id, original.Id);
    }

    private static void CheckParserReopen(string tempRoot, string path, DisplayParserRule original)
    {
        string log = WriteLog(tempRoot, "parser-identity.log", "42\r\n");
        string statePath = Path.Combine(tempRoot, "parser-identity-window.json");
        var placement = new WindowStateSettings();
        var saved = ViewerWindow.ResolveLastOpenedFileStateToSave(null, log, true, ParserSelection.From(original),
            new SavedFileSession { Version = SavedFileSession.CurrentVersion })!.Value;
        WindowStateStore.SavePreservingLastOpenedFileState(statePath, placement, saved);
        WindowStateStore.SavePreservingLastOpenedFileState(statePath, placement, null);
        LastOpenedFileState session = WindowStateStore.LoadLastOpenedFileState(statePath)!.Value;
        AssertEqual("memory window keeps the parser ID and the session", session.ParserRuleId, original.Id);
        AssertEqual("memory window keeps the session ID", session.SessionId, saved.SessionId);

        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(ViewerWindow);
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_OVERLAPPEDWINDOW,
            0, 0, 400, 300, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("parser host created", host != IntPtr.Zero, true);
        try
        {
            IntPtr combo = NativeMethods.CreateWindowExW(0, "COMBOBOX", "", NativeMethods.WS_CHILD | NativeMethods.CBS_DROPDOWNLIST,
                0, 0, 200, 200, host, IntPtr.Zero, module, IntPtr.Zero);
            AssertEqual("parser combo created", combo != IntPtr.Zero, true);
            var source = LogContentSource.FromFile(log);
            ViewerWindow Open(LastOpenedFileState? file, int expectedIndex)
            {
                var viewer = new ViewerWindow(source, ThemeSettingsStore.DefaultThemeName, file, path);
                type.GetField("_parserCombo", instance)!.SetValue(viewer, combo);
                type.GetMethod("LoadInitialParser", instance)!.Invoke(viewer, null);
                AssertEqual("initial selection in the native combo", ComboIndex(), expectedIndex);
                return viewer;
            }

            int ComboIndex() => NativeMethods.SendMessageW(combo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32();
            var open = Open(session, 1);
            using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8);
            pane.Create(host, module);
            var reader = new ProjectedViewport(new LogRecordSource(log, Encoding.UTF8, 0, original), wrapLongLines: true);
            reader.ReadFromPercentage(0, pane.VisibleLineCount);
            pane.SetReader(reader, pane.VisibleLineCount);
            type.GetField("_mainPane", instance)!.SetValue(open, pane);
            type.GetField("_detectedEncoding", instance)!.SetValue(open, LogEncodingDetector.DetectEncoding(source));
            type.GetField("_resetParserFilterInputVisibilityOnNextApply", instance)!.SetValue(open, false);

            using Process peer = StartParserPeer(path);
            peer.StandardInput.WriteLine("rename");
            PeerResult(peer);
            type.GetMethod("ReloadParserRulesForDropdown", instance)!.Invoke(open, null);
            AssertEqual("rename in another instance moves selection to the new index", ComboIndex(), 2);
            AssertEqual("metadata-only change keeps the live reader", ReferenceEquals(pane.Reader, reader), true);

            Open(session with { ParserRuleId = null, ParserRuleName = "RENAMED" }, 2);
            Open(session with { ParserRuleId = null, ParserRuleName = null }, 0);
            Open(null, 1); // Explicit opens still use the first matching file name Regex.
            Open(session, 2);

            AssertEqual("another ID cannot consume the same file and name",
                WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, session with { ParserRuleId = Guid.NewGuid() }), false);
            AssertEqual("an older session cannot consume the same parser",
                WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, session with { SessionId = "older" }), false);
            AssertEqual("the same ID consumes the session despite a rename",
                WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, session with { ParserRuleName = "Renamed" }), true);
            AssertEqual("consumption clears the ID", JsonNode.Parse(File.ReadAllText(statePath))!["LastOpenedParserRuleId"] is null, true);

            var rules = LoadParsers(path);
            type.GetField("_currentContentLoadedSuccessfully", instance)!.SetValue(open, true);
            type.GetField("_parserPreviewActive", instance)!.SetValue(open, true);
            type.GetField("_previewParserRule", instance)!.SetValue(open, new DisplayParserRule { Name = "Draft" });
            AssertEqual("a preview alone is never saved", Capture(null).Parser, ParserSelection.From(rules[1]));

            var manager = new RuleManagerWindow(rules, rules[1].Name, "", null, rulesPath: path);
            IntPtr list = NativeMethods.CreateWindowExW(0, "LISTBOX", "", NativeMethods.WS_CHILD,
                0, 0, 200, 200, host, IntPtr.Zero, module, IntPtr.Zero);
            AssertEqual("parser list created", list != IntPtr.Zero, true);
            typeof(RuleManagerWindow).GetField("_rulesList", instance)!.SetValue(manager, list);
            string package = Path.Combine(tempRoot, "replacement.lbp");
            File.WriteAllText(package, JsonSerializer.Serialize(new DisplayParserRulesExportPackage { ParserRules = [rules[1]] },
                LogBladeJsonSerializerContext.Default.DisplayParserRulesExportPackage));
            typeof(RuleManagerWindow).GetMethod("ImportRulesFromFile", instance)!.Invoke(manager, [package]);
            var imported = LoadParsers(path).Single();
            AssertEqual("import replaces the same name with a new ID", imported.Id != rules[1].Id, true);
            var captured = Capture(manager);
            AssertEqual("closing with the manager open captures the imported parser", captured.Parser, ParserSelection.From(imported));
            WindowStateStore.SavePreservingLastOpenedFileState(statePath, placement, captured);
            Open(WindowStateStore.LoadLastOpenedFileState(statePath), 1);
            Open(session with { ParserRuleName = "Renamed" }, 0);
            AssertEqual("an empty manager selection clears the previous parser",
                Capture(new RuleManagerWindow(rules, null)).Parser, default(ParserSelection));

            CheckFileChangeWithManager(tempRoot, host, combo, list);

            LastOpenedFileState Capture(RuleManagerWindow? current)
            {
                type.GetField("_openRuleManager", instance)!.SetValue(open, current);
                type.GetMethod("CaptureCurrentSuccessfulFileState", instance)!.Invoke(open, [placement]);
                return (LastOpenedFileState)type.GetField("_lastSuccessfullyOpenedFileState", instance)!.GetValue(open)!;
            }
        }
        finally
        {
            NativeMethods.DestroyWindow(host);
        }
    }

    private static void CheckFileChangeWithManager(string tempRoot, IntPtr host, IntPtr combo, IntPtr list)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(ViewerWindow);
        string path = Path.Combine(tempRoot, "file-change-rules.json");
        string statePath = Path.Combine(tempRoot, "file-change-window.json");
        string first = WriteLog(tempRoot, "first.log", "42\r\n");
        string second = WriteLog(tempRoot, "second.log", "42\r\n");
        string unmatched = WriteLog(tempRoot, "unmatched.log", "42\r\n");
        var a = Rule("A", @"first\.log");
        var b = Rule("B", @"second\.log");
        DisplayParserRuleStore.Save(path, [a, b]);
        var viewer = new ViewerWindow(LogContentSource.FromFile(first), ThemeSettingsStore.DefaultThemeName, parserRulesPath: path);
        using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8);
        pane.Create(host, NativeMethods.GetModuleHandleW(null));
        pane.SetBounds(new NativeMethods.RECT { right = 300, bottom = 160 }, visible: true);
        type.GetField("_hwnd", instance)!.SetValue(viewer, host);
        type.GetField("_parserCombo", instance)!.SetValue(viewer, combo);
        type.GetField("_mainPane", instance)!.SetValue(viewer, pane);
        type.GetMethod("LoadInitialParser", instance)!.Invoke(viewer, null);
        var manager = new RuleManagerWindow([a, b], a.Name, "", null, rulesPath: path);
        typeof(RuleManagerWindow).GetField("_rulesList", instance)!.SetValue(manager, list);
        typeof(RuleManagerWindow).GetMethod("ReloadList", instance)!.Invoke(manager, [a.Name]);
        type.GetField("_openRuleManager", instance)!.SetValue(viewer, manager);
        try
        {
            Open(second, b);
            AssertEqual("manager highlights the file match", NativeMethods.SendMessageW(list, NativeMethods.LB_GETCURSEL,
                IntPtr.Zero, IntPtr.Zero).ToInt32(), 1);
            var placement = new WindowStateSettings();
            type.GetMethod("CaptureCurrentSuccessfulFileState", instance)!.Invoke(viewer, [placement]);
            var captured = (LastOpenedFileState)type.GetField("_lastSuccessfullyOpenedFileState", instance)!.GetValue(viewer)!;
            WindowStateStore.SavePreservingLastOpenedFileState(statePath, placement, captured);
            var saved = WindowStateStore.LoadLastOpenedFileState(statePath)!.Value;
            AssertEqual("session stores the newly opened file", saved.FilePath, second);
            AssertEqual("session reopens with the applied parser", saved.Parser, ParserSelection.From(b));

            // Select A in the manager while the disabled combo still points to B.
            NativeMethods.SendMessageW(list, NativeMethods.LB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
            typeof(RuleManagerWindow).GetMethod("UpdateActiveRuleFromSelection", instance)!.Invoke(manager, null);
            Open(unmatched, a);
            var draft = a.Clone();
            draft.Stages[0].Template = "Draft:$1";
            type.GetField("_parserPreviewActive", instance)!.SetValue(viewer, true);
            type.GetField("_previewParserRule", instance)!.SetValue(viewer, draft);
            DisplayParserRuleStore.Save(path, [b, a]);
            Open(second, b);
            var edit = typeof(RuleManagerWindow).GetMethod("TrySaveEditedRule", instance)!
                .CreateDelegate<Func<DisplayParserRule, DisplayParserRule, string?>>(manager);
            AssertEqual("a draft still saves to its original ID after reload", edit(a, draft), null);
            var edited = LoadParsers(path);
            AssertEqual("the original rule receives the edit", edited.Single(rule => rule.Id == a.Id).Stages[0].Template, "Draft:$1");
            AssertEqual("saving an unrelated draft keeps the file match", manager.ActiveSelection, ParserSelection.From(b));
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Open(first, draft);
                Open(second, b);
            }

            type.GetField("_openRuleManager", instance)!.SetValue(viewer, null);
            type.GetMethod("ReloadParserRules", instance)!.Invoke(viewer, [manager.ActiveSelection]);
            AssertEqual("closing the manager retains the file match after reordering",
                NativeMethods.SendMessageW(combo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32(), 1);
        }
        finally
        {
            type.GetMethod("StopFileWatcher", instance)!.Invoke(viewer, null);
        }

        void Open(string file, DisplayParserRule expected)
        {
            AssertEqual("request file change", type.GetMethod("TryOpenFileInCurrentWindow", instance)!.Invoke(viewer, [file]), null);
            const uint complete = NativeMethods.WM_APP_OPEN_COMPLETE;
            NativeMethods.MSG message = default;
            AssertEqual("file open completed", System.Threading.SpinWait.SpinUntil(
                () => PeekMessageW(out message, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
            type.GetMethod("OnOpenComplete", instance)!.Invoke(viewer, [message.lParam]);
            AssertEqual("reader uses the selected parser", pane.Reader!.CurrentRows[0], expected.Stages[0].Template.Replace("$1", "42"));
            AssertEqual("manager follows the parser applied to the new file", manager.ActiveSelection, ParserSelection.From(expected));
        }

        static DisplayParserRule Rule(string name, string pattern) => new()
        {
            Name = name, FileNameRegex = pattern,
            Stages = [new DisplayParserStage { Mode = DisplayParserMode.Regex, Rule = "(.*)", Template = name + ":$1" }]
        };
    }

    private static void CheckSavedParserIds(string tempRoot, DisplayParserRule parser)
    {
        string path = Path.Combine(tempRoot, "parser-state-ids.json");
        Guid id = parser.Id!.Value;
        string state = $$$"""
            {"Left":12,"Top":34,"Width":640,"Height":480,
             "LastOpenedFilePath":"saved.log","LastOpenedParserRuleName":"{{{parser.Name}}}",
             "LastOpenedSessionId":"session","LastOpenedParserRuleId":VALUE,
             "LastOpenedSession":{"Version":1,"ManualFilters":[{"Query":"warning"}]}}
            """;

        foreach (string format in new[] { "N", "D" })
        {
            var restored = Read($"\"{id.ToString(format)}\"");
            AssertEqual("saved GUID restores the original ID", restored.ParserRuleId, id);
            AssertEqual("ID wins over a stale name", (restored with { ParserRuleName = "old" }).Parser.ResolveIndex([parser]), 0);
        }

        AssertEqual("a legacy null ID still resolves by name", Read("null").Parser.ResolveIndex([parser]), 0);
        foreach (string invalid in new[] { "\"bad\"", "\"\"", $"\"{Guid.Empty}\"", "3", "{}", "[]", "\"\\uD800\"" })
        {
            LastOpenedFileState restored = Read(invalid);
            AssertEqual("an invalid ID cannot fall back to the same name", restored.Parser.ResolveIndex([parser]), -1);
            AssertEqual("session with invalid parser can still be consumed", WindowStateStore.ClearLastOpenedFileStateIfMatches(path, restored), true);
        }

        LastOpenedFileState Read(string jsonId)
        {
            File.WriteAllText(path, state.Replace("VALUE", jsonId));
            AssertEqual("optional parser ID preserves placement", WindowStateStore.Load(path, _ => true)?.Left, 12);
            LastOpenedFileState restored = WindowStateStore.LoadLastOpenedFileState(path)!.Value;
            AssertEqual("optional parser ID preserves the file", restored.FilePath, "saved.log");
            AssertEqual("optional parser ID preserves the session", restored.SessionId, "session");
            AssertEqual("optional parser ID preserves filters", SavedFileSession.FromJson(restored.Session)?.ManualFilters?[0].Query, "warning");
            return restored;
        }
    }

    private static void CheckParserCopies(string tempRoot, DisplayParserRule original)
    {
        string path = Path.Combine(tempRoot, "parser-copies.json");
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var manager = new RuleManagerWindow([], null, "", null, rulesPath: path);
        var add = typeof(RuleManagerWindow).GetMethod("TrySaveNewRule", instance)!
            .CreateDelegate<Func<DisplayParserRule, string?>>(manager);
        var created = original.Clone();
        AssertEqual("new rule saved", add(created), null);
        AssertEqual("creation assigns an independent ID", created.Id != original.Id, true);
        AssertEqual("new ID persisted", LoadParsers(path).Single().Id, created.Id);

        var metadata = LogBladeJsonSerializerContext.Default;
        manager.SynchronizeForFile(LoadParsers(path), ParserSelection.From(created));
        var lbp = JsonNode.Parse(manager.PrepareRulesExport(error =>
            throw new InvalidOperationException("A valid export prompted for confirmation: " + error))!)!;
        var clipboard = JsonSerializer.SerializeToNode(original, metadata.DisplayParserRule)!.AsObject();
        JsonObject exported = lbp["parserRules"]![0]!.AsObject();
        AssertEqual("schema version unchanged", lbp["schemaVersion"]!.GetValue<int>(), 1);
        AssertEqual("exports and clipboard hide the ID", exported.ContainsKey("Id") || clipboard.ContainsKey("Id"), false);
        exported["Id"] = original.Id.ToString();
        clipboard["Id"] = original.Id.ToString();
        var imported = lbp.Deserialize(metadata.DisplayParserRulesExportPackage)!.ParserRules[0];
        object?[] paste = [clipboard.ToJsonString(), null, null];
        AssertEqual("native paste parser accepts a rule", typeof(RuleManagerWindow).GetMethod("TryParseClipboardRules", instance)!
            .Invoke(manager, paste), true);
        var pasted = ((List<DisplayParserRule>)paste[1]!).Single();
        AssertEqual("import ignores a supplied ID", imported.Id, null);
        AssertEqual("paste ignores a supplied ID", pasted.Id, null);
        var copy = typeof(RuleManagerWindow).GetMethod("CopyAsNewRule", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<DisplayParserRule, DisplayParserRule>>();
        DisplayParserRule[] copies = [copy(original), copy(imported), copy(pasted)];
        for (int i = 0; i < copies.Length; i++)
        {
            copies[i].Name = "Copy " + i;
        }

        DisplayParserRuleStore.Save(path, copies);
        AssertEqual("duplicate, import and paste have distinct persisted IDs",
            LoadParsers(path).Select(r => r.Id).Append(created.Id).Append(original.Id).Distinct().Count(), 5);
    }

    private static void CheckParserStorageFormats(string tempRoot)
    {
        const string legacy = """[{"Name":"R\u00e8gle","Sample":"TEXT","Stages":[{"Mode":"Json"}],"Extra":42}]""";
        string json = legacy.Replace("TEXT", "\u6771\u4eac \U0001F4C4");
        Guid id = Guid.NewGuid();
        string current = json.Insert(2, $"\"Id\":\"{id:N}\",");
        string path = Path.Combine(tempRoot, "parser-encodings.json");
        AssertInvalid(Encoding.UTF8.GetBytes(legacy.Replace("TEXT", @"\uD800")));
        AssertInvalid(Encoding.UTF8.GetBytes(current.Replace(id.ToString("N"), @"\uDC00")));
        Encoding[] encodings =
        [
            new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode, Encoding.BigEndianUnicode,
            Encoding.UTF32, new UTF32Encoding(bigEndian: true, byteOrderMark: true)
        ];
        foreach (Encoding encoding in encodings)
        {
            byte[] original = [.. encoding.GetPreamble(), .. encoding.GetBytes(current)];
            File.WriteAllBytes(path, original);
            AssertEqual("IDs from the previous branch are recognized", LoadParsers(path).Single().Id, id);
            AssertEqual("a valid file is not rewritten", File.ReadAllBytes(path).SequenceEqual(original), true);
            File.WriteAllBytes(path, [.. encoding.GetPreamble(), .. encoding.GetBytes(json)]);
            var migrated = LoadParsers(path).Single();
            AssertEqual("unicode sample preserved", migrated.Sample, "\u6771\u4eac \U0001F4C4");
            AssertEqual("migration writes UTF-8 without BOM", File.ReadAllBytes(path).AsSpan().StartsWith("["u8), true);
            AssertEqual("migration only patches IDs", JsonNode.Parse(File.ReadAllText(path))![0]!["Extra"]!.GetValue<int>(), 42);
            AssertEqual("new ID persisted", LoadParsers(path).Single().Id, migrated.Id);
            if (encoding is UnicodeEncoding or UTF32Encoding)
            {
                AssertInvalid([.. original, 0]);
                AssertInvalid(encoding.GetBytes(json));
                byte[] surrogate = encoding is UTF32Encoding ? [0x00, 0xD8, 0, 0] : [0x00, 0xD8];
                if (encoding.Preamble[0] != 0xFF)
                {
                    Array.Reverse(surrogate);
                }
                int index = json.IndexOf('\u6771');
                AssertInvalid([.. encoding.GetPreamble(), .. encoding.GetBytes(json[..index]), .. surrogate, .. encoding.GetBytes(json[index..])]);
                AssertInvalid([.. encoding.GetPreamble(), .. encoding.GetBytes("{broken")]);
            }
        }

        AssertInvalid("{broken"u8.ToArray());
        AssertInvalid([.. "[{\"Name\":\""u8, 0xFF, .. "\",\"Stages\":[{}]}]"u8]);
        File.WriteAllText(path, $$"""
            [
              {"Name":"A","Id":"{{id}}","Stages":[{}]},
              {"Name":"B","Id":"{{id:N}}","Stages":[{}]},
              {"Name":"C","Id":"bad","Stages":[{}]},
              {"Name":"D","Id":45,"Stages":[{}]},
              {"Name":"E","Id":"{{Guid.Empty}}","Stages":[{}]}
            ]
            """);
        var repaired = LoadParsers(path);
        AssertEqual("first valid ID kept", repaired[0].Id, id);
        AssertEqual("duplicate, invalid and empty IDs repaired", repaired.Where(r => r.Id is Guid g && g != Guid.Empty)
            .Select(r => r.Id).Distinct().Count(), 5);
        AssertEqual("repairs are stable", repaired.Select(r => r.Id).SequenceEqual(LoadParsers(path).Select(r => r.Id)), true);

        void AssertInvalid(byte[] bytes)
        {
            File.WriteAllBytes(path, bytes);
            AssertEqual("malformed parser file rejected", DisplayParserRuleStore.TryLoad(path, out var rules, out var error), false);
            AssertEqual("invalid input reports a decoding or JSON error", error is DecoderFallbackException or JsonException, true);
            AssertEqual("malformed parser file loads no partial rules", rules.Count, 0);
            AssertEqual("malformed parser file untouched", File.ReadAllBytes(path).SequenceEqual(bytes), true);
        }
    }
}
