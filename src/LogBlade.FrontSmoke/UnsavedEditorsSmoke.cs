using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

internal static partial class Program
{
    private static string ReadWindowText(IntPtr window)
    {
        var text = new StringBuilder(256);
        NativeMethods.GetWindowTextW(window, text, text.Capacity);
        return text.ToString();
    }

    // Runs the real editors in their own message loops. A prompt would block the next step.
    private static void RunUnsavedEditorDetection()
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const uint NextStep = NativeMethods.WM_APP + 60;
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 420, 240, IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        AssertEqual("create editor owner", host != IntPtr.Zero, true);
        ThemeDefinition original = AppTheme.CurrentDefinition;
        var steps = new Queue<Action>();
        Exception? failure = null;
        NativeMethods.SubclassProc driver = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message != NextStep)
            {
                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }

            try
            {
                steps.Dequeue()();
                if (steps.Count != 0)
                {
                    NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
                AuxiliaryWindowRegistry.CloseAll();
            }

            return IntPtr.Zero;
        };

        try
        {
            AppTheme.Initialize(ThemeSettingsStore.DefaultDefinition);
            AssertEqual("install editor driver", NativeMethods.SetWindowSubclass(host, driver, 1, 0), true);
            AssertUnsaved("no editor", false);

            var highlighting = new HighlightRuleManagerWindow([new HighlightRule { Pattern = "saved" }]);
            CheckEditor("highlighting", highlighting, "_patternEdit", () => highlighting.ShowModal(host, _ => false));

            DisplayParserRule rule = CreateRule();
            var ruleEditor = new RuleEditorWindow([rule], rule);
            CheckEditor("rule", ruleEditor, "_nameEdit", () => ruleEditor.ShowModal(host, null));

            var stage = new ParserStageEditorWindow(CreateRule().Stages[0]);
            CheckEditor("stage", stage, "_ruleEdit", () => stage.ShowModal(host, null));

            var newRule = new ParserStageEditorWindow([], "sample", "New rule", null, _ => null);
            CheckEditor("new rule", newRule, "_nameEdit", () => newRule.ShowModal(host, null));

            const string dark = ThemeSettingsStore.DefaultThemeName;
            var theme = new ThemeEditorWindow([dark, "Custom"], dark, ThemeSettingsStore.DefaultDefinition,
                _ => null, (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => null);
            CheckEditor("theme", theme, "_nameEdit", () => theme.ShowModal(host, _ => false), () =>
                typeof(ThemeEditorWindow).GetMethod("ShowTheme", Instance)!.Invoke(theme,
                [1, ThemeColorField.FromPalette(ThemeSettingsStore.DefaultPalette), ThemeSettingsStore.DefaultDefinition, null]));

            CheckNestedStage();
            CheckTableStage();
            AssertUnsaved("closed editors", false);
        }
        finally
        {
            NativeMethods.RemoveWindowSubclass(host, driver, 1);
            NativeMethods.DestroyWindow(host);
            AppTheme.Initialize(original);
        }

        static DisplayParserRule CreateRule() => new()
        {
            Name = "Rule",
            Stages = [new DisplayParserStage { Mode = DisplayParserMode.Regex, Rule = "(.*)", Template = "$1" }]
        };

        IntPtr Handle(object editor, string field) =>
            (IntPtr)editor.GetType().GetField(field, Instance)!.GetValue(editor)!;

        void Run(Action show, params Action[] actions)
        {
            foreach (Action action in actions)
            {
                steps.Enqueue(action);
            }

            NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
            show();
            if (failure is not null)
            {
                throw failure;
            }

            AssertEqual("all editor steps ran", steps.Count, 0);
        }

        void CheckEditor(string name, object editor, string field, Action show, Action? prepare = null)
        {
            string saved = "";
            Run(show,
                () =>
                {
                    prepare?.Invoke();
                    AssertUnsaved($"{name} without changes", false);
                    saved = ReadWindowText(Handle(editor, field));
                    AssertEqual($"{name} has text to change", saved.Length != 0, true);
                    NativeMethods.SetWindowTextW(Handle(editor, field), saved + "x");
                    AssertUnsaved($"{name} changed", true);
                },
                () =>
                {
                    AssertEqual($"{name} stays open", NativeMethods.IsWindow(Handle(editor, "_hwnd")), true);
                    AssertEqual($"{name} keeps the draft", ReadWindowText(Handle(editor, field)), saved + "x");
                    NativeMethods.SetWindowTextW(Handle(editor, field), saved);
                    AssertUnsaved($"{name} change undone", false);
                    NativeMethods.DestroyWindow(Handle(editor, "_hwnd"));
                });
        }

        void CheckTableStage()
        {
            DisplayParserRule? savedRule = null;
            var editor = new ParserStageEditorWindow([], "35=D|55=PETR4|", "Orders", null, rule =>
            {
                savedRule = rule;
                return null;
            });
            const int TemplateEditId = 105;
            IntPtr parent = IntPtr.Zero;
            Run(() => editor.ShowModal(host, null),
                () =>
                {
                    AssertEqual("another stage can follow JSON", NativeMethods.IsWindowEnabled(Handle(editor, "_addNewStageButton")), true);
                    parent = Handle(editor, "_hwnd");
                    NativeMethods.SendMessageW(Handle(editor, "_tableRadio"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    AssertEqual("no stage can follow Table", NativeMethods.IsWindowEnabled(Handle(editor, "_addNewStageButton")), false);
                    AssertContentContains("table without columns", ReadWindowText(Handle(editor, "_previewEdit")), "At least one column");
                    NativeMethods.SetWindowTextW(Handle(editor, "_templateEdit"), "55, 35");
                    // Multiline edits report typing, but not text set by the program.
                    NativeMethods.SendMessageW(parent, NativeMethods.WM_COMMAND,
                        new IntPtr((NativeMethods.EN_CHANGE << 16) | TemplateEditId),
                        Handle(editor, "_templateEdit"));
                    AssertEqual("table editor preview", ReadWindowText(Handle(editor, "_previewEdit")), "55 | 35\r\nPETR4 | D");
                    AssertUnsaved("table editor changed", true);
                },
                () => NativeMethods.SendMessageW(Handle(editor, "_saveButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero));
            AssertEqual("table editor closed after saving", NativeMethods.IsWindow(parent), false);
            AssertEqual("table editor saves one stage", savedRule!.Stages.Count, 1);
            AssertEqual("table editor saves the mode", savedRule.Stages[0].Mode, DisplayParserMode.Table);
            AssertEqual("table editor saves the columns", savedRule.Stages[0].Template, "55, 35");
        }

        void CheckNestedStage()
        {
            DisplayParserRule rule = CreateRule();
            var editor = new RuleEditorWindow([rule], rule);
            IntPtr stageRule = IntPtr.Zero;
            Run(() => editor.ShowModal(host, null),
                () =>
                {
                    NativeMethods.SendMessageW(Handle(editor, "_stagesList"), NativeMethods.LB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
                    NativeMethods.PostMessageW(Handle(editor, "_editStageButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                },
                () =>
                {
                    IntPtr stage = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                    AssertEqual("stage editor opened inside the rule editor", stage != Handle(editor, "_hwnd"), true);
                    NativeMethods.EnumChildWindows(stage, (child, _) =>
                    {
                        if (stageRule == IntPtr.Zero && ReadWindowText(child) == "(.*)")
                        {
                            stageRule = child;
                        }

                        return true;
                    }, IntPtr.Zero);
                    AssertEqual("stage rule field found", stageRule != IntPtr.Zero, true);
                    AssertUnsaved("nested editors without changes", false);

                    NativeMethods.SetWindowTextW(stageRule, "(a.*)");
                    AssertUnsaved("only the stage changed", true);
                    NativeMethods.SetWindowTextW(stageRule, "(.*)");
                    AssertUnsaved("stage change undone", false);

                    NativeMethods.SetWindowTextW(Handle(editor, "_nameEdit"), "Renamed");
                    AssertUnsaved("only the outer rule changed", true);
                    NativeMethods.SetWindowTextW(Handle(editor, "_nameEdit"), "Rule");
                    AssertUnsaved("rule change undone", false);
                    NativeMethods.DestroyWindow(stage);
                },
                () => NativeMethods.DestroyWindow(Handle(editor, "_hwnd")));
        }

        static void AssertUnsaved(string name, bool expected) =>
            AssertEqual(name, AuxiliaryWindowRegistry.HasUnsavedChanges(), expected);
    }
}
