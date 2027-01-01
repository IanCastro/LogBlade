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

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr GetListText(IntPtr list, uint message, IntPtr index, StringBuilder text);

    // Runs the real editors in their own message loops. A prompt would block the next step.
    private static void RunUnsavedEditorDetection(string tempRoot)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const uint NextStep = NativeMethods.WM_APP + 60, MustBeClosed = NextStep + 1, ShowNotice = NextStep + 2;
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 420, 240, IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        AssertEqual("create editor owner", host != IntPtr.Zero, true);
        ThemeDefinition original = AppTheme.CurrentDefinition;
        var steps = new Queue<Action>();
        Exception? failure = null;
        NativeMethods.SubclassProc driver = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message == ShowNotice)
            {
                NativeMethods.MessageBoxW(host, "Notice", "LogBlade", 0);
                return IntPtr.Zero;
            }

            if (message is not (NextStep or MustBeClosed))
            {
                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }

            try
            {
                if (message == MustBeClosed)
                {
                    AssertEqual("Esc closes " + ReadWindowText(lParam), NativeMethods.IsWindow(lParam), false);
                    return IntPtr.Zero;
                }

                steps.Dequeue()();
                if (steps.Count != 0)
                {
                    NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
                NativeMethods.PostMessageW(FindDialog(host, visible: false), NativeMethods.WM_COMMAND, new IntPtr(NativeMethods.IDNO), IntPtr.Zero);
                NativeMethods.PostMessageW(FindDialog(host, visible: false), NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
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
            CheckEscapeInAnotherWindow();
            CheckStageErrors();
            CheckRuleErrors();
            CheckManagerFocus();
            CheckManagerList();
            CheckHighlightingErrors();
            CheckThemeFocus();
            CheckThemeErrors();
            CheckColumnListErrors();
            CheckColumnListsReturn();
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

        // The guide, the Regex reference and the row details can have the focus while these windows are open.
        void CheckEscapeInAnotherWindow()
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
            var manager = new RuleManagerWindow([], null, "", null, rulesPath: path);
            Check(manager, () => manager.ShowModal(host, _ => false));
            var ruleEditor = new RuleEditorWindow([]);
            Check(ruleEditor, () => ruleEditor.ShowModal(host, null));
            var stage = new ParserStageEditorWindow();
            Check(stage, () => stage.ShowModal(host, null));
            var lists = new ColumnListsWindow(ColumnListStore.ForRules(path), null);
            Check(lists, () => lists.ShowModal(host, null));
            var highlighting = new HighlightRuleManagerWindow([]);
            Check(highlighting, () => highlighting.ShowModal(host, _ => false));
            const string dark = ThemeSettingsStore.DefaultThemeName;
            var theme = new ThemeEditorWindow([dark], dark, ThemeSettingsStore.DefaultDefinition,
                _ => null, (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => null);
            Check(theme, () => theme.ShowModal(host, _ => false));

            void Check(object editor, Action show)
            {
                string name = editor.GetType().Name;
                var other = new TextReferenceWindow("Reference", "text", () => { });
                IntPtr otherWindow = IntPtr.Zero;
                Run(show,
                    () =>
                    {
                        other.Show(host);
                        otherWindow = Handle(other, "_hwnd");
                        PressEscape(Handle(other, "_referenceEdit"));
                    },
                    () => { },
                    () =>
                    {
                        IntPtr window = Handle(editor, "_hwnd");
                        AssertEqual($"Esc in another window keeps {name} open", NativeMethods.IsWindow(window), true);
                        AssertEqual($"Esc closes the focused window with {name} open", NativeMethods.IsWindow(otherWindow), false);
                        AssertEqual($"Esc can close {name} without a focused control", UnsavedConfigurationPrompt.IsEscapeMessage(window,
                            new NativeMethods.MSG { hwnd = window, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(NativeMethods.VK_ESCAPE) }), true);
                        PressEscape(NativeMethods.GetNextDlgTabItem(window, IntPtr.Zero, false));
                        NativeMethods.PostMessageW(host, MustBeClosed, IntPtr.Zero, window);
                    });
                AssertEqual($"Esc closes {name}", NativeMethods.IsWindow(Handle(editor, "_hwnd")), false);
            }

            static void PressEscape(IntPtr control)
            {
                NativeMethods.SetFocus(control);
                AssertEqual("the control has the focus", NativeMethods.GetFocus(), control);
                NativeMethods.PostMessageW(control, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
            }
        }

        void CheckStageErrors()
        {
            var editor = new ParserStageEditorWindow([], "35=D|55=PETR4|", "Orders", null, _ => "Not saved.");
            Run(() => editor.ShowModal(host, null),
            [
                .. Reactivate(editor, "_beforeEdit"),
                .. SaveWithError(editor, "Name is required.", "_nameEdit", () => SetText(editor, "_nameEdit", " ")),
                .. SaveWithError(editor, "File name Regex error", "_fileNameRegexEdit", () =>
                {
                    SetText(editor, "_nameEdit", "Orders");
                    SetText(editor, "_fileNameRegexEdit", "(");
                    Click(editor, "_regexRadio");
                    SetText(editor, "_ruleEdit", "(.*)");
                }),
                .. SaveWithError(editor, "Rule is required.", "_ruleEdit", () => SetText(editor, "_ruleEdit", "")),
                .. SaveWithError(editor, "At least one column", "_templateEdit", () =>
                {
                    Click(editor, "_tableRadio");
                    SetText(editor, "_templateEdit", "");
                }),
                .. SaveWithError(editor, "Column \"35\" is repeated.", "_templateEdit", () => SetText(editor, "_templateEdit", "35, 35")),
                .. SaveWithError(editor, "Regex error", "_ruleEdit", () => SetText(editor, "_ruleEdit", "(")),
                .. SaveWithError(editor, "Regex error", "_ruleEdit", () =>
                {
                    Click(editor, "_regexRadio");
                    SetText(editor, "_ruleEdit", "(");
                    SetText(editor, "_templateEdit", "${");
                }),
                .. SaveWithError(editor, "Output template", "_templateEdit", () => SetText(editor, "_ruleEdit", "(.*)")),
                .. SaveWithError(editor, "Not saved.", "_saveButton", () =>
                {
                    SetText(editor, "_templateEdit", "$1");
                    SetText(editor, "_fileNameRegexEdit", "");
                }),
                .. SaveWithError(editor, "Table cannot be used in a parser with Filter stages.", "_tableRadio", () =>
                {
                    Click(editor, "_filterRadio");
                    SetText(editor, "_ruleEdit", "35");
                    Click(editor, "_addNewStageButton");
                    Click(editor, "_tableRadio");
                    SetText(editor, "_ruleEdit", "(?<Key>\\w+)=(?<Value>\\w+)");
                    SetText(editor, "_templateEdit", "35");
                }),
                () => AssertEqual("the focus keeps the stage", ReadWindowText(Handle(editor, "_templateEdit")), "35"),
                () => NativeMethods.DestroyWindow(Handle(editor, "_hwnd"))
            ]);
        }

        void CheckRuleErrors()
        {
            DisplayParserRule rule = CreateRule();
            var editor = new RuleEditorWindow([rule], rule, null, _ => "Not saved.");
            Run(() => editor.ShowModal(host, null),
            [
                .. Reactivate(editor, "_sampleEdit"),
                .. SaveWithError(editor, "Name is required.", "_nameEdit", () => SetText(editor, "_nameEdit", "")),
                .. SaveWithError(editor, "File name Regex error", "_fileNameRegexEdit", () =>
                {
                    SetText(editor, "_nameEdit", "Rule");
                    SetText(editor, "_fileNameRegexEdit", "(");
                }),
                .. SaveWithError(editor, "Not saved.", "_saveButton", () => SetText(editor, "_fileNameRegexEdit", "")),
                .. ClickWithError(editor, "_editStageButton", "Select a stage to edit.", "_stagesList", () =>
                    NativeMethods.SendMessageW(Handle(editor, "_stagesList"), NativeMethods.LB_SETCURSEL, new IntPtr(-1), IntPtr.Zero)),
                .. ClickWithError(editor, "_removeStageButton", "Select a stage to remove.", "_stagesList", () => { }),
                .. SaveWithError(editor, "At least one parser stage is required.", "_stagesList", () =>
                {
                    NativeMethods.SendMessageW(Handle(editor, "_stagesList"), NativeMethods.LB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
                    Click(editor, "_removeStageButton");
                }),
                () => NativeMethods.DestroyWindow(Handle(editor, "_hwnd"))
            ]);
        }

        void CheckManagerFocus()
        {
            DisplayParserRule rule = CreateRule();
            var manager = new RuleManagerWindow([rule], rule.Name, "", null, rulesPath: System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json"));
            Run(() => manager.ShowModal(host, _ => false),
            [
                .. Reactivate(manager, "_duplicateButton"),
                () =>
                {
                    NativeMethods.SetFocus(Handle(manager, "_editButton"));
                    NativeMethods.PostMessageW(Handle(manager, "_editButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                },
                () =>
                {
                    IntPtr editor = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                    AssertEqual("the manager opened an editor", editor != Handle(manager, "_hwnd"), true);
                    NativeMethods.DestroyWindow(editor);
                },
                () => { },
                () => AssertEqual("closing the editor returns to the button that opened it", NativeMethods.GetFocus(), Handle(manager, "_editButton")),
                .. ClickWithError(manager, "_editButton", "Select a rule to edit.", "_rulesList", () =>
                    NativeMethods.SendMessageW(Handle(manager, "_rulesList"), NativeMethods.LB_SETCURSEL, new IntPtr(-1), IntPtr.Zero)),
                .. ClickWithError(manager, "_removeButton", "Select a rule to remove.", "_rulesList", () => { }),
                .. ClickWithError(manager, "_duplicateButton", "Select a rule to duplicate.", "_rulesList", () => { }),
                () => NativeMethods.DestroyWindow(Handle(manager, "_hwnd"))
            ]);
        }

        // The editor returns only after a dialog opened over it closes, and the manager can save its list before that.
        void CheckManagerList()
        {
            const uint ListText = 0x0189, ListCount = 0x018B; // LB_GETTEXT and LB_GETCOUNT
            string path = System.IO.Path.Combine(tempRoot, "manager-list.json");
            DisplayParserRule[] rules = [CreateRule(), CreateRule()];
            (rules[0].Name, rules[1].Name) = ("A", "C");
            DisplayParserRuleStore.Save(path, rules);
            var manager = new RuleManagerWindow(LoadParsers(path), "A", "", null, rulesPath: path);
            IntPtr editor = IntPtr.Zero;
            Run(() => manager.ShowModal(host, _ => false),
            [
                // A dialog of the main window, like Open.
                .. Add("B", () => NativeMethods.PostMessageW(host, ShowNotice, IntPtr.Zero, IntPtr.Zero)),
                () => SelectAndPress("A", "_duplicateButton"),
                () => PostToDialog(NativeMethods.WM_CLOSE),
                .. AfterDialog("duplicating a rule", "A, C, B, A Copy", active: "A Copy"),

                // The confirmation of the manager itself.
                .. Add("D", () => SelectAndPress("C", "_removeButton")),
                () => PostToDialog(NativeMethods.WM_COMMAND, NativeMethods.IDYES),
                .. AfterDialog("removing a rule", "A, B, A Copy, D", active: "D"),

                // Opening a file reads the rules again.
                .. Add("E", () => NativeMethods.PostMessageW(host, ShowNotice, IntPtr.Zero, IntPtr.Zero)),
                () =>
                {
                    List<DisplayParserRule> saved = LoadParsers(path);
                    manager.SynchronizeForFile(saved, ParserSelection.From(saved[0]));
                    PostToDialog(NativeMethods.WM_CLOSE);
                },
                .. AfterDialog("opening a file", "A, B, A Copy, D, E", active: "A"),

                // An edited rule also shows its new name before the editor returns.
                .. Save("F", () => SelectAndPress("A", "_editButton"), () => NativeMethods.PostMessageW(host, ShowNotice, IntPtr.Zero, IntPtr.Zero)),
                () => PostToDialog(NativeMethods.WM_CLOSE),
                .. AfterDialog("editing a rule", "F, B, A Copy, D, E", active: "F"),

                () => SelectAndPress("F", "_removeButton"),
                () => PostToDialog(NativeMethods.WM_COMMAND, NativeMethods.IDYES),
                .. AfterDialog("removing the active rule", "B, A Copy, D, E", active: null, highlighted: "B"),
                () => NativeMethods.DestroyWindow(Handle(manager, "_hwnd"))
            ]);

            Action[] Add(string name, Action showDialog) => Save(name, () => Press("_addButton"), showDialog);

            Action[] Save(string name, Action openEditor, Action showDialog) =>
            [
                openEditor,
                () =>
                {
                    editor = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                    AssertEqual("the manager opened the editor of " + name, editor != Handle(manager, "_hwnd"), true);
                    NativeMethods.SendMessageW(NativeMethods.GetDlgItem(editor, 101), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    NativeMethods.SetWindowTextW(NativeMethods.GetDlgItem(editor, 108), name);
                    NativeMethods.SetWindowTextW(NativeMethods.GetDlgItem(editor, 104), "(.*)");
                    NativeMethods.SetWindowTextW(NativeMethods.GetDlgItem(editor, 105), "$1");
                    showDialog();
                },
                () =>
                {
                    AssertEqual("a dialog is open over the editor of " + name, FindDialog(host, visible: false) != IntPtr.Zero, true);
                    NativeMethods.PostMessageW(NativeMethods.GetDlgItem(editor, NativeMethods.IDOK), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                },
                () =>
                {
                    AssertEqual("the editor saved " + name, NativeMethods.IsWindow(editor), false);
                    AssertRules("saving " + name, string.Join(", ", LoadParsers(path).Select(rule => rule.Name)), active: name);
                }
            ];

            Action[] AfterDialog(string action, string expected, string? active, string? highlighted = null) =>
            [
                () => { },
                () =>
                {
                    AssertEqual("the dialog closed after " + action, FindDialog(host, visible: false), IntPtr.Zero);
                    AssertRules(action, expected, active, highlighted);
                }
            ];

            void Press(string button) =>
                NativeMethods.PostMessageW(Handle(manager, button), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);

            void SelectAndPress(string name, string button)
            {
                int index = manager.SavedRules.ToList().FindIndex(rule => rule.Name == name);
                NativeMethods.SendMessageW(Handle(manager, "_rulesList"), NativeMethods.LB_SETCURSEL, new IntPtr(index), IntPtr.Zero);
                Press(button);
            }

            void PostToDialog(uint message, int answer = 0) =>
                NativeMethods.PostMessageW(FindDialog(host, visible: false), message, new IntPtr(answer), IntPtr.Zero);

            void AssertRules(string action, string expected, string? active, string? highlighted = null)
            {
                IntPtr list = Handle(manager, "_rulesList");
                int count = NativeMethods.SendMessageW(list, ListCount, IntPtr.Zero, IntPtr.Zero).ToInt32();
                string[] shown = [.. Enumerable.Range(0, count).Select(index =>
                {
                    var text = new StringBuilder(256);
                    GetListText(list, ListText, new IntPtr(index), text);
                    return text.ToString();
                })];
                AssertEqual(action + " keeps the saved rules", string.Join(", ", LoadParsers(path).Select(rule => rule.Name)), expected);
                AssertEqual(action + " keeps the rules of the manager", string.Join(", ", manager.SavedRules.Select(rule => rule.Name)), expected);
                AssertEqual(action + " shows every rule", string.Join(", ", shown), expected);
                AssertEqual(action + " keeps the active rule", manager.ActiveSelection.Name, active);
                AssertEqual(action + " highlights the rule", shown.ElementAtOrDefault(
                    NativeMethods.SendMessageW(list, NativeMethods.LB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32()), highlighted ?? active);
            }
        }

        void CheckHighlightingErrors()
        {
            var highlighting = new HighlightRuleManagerWindow([new HighlightRule { Pattern = "first" }, new HighlightRule { Pattern = "second" }]);
            Run(() => highlighting.ShowModal(host, _ => false),
            [
                .. Reactivate(highlighting, "_patternEdit"),
                .. ClickWithError(highlighting, "_okButton", "Rule 1: Pattern is required.", "_patternEdit", () => SetText(highlighting, "_patternEdit", "")),
                .. ClickWithError(highlighting, "_duplicateButton", "Select a rule to duplicate.", "_rulesList", () =>
                    NativeMethods.SendMessageW(Handle(highlighting, "_rulesList"), NativeMethods.LB_SETCURSEL, new IntPtr(-1), IntPtr.Zero)),
                .. ClickWithError(highlighting, "_removeButton", "Select a rule to remove.", "_rulesList", () => { }),
                () => NativeMethods.DestroyWindow(Handle(highlighting, "_hwnd"))
            ]);
        }

        void CheckThemeFocus()
        {
            const string Dark = ThemeSettingsStore.DefaultThemeName;
            var theme = new ThemeEditorWindow([Dark], Dark, ThemeSettingsStore.DefaultDefinition,
                _ => null, (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => null);
            Run(() => theme.ShowModal(host, _ => false),
            [
                .. Reactivate(theme, "_groupCombo"),
                () => NativeMethods.DestroyWindow(Handle(theme, "_hwnd"))
            ]);
        }

        // The error can be in a field that is not the last one with the focus, and in a color that is not shown.
        void CheckThemeErrors()
        {
            const string Dark = ThemeSettingsStore.DefaultThemeName;
            var theme = new ThemeEditorWindow([Dark, "Custom"], Dark, ThemeSettingsStore.DefaultDefinition,
                definition => definition.NativeMode == ThemeNativeMode.Light ? "No preview." : null,
                (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => "Not renamed.");
            ThemeSettings colors = ThemeColorField.FromPalette(ThemeSettingsStore.DefaultPalette);
            Run(() => theme.ShowModal(host, _ => false),
            [
                .. SaveFrom("_nameEdit", colors with { Background = "#123" }, "Custom", "Background must use", "_colorEdit"),
                () => AssertColor("Surfaces and controls", "Background", "#123"),
                () => AssertEqual("the color that was already shown keeps its cursor",
                    NativeMethods.SendMessageW(Handle(theme, "_colorEdit"), NativeMethods.EM_GETSEL, IntPtr.Zero, IntPtr.Zero).ToInt32() & 0xFFFF, 2),
                .. SaveFrom("_nameEdit", colors with { MutedText = "gray" }, "Custom", "MutedText must use", "_colorEdit"),
                () => AssertColor("Text and links", "Muted text", "gray"),
                .. SaveFrom("_themes", colors with { GridLine = "" }, "bad name", "GridLine must use", "_colorEdit"),
                () => AssertColor("Viewer and grid", "Grid line", ""),
                .. SaveFrom("_colorEdit", colors, "bad name", "Choose a non-reserved name", "_nameEdit"),
                .. SaveFrom("_colorEdit", colors, Dark, "Choose a non-reserved name", "_nameEdit"),
                .. SaveFrom("_nameEdit", colors with { NativeMode = "Other", Background = "#123" }, "Custom", "NativeMode must be", "_modeCombo"),
                .. SaveFrom("_themes", colors with { NativeMode = "Light" }, "Custom", "No preview.", "_themes"),
                .. SaveFrom("_colorEdit", colors, "Renamed", "Not renamed.", "_colorEdit"),
                () => NativeMethods.DestroyWindow(Handle(theme, "_hwnd"))
            ]);

            // The unsaved changes prompt also saves an invalid theme. The Save button is disabled for it.
            Action[] SaveFrom(string focus, ThemeSettings draft, string name, string error, string field) =>
                ExpectError(theme, error, field, () =>
                {
                    typeof(ThemeEditorWindow).GetMethod("ShowTheme", Instance)!.Invoke(theme, [1, colors, ThemeSettingsStore.DefaultDefinition, null]);
                    typeof(ThemeEditorWindow).GetField("_draft", Instance)!.SetValue(theme, draft with { });
                    typeof(ThemeEditorWindow).GetMethod("SyncControls", Instance)!.Invoke(theme, null);
                    SetText(theme, "_nameEdit", name);
                    NativeMethods.SendMessageW(Handle(theme, "_colorEdit"), NativeMethods.EM_SETSEL, new IntPtr(2), new IntPtr(2));
                    NativeMethods.SetFocus(Handle(theme, focus));
                    NativeMethods.PostMessageW(Handle(theme, "_hwnd"), NativeMethods.WM_COMMAND, new IntPtr(NativeMethods.IDOK), IntPtr.Zero);
                });

            void AssertColor(string group, string color, string text)
            {
                var field = (ThemeColorField)typeof(ThemeEditorWindow).GetProperty("SelectedField", Instance)!.GetValue(theme)!;
                AssertEqual("the invalid color is shown", (ReadWindowText(Handle(theme, "_groupCombo")), field.Label, ReadWindowText(Handle(theme, "_colorEdit"))),
                    (group, color, text));
            }
        }

        // Closing the lists returns to the button. After saving, the next step is choosing a list.
        void CheckColumnListsReturn()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var editor = new ParserStageEditorWindow([], "35=D|", "Orders", null, _ => null)
            {
                ColumnLists = ColumnListStore.ForRules(System.IO.Path.Combine(folder, "parser-rules.json"))
            };
            try
            {
                Run(() => editor.ShowModal(host, null),
                [
                    () => Click(editor, "_tableRadio"),
                    .. EditLists(lists => NativeMethods.SendMessageW(lists, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero)),
                    () => AssertEqual("closing the lists returns to the button", NativeMethods.GetFocus(), Handle(editor, "_editColumnListsButton")),
                    .. EditLists(lists =>
                    {
                        NativeMethods.SetWindowTextW(NativeMethods.GetDlgItem(lists, 105), "35=MsgType");
                        NativeMethods.SendMessageW(NativeMethods.GetDlgItem(lists, NativeMethods.IDOK), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    }),
                    () => AssertEqual("saving the lists goes to the list of the parser", NativeMethods.GetFocus(), Handle(editor, "_columnListCombo")),
                    () => NativeMethods.DestroyWindow(Handle(editor, "_hwnd"))
                ]);
            }
            finally
            {
                if (System.IO.Directory.Exists(folder))
                {
                    System.IO.Directory.Delete(folder, recursive: true);
                }
            }

            Action[] EditLists(Action<IntPtr> close) =>
            [
                () =>
                {
                    NativeMethods.SetFocus(Handle(editor, "_editColumnListsButton"));
                    NativeMethods.PostMessageW(Handle(editor, "_editColumnListsButton"), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                },
                () =>
                {
                    IntPtr lists = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot()[^1];
                    AssertEqual("the lists window opened", ReadWindowText(lists), "Column Lists");
                    close(lists);
                    AssertEqual("the lists window closed", NativeMethods.IsWindow(lists), false);
                },
                () => { }
            ];
        }

        void CheckColumnListErrors()
        {
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            var lists = new ColumnListsWindow(ColumnListStore.ForRules(System.IO.Path.Combine(folder, "parser-rules.json")), null);
            Run(() => lists.ShowModal(host, null),
            [
                .. Reactivate(lists, "_nameEdit"),
                .. SaveWithError(lists, "Line 1: write the column as key=name.", "_definitionsEdit", () => SetText(lists, "_definitionsEdit", "=name")),
                .. SaveWithError(lists, "Name is required.", "_nameEdit", () => SetText(lists, "_nameEdit", " ")),
                () => NativeMethods.DestroyWindow(Handle(lists, "_hwnd"))
            ]);
        }

        // Activating another window and coming back, like Alt+Tab. Close All disables every window while it asks the others.
        Action[] Reactivate(object editor, string field) =>
            [.. ReactivateOnce(editor, field, disabled: false), .. ReactivateOnce(editor, field, disabled: true)];

        Action[] ReactivateOnce(object editor, string field, bool disabled) =>
        [
            () =>
            {
                IntPtr window = Handle(editor, "_hwnd");
                IntPtr other = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW | NativeMethods.WS_VISIBLE,
                    -10000, -10000, 420, 240, IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
                NativeMethods.SetFocus(Handle(editor, field));
                NativeMethods.SetActiveWindow(other);
                IntPtr active = NativeMethods.GetActiveWindow();
                NativeMethods.EnableWindow(window, !disabled);
                NativeMethods.SetActiveWindow(window);
                NativeMethods.DestroyWindow(other);
                AssertEqual("another window was active", active, other);
                AssertEqual("the editor is active again", NativeMethods.GetActiveWindow(), window);
            },
            () => NativeMethods.EnableWindow(Handle(editor, "_hwnd"), true),
            () => AssertEqual($"{editor.GetType().Name} keeps the field with the focus when it is active again (disabled: {disabled})",
                NativeMethods.GetFocus(), Handle(editor, field))
        ];

        Action[] SaveWithError(object editor, string error, string field, Action prepare) =>
            ClickWithError(editor, "_saveButton", error, field, prepare);

        Action[] ClickWithError(object editor, string button, string error, string field, Action prepare) =>
            ExpectError(editor, error, field, () =>
            {
                prepare();
                NativeMethods.SetFocus(Handle(editor, button));
                NativeMethods.PostMessageW(Handle(editor, button), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            });

        Action[] ExpectError(object editor, string error, string field, Action start)
        {
            const int MessageTextId = 0xFFFF;
            return
            [
                start,
                () =>
                {
                    // Windows shows the message only after the queue is empty, and this step is still in it.
                    IntPtr dialog = FindDialog(Handle(editor, "_hwnd"), visible: false);
                    string message = ReadWindowText(NativeMethods.GetDlgItem(dialog, MessageTextId));
                    NativeMethods.SendMessageW(dialog, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    AssertContentContains("editor error", message, error);
                },
                // The window asks for its focus back after the message is closed, and that request is behind this step.
                () => { },
                () =>
                {
                    AssertEqual("the error is closed", FindDialog(Handle(editor, "_hwnd"), visible: false), IntPtr.Zero);
                    AssertEqual($"{editor.GetType().Name}: {error} gives the focus to {field}", NativeMethods.GetFocus(), Handle(editor, field));
                }
            ];
        }

        void SetText(object editor, string field, string text) => NativeMethods.SetWindowTextW(Handle(editor, field), text);
        void Click(object editor, string button) =>
            NativeMethods.SendMessageW(Handle(editor, button), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);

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
            const int MessageTextId = 0xFFFF;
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
                        ShowFirstList();
                        AssertEqual("the first list keeps its name", ReadWindowText(Child(104)), "FIX");
                        AssertEqual("the first list keeps its text", NativeMethods.GetWindowTextLengthW(Child(105)), longText.Length);
                        AssertEqual("nothing is written before Save", System.IO.File.Exists(store.FilePath), false);
                        NativeMethods.PostMessageW(Child(NativeMethods.IDOK), NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                    },
                    () =>
                    {
                        // Windows shows the message only after the queue is empty, and this step is still in it.
                        IntPtr error = FindDialog(lists, visible: false);
                        string message = ReadWindowText(NativeMethods.GetDlgItem(error, MessageTextId));
                        NativeMethods.SendMessageW(error, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        AssertEqual("an empty list shows an error", message, "New list. Add at least one column, as key=name.");
                    },
                    // The window asks for its focus back after the message is closed, and that request is behind this step.
                    () => { },
                    () =>
                    {
                        AssertEqual("the error is closed", FindDialog(lists, visible: false), IntPtr.Zero);
                        AssertEqual("an empty list keeps the lists window open", NativeMethods.IsWindow(lists), true);
                        AssertEqual("an empty list is not saved", System.IO.File.Exists(store.FilePath), false);
                        AssertEqual("the empty list is shown", ReadWindowText(Child(104)), "New list");
                        AssertEqual("the columns are ready to be written", NativeMethods.GetFocus(), Child(105));
                        NativeMethods.SetWindowTextW(Child(105), "54=Side");
                        ShowFirstList();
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
            void ShowFirstList()
            {
                NativeMethods.SendMessageW(Child(101), NativeMethods.CB_SETCURSEL, IntPtr.Zero, IntPtr.Zero);
                NativeMethods.SendMessageW(lists, NativeMethods.WM_COMMAND,
                    new IntPtr((NativeMethods.CBN_SELCHANGE << 16) | 101), Child(101));
            }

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
