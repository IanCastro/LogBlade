using System;
using System.Collections.Generic;
using System.Linq;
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

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetDlgCtrlID(IntPtr hwnd);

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
            CheckColumnLists();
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

        void CheckColumnLists()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "logblade-lists-" + Guid.NewGuid().ToString("N"));
            ColumnListStore store = ColumnListStore.ForRules(System.IO.Path.Combine(folder, "parser-rules.json"));
            DisplayParserRule? savedRule = null;
            DisplayParserStage table = new()
            {
                Mode = DisplayParserMode.Table, Rule = @"(?<Key>\d+)=(?<Value>.*?)\|", Template = "35, 55", ColumnListId = "missing"
            };
            var rule = new DisplayParserRule { Name = "Orders", Stages = [table], Sample = "35=D|55=PETR4|" };
            var editor = new ParserStageEditorWindow([rule], rule, null, next =>
            {
                savedRule = next;
                return null;
            })
            {
                ColumnLists = store
            };
            string longText = "35=MsgType\r\n  D=New Order Single\r\n" +
                string.Concat(Enumerable.Range(1000, 5000).Select(key => $"{key}=Name {key}\r\n"));
            IntPtr lists = IntPtr.Zero;
            string chosenId = "";
            try
            {
                Run(() => editor.ShowModal(host, null),
                    () =>
                    {
                        AssertEqual("the editor shows a missing list", ComboText(Handle(editor, "_columnListCombo")), "List not found");
                        AssertUnsaved("a missing list is not a change", false);
                        SelectList(0);
                        AssertUnsaved("the missing list can be removed", true);
                        SelectList(1);
                        AssertUnsaved("the missing list can be chosen again", false);
                        EscapeOpenList(Handle(editor, "_columnListCombo"));
                    },
                    () =>
                    {
                        AssertEqual("Esc in the open list keeps the stage editor", NativeMethods.IsWindow(Handle(editor, "_hwnd")), true);
                        AssertEqual("Esc closes the list of the stage editor", IsDropped(Handle(editor, "_columnListCombo")), false);
                        NativeMethods.PostMessageW(Handle(editor, "_editColumnListsButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    },
                    () =>
                    {
                        lists = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                        AssertEqual("the lists window opened", ReadWindowText(lists), "Column Lists");
                        EscapeOpenList(Child(101));
                    },
                    () =>
                    {
                        AssertEqual("Esc in the open list keeps the lists window", NativeMethods.IsWindow(lists), true);
                        AssertEqual("Esc closes the list of the lists window", IsDropped(Child(101)), false);
                        AssertEqual("the stage editor waits for it", NativeMethods.IsWindowEnabled(Handle(editor, "_hwnd")), false);
                        AssertUnsaved("a new empty list is not a change yet", false);
                        AssertEqual("a first list is ready to use", ReadWindowText(Child(104)), "New list");
                        NativeMethods.SetWindowTextW(Child(104), "FIX");
                        // Replacing the selection is limited like typing and pasting. Setting the text is not.
                        NativeMethods.SendMessageW(Child(105), 0x00C2, IntPtr.Zero, longText);
                        AssertEqual("a complete list can be pasted", NativeMethods.GetWindowTextLengthW(Child(105)), longText.Length);
                        AssertUnsaved("list changed", true);

                        Click(Child(102));
                        AssertEqual("a second list is empty", NativeMethods.GetWindowTextLengthW(Child(105)), 0);
                        AssertEqual("the second list has a name", ReadWindowText(Child(104)), "New list");
                        NativeMethods.SendMessageW(Child(101), NativeMethods.CB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
                        NativeMethods.SendMessageW(lists, NativeMethods.WM_COMMAND,
                            new IntPtr((NativeMethods.CBN_SELCHANGE << 16) | 101), Child(101));
                        AssertEqual("the first list keeps its name", ReadWindowText(Child(104)), "FIX");
                        AssertEqual("the first list keeps its text", NativeMethods.GetWindowTextLengthW(Child(105)), longText.Length);
                        AssertEqual("nothing is written before Save", System.IO.File.Exists(store.FilePath), false);
                        Click(Child(NativeMethods.IDOK));
                    },
                    () =>
                    {
                        AssertEqual("the lists window closed", NativeMethods.IsWindow(lists), false);
                        AssertEqual("the stage editor is available again", NativeMethods.IsWindowEnabled(Handle(editor, "_hwnd")), true);
                        AssertEqual("both lists were saved", store.Lists.Count, 2);
                        AssertEqual("the parser without a list uses the edited one", ComboText(Handle(editor, "_columnListCombo")), "FIX");
                        AssertEqual("the preview shows names", ReadWindowText(Handle(editor, "_previewEdit")),
                            "MsgType | 55\r\nNew Order Single | PETR4");
                        AssertUnsaved("the parser changed", true);
                        NativeMethods.PostMessageW(Handle(editor, "_editColumnListsButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    },
                    () =>
                    {
                        lists = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                        AssertEqual("the parser's list opens first", ReadWindowText(Child(104)), "FIX");
                        Click(Child(103));
                        AssertEqual("the next list is shown after deleting", ReadWindowText(Child(104)), "New list");
                        Click(Child(NativeMethods.IDCANCEL));
                    },
                    () =>
                    {
                        AssertEqual("Cancel keeps the deleted list", store.Lists.Count, 2);
                        AssertEqual("Cancel keeps the parser's list", ComboText(Handle(editor, "_columnListCombo")), "FIX");
                        NativeMethods.PostMessageW(Handle(editor, "_editColumnListsButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    },
                    () =>
                    {
                        lists = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                        AssertEqual("the lists window opened again", ReadWindowText(lists), "Column Lists");
                        NativeMethods.PostMessageW(Child(101), NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
                    },
                    () =>
                    {
                        AssertEqual("Esc with the list closed closes the lists window", NativeMethods.IsWindow(lists), false);

                        // Another window adds a list, and this one reads the file again when it opens a log.
                        chosenId = store.Lists[1].Id;
                        ColumnListStore other = ColumnListStore.ForRules(store.FilePath);
                        other.Save([ColumnList.Create("Added first"), .. store.Lists]);
                        AssertEqual("the lists were read again", store.TryReload(out _) && store.Lists.Count == 3, true);
                        SelectList(2);
                        AssertEqual("the editor still shows its own items", ComboText(Handle(editor, "_columnListCombo")), "New list");
                        Click(Handle(editor, "_saveButton"));
                    });
                AssertEqual("the parser saves the list shown on the screen", savedRule!.Stages[0].ColumnListId, chosenId);
            }
            finally
            {
                if (System.IO.Directory.Exists(folder))
                {
                    System.IO.Directory.Delete(folder, recursive: true);
                }
            }

            IntPtr Child(int id)
            {
                IntPtr found = IntPtr.Zero;
                NativeMethods.EnumChildWindows(lists, (child, _) =>
                {
                    if (GetDlgCtrlID(child) == id)
                    {
                        found = child;
                    }

                    return true;
                }, IntPtr.Zero);
                AssertEqual($"lists control {id} found", found != IntPtr.Zero, true);
                return found;
            }

            static void Click(IntPtr button) => NativeMethods.SendMessageW(button, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            void SelectList(int index)
            {
                IntPtr combo = Handle(editor, "_columnListCombo");
                NativeMethods.SendMessageW(combo, NativeMethods.CB_SETCURSEL, new IntPtr(index), IntPtr.Zero);
                NativeMethods.SendMessageW(Handle(editor, "_hwnd"), NativeMethods.WM_COMMAND,
                    new IntPtr((NativeMethods.CBN_SELCHANGE << 16) | 115), combo);
                AssertEqual("choosing a list keeps the items", NativeMethods.SendMessageW(combo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32(), index);
            }

            static void EscapeOpenList(IntPtr combo)
            {
                NativeMethods.SetFocus(combo);
                NativeMethods.SendMessageW(combo, NativeMethods.CB_SHOWDROPDOWN, new IntPtr(1), IntPtr.Zero);
                AssertEqual("the list is open", IsDropped(combo), true);
                NativeMethods.PostMessageW(combo, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
            }

            static bool IsDropped(IntPtr combo) =>
                NativeMethods.SendMessageW(combo, NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero;

            // A drop-down list reports the selected item as its window text.
            static string ComboText(IntPtr combo) => ReadWindowText(combo);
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
