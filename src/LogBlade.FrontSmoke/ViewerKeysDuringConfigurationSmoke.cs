using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    // The main window and Export stay usable while a configuration is open, so their keys must work in that message loop too.
    private static void RunViewerKeysDuringConfiguration(string tempRoot)
    {
        // In another kind of apartment, Windows creates the file dialog in a thread of its own, where the test does not look for it.
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                TestViewerKeysDuringConfiguration(tempRoot);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        AssertEqual("the thread for the file dialog", thread.TrySetApartmentState(ApartmentState.STA), true);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    private static void TestViewerKeysDuringConfiguration(string tempRoot)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const uint NextStep = NativeMethods.WM_APP + 60, OpenFile = NextStep + 1, ShowNotice = NextStep + 2;
        const int MessageTextId = 0xFFFF;
        Type type = typeof(ViewerWindow);
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        string rules = Path.Combine(tempRoot, "viewer-keys-rules.json");
        LogContentSource content = MemorySource("35=D|55=PETR4|\r\n35=8|55=VALE3|");
        var viewer = new ViewerWindow(content, ThemeSettingsStore.DefaultThemeName, parserRulesPath: rules);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_OVERLAPPEDWINDOW,
            100, 100, 1200, 700, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("viewer keys host created", host != IntPtr.Zero, true);
        var steps = new Queue<Action>();
        var clicked = new List<IntPtr>();
        int closeRequests = 0;
        bool waiting = false;
        Exception? failure = null;
        NativeMethods.SubclassProc driver = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message == NativeMethods.WM_COMMAND && NativeMethods.HighWord(wParam) == NativeMethods.BN_CLICKED)
            {
                clicked.Add(lParam);
                return IntPtr.Zero;
            }

            if (message == NativeMethods.WM_CLOSE)
            {
                closeRequests++;
                return IntPtr.Zero;
            }

            if (message == OpenFile)
            {
                type.GetMethod("OpenFileInCurrentWindow", Instance)!.Invoke(viewer, null);
                return IntPtr.Zero;
            }

            if (message == ShowNotice)
            {
                Func<IntPtr> owner = () => host;
                type.GetMethod("ShowErrorNotice", Instance)!.Invoke(viewer, ["notice", owner]);
                return IntPtr.Zero;
            }

            if (message != NextStep)
            {
                return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
            }

            try
            {
                waiting = false;
                steps.Peek()();
                if (waiting)
                {
                    // A native dialog only appears when its message loop is not busy.
                    Task.Delay(40).ContinueWith(_ => NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero));
                    return IntPtr.Zero;
                }

                steps.Dequeue();
                if (steps.Count != 0)
                {
                    NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
                }
            }
            catch (Exception ex)
            {
                failure = ex;
                steps.Clear();
                NativeMethods.PostMessageW(FindDialog(host, visible: false), NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                AuxiliaryWindowRegistry.CloseAll();
            }

            return IntPtr.Zero;
        };

        using var keyboard = new TestKeyboard(clearOtherKeys: true);
        try
        {
            keyboard.SetModifiers();
            Field("_hwnd").SetValue(viewer, host);
            Field("_font").SetValue(viewer, NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT));
            type.GetMethod("CreateParserControls", Instance)!.Invoke(viewer, [module]);
            var table = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8);
            table.Create(host, module);
            Field("_mainPane").SetValue(viewer, table);
            SavedFilterLevel filter = new() { Query = "35", UseRegex = false };
            type.GetMethod("RestoreFileSessionLayout", Instance)!.Invoke(viewer, [new SavedFileSession
            {
                Version = SavedFileSession.CurrentVersion,
                ManualFilters = [filter],
                DetachedBranches = [new SavedDetachedBranch { Number = 1, ParentNumber = 0, ParentManualPrefixCount = 1, Filters = [filter] }.ToJson()]
            }]);
            table.SetBounds(new NativeMethods.RECT { top = 60, right = 1150, bottom = 400 }, visible: true);
            TableProjectedViewport reader = TableViewport(content, TableRule("35"));
            reader.ReadFromPercentage(0d, table.VisibleLineCount);
            table.SetReader(reader, table.VisibleLineCount);
            NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNORMAL);
            AssertEqual("install viewer keys driver", NativeMethods.SetWindowSubclass(host, driver, 1, 0), true);

            object detached = ((IList)Field("_detachedSearchBranches").GetValue(viewer)!)[0]!;
            IntPtr detachedHost = ((DetachedFilterWindow)detached.GetType().GetProperty("Window")!.GetValue(detached)!).Hwnd;
            IntPtr detachedEdit = LevelControl(detached, "SearchEdit");
            object root = Field("_rootSearchBranch").GetValue(viewer)!;
            IntPtr filterEdit = LevelControl(root, "SearchEdit");
            IntPtr filterRegex = LevelControl(root, "RegexCheckbox");
            IntPtr open = (IntPtr)Field("_openButton").GetValue(viewer)!;
            IntPtr paste = (IntPtr)Field("_pasteButton").GetValue(viewer)!;
            var edits = (MemoryDocumentEdits)Field("_memoryEdits").GetValue(viewer)!;
            var editRequests = (ICollection)typeof(MemoryDocumentEdits).GetField("_requests", Instance)!.GetValue(edits)!;
            var handleViewerKey = type.GetMethod("TryHandleKey", Instance)!.CreateDelegate<Func<NativeMethods.MSG, bool>>(viewer);
            var handleKey = type.GetMethod("TryHandleKeyDuringConfiguration", Instance)!.CreateDelegate<Func<NativeMethods.MSG, bool>>(viewer);

            // The order of the panes is tested elsewhere. Here the key only has to work as it does without another window.
            NativeMethods.SetFocus(table.Hwnd);
            keyboard.SetModifiers(control: true);
            AssertEqual("Ctrl+Tab without another window", (bool)type.GetMethod("TryHandleGlobalShortcut", Instance)!.Invoke(viewer,
                [new NativeMethods.MSG { hwnd = table.Hwnd, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(NativeMethods.VK_TAB) }])!, true);
            keyboard.SetModifiers();
            IntPtr nextPane = NativeMethods.GetFocus();
            AssertEqual("Ctrl+Tab reaches another pane", nextPane != table.Hwnd, true);

            var manager = new RuleManagerWindow([], null, "", null, rulesPath: rules);
            CheckConfiguration(manager, () => manager.ShowModal(host, handleKey));
            var ruleEditor = new RuleEditorWindow([]);
            CheckConfiguration(ruleEditor, () => ruleEditor.ShowModal(host, handleKey));
            var stage = new ParserStageEditorWindow();
            CheckConfiguration(stage, () => stage.ShowModal(host, handleKey));
            var highlighting = new HighlightRuleManagerWindow([]);
            CheckConfiguration(highlighting, () => highlighting.ShowModal(host, handleKey));
            const string dark = ThemeSettingsStore.DefaultThemeName;
            var theme = new ThemeEditorWindow([dark], dark, ThemeSettingsStore.DefaultDefinition,
                _ => null, (_, _, _, _) => null, (_, _, _) => null, (_, _, _, _, _, _) => null);
            CheckConfiguration(theme, () => theme.ShowModal(host, handleKey));

            // The column lists disable the editor that opens them, and not the main window.
            IntPtr listsOwner = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_POPUP, 0, 0, 10, 10, host, IntPtr.Zero, module, IntPtr.Zero);
            AuxiliaryWindowRegistry.RegisterConfigurationWindow(listsOwner);
            var lists = new ColumnListsWindow(ColumnListStore.ForRules(rules), null);
            CheckConfiguration(lists, () => lists.ShowModal(listsOwner, handleKey));
            AuxiliaryWindowRegistry.Unregister(listsOwner);
            NativeMethods.DestroyWindow(listsOwner);

            // Export has no message loop. It opens with its own command, and then the viewer has no loaded file, as in the other checks.
            Check(nameof(ExportOptionsWindow), () => ExportWindows().Single(), () =>
            {
                OpenExport();
                Field("_detectedEncoding").SetValue(viewer, null);
                RunViewerLoop();
            }, export: true);
            CheckExportAndConfiguration(exportFirst: false);
            CheckExportAndConfiguration(exportFirst: true);

            void OpenExport()
            {
                Field("_detectedEncoding").SetValue(viewer, LogEncodingDetector.DetectEncoding(content));
                type.GetMethod("ExportCurrentOutput", Instance)!.Invoke(viewer, [host]);
            }

            // The loop of the main window.
            void RunViewerLoop()
            {
                while ((steps.Count != 0 || ExportWindows().Count != 0) && NativeMethods.GetMessageW(out NativeMethods.MSG message, IntPtr.Zero, 0, 0) > 0)
                {
                    if (!handleViewerKey(message))
                    {
                        NativeMethods.TranslateMessage(ref message);
                        NativeMethods.DispatchMessageW(ref message);
                    }
                }
            }

            // Each window has its own keys, and one never waits for the other to close.
            void CheckExportAndConfiguration(bool exportFirst)
            {
                string name = exportFirst ? "Export before Highlighting" : "Export after Highlighting";
                var editor = new HighlightRuleManagerWindow([new HighlightRule { Pattern = "saved" }]);
                IntPtr highlighting = IntPtr.Zero, export = IntPtr.Zero;
                IntPtr disabled = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_POPUP, 0, 0, 10, 10, host, IntPtr.Zero, module, IntPtr.Zero);
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(disabled);
                NativeMethods.EnableWindow(disabled, false);
                if (exportFirst)
                {
                    OpenExport();
                }

                Field("_detectedEncoding").SetValue(viewer, LogEncodingDetector.DetectEncoding(content));
                Press(name, "Ctrl+Shift+S in the table", () => table.Hwnd, NativeMethods.VK_S, () => ExportWindows().Count == 1, control: true, shift: true);
                steps.Enqueue(() => (highlighting, export) = (Handle(editor, "_hwnd"), ExportWindows().Single()));
                Press(name, "Enter in the table", () => table.Hwnd, NativeMethods.VK_RETURN, () => Details() is not null);
                Press(name, "Tab in Highlighting", () => FirstControl(highlighting), NativeMethods.VK_TAB, () => IsSecondControlFocused(highlighting));
                Press(name, "Tab in Export", () => FirstControl(export), NativeMethods.VK_TAB, () => IsSecondControlFocused(export));
                Press(name, "Esc in an open list of Export", () => FirstControl(export), NativeMethods.VK_ESCAPE,
                    () => NativeMethods.IsWindow(export) &&
                        NativeMethods.SendMessageW(FirstControl(export), NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero) == IntPtr.Zero,
                    prepare: () =>
                    {
                        NativeMethods.SetFocus(FirstControl(export));
                        NativeMethods.SendMessageW(FirstControl(export), NativeMethods.CB_SHOWDROPDOWN, new IntPtr(1), IntPtr.Zero);
                    });

                Press(name, "Esc in Highlighting with a draft", () => FirstControl(highlighting), NativeMethods.VK_ESCAPE, () => true,
                    prepare: () => NativeMethods.SetWindowTextW(Handle(editor, "_patternEdit"), "draft"));
                WaitFor(name, "the unsaved changes prompt", () => FindDialog(host) != IntPtr.Zero);
                CloseDialog("the prompt");
                steps.Enqueue(() =>
                {
                    AssertEqual(name + ": Cancel keeps the draft", ReadWindowText(Handle(editor, "_patternEdit")), "draft");
                    NativeMethods.SetWindowTextW(Handle(editor, "_patternEdit"), "saved");
                });

                // A notice of the main window can appear while the user types in Highlighting.
                steps.Enqueue(() =>
                {
                    NativeMethods.SetFocus(Handle(editor, "_patternEdit"));
                    NativeMethods.PostMessageW(host, ShowNotice, IntPtr.Zero, IntPtr.Zero);
                });
                WaitFor(name, "the notice", () => FindDialog(host) != IntPtr.Zero);
                steps.Enqueue(() => AssertEqual(name + ": enabled during the notice", EnabledWindows(), (false, false, true)));
                CloseDialog("the notice");
                steps.Enqueue(() =>
                {
                    AssertEqual(name + ": enabled after the notice", EnabledWindows(), (true, true, true));
                    AssertEqual(name + ": a window with another one over it stays disabled after the notice", NativeMethods.IsWindowEnabled(disabled), false);
                    NativeMethods.SetActiveWindow(highlighting);
                });
                WaitFor(name, "the cursor returns to the same field", () => NativeMethods.GetFocus() == Handle(editor, "_patternEdit"));

                // A file dialog has its own message loop, so the windows that depend on another one wait for it.
                if (exportFirst)
                {
                    Press(name, "Enter in Export", () => FirstControl(export), NativeMethods.VK_RETURN, () => !NativeMethods.IsWindow(export));
                }
                else
                {
                    steps.Enqueue(() => NativeMethods.PostMessageW(host, OpenFile, IntPtr.Zero, IntPtr.Zero));
                }

                WaitFor(name, "the file dialog", () => FindDialog(host) != IntPtr.Zero);
                steps.Enqueue(() => AssertEqual(name + ": enabled during the file dialog", EnabledWindows(), (false, false, true)));
                CloseDialog("the file dialog");
                steps.Enqueue(() =>
                {
                    AssertEqual(name + ": enabled after the file dialog", EnabledWindows(), (true, !exportFirst, true));
                    AssertEqual(name + ": a window with another one over it stays disabled", NativeMethods.IsWindowEnabled(disabled), false);
                    Details()!.Dispose();
                });
                Press(name, "Esc in Highlighting", () => FirstControl(highlighting), NativeMethods.VK_ESCAPE, () => !NativeMethods.IsWindow(highlighting));
                if (!exportFirst)
                {
                    // The loop of Highlighting ended, and the loop of the main window continues.
                    Press(name, "Tab in Export alone", () => FirstControl(export), NativeMethods.VK_TAB, () => IsSecondControlFocused(export));
                    Press(name, "Esc in Export", () => FirstControl(export), NativeMethods.VK_ESCAPE, () => !NativeMethods.IsWindow(export));
                    WaitFor(name, "Esc in Export activates the main window", () => NativeMethods.GetActiveWindow() == host);
                    steps.Enqueue(() =>
                    {
                        OpenExport();
                        export = ExportWindows().Single();
                        AssertEqual(name + ": Export is active", NativeMethods.GetActiveWindow(), export);
                        NativeMethods.PostMessageW(export, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    });
                    WaitFor(name, "the X of Export activates the main window",
                        () => !NativeMethods.IsWindow(export) && NativeMethods.GetActiveWindow() == host);

                    Press(name, "Ctrl+Shift+S in a Detached", () => detachedEdit, NativeMethods.VK_S, () => ExportWindows().Count == 1, control: true, shift: true);
                    steps.Enqueue(() => export = ExportWindows().Single());
                    Press(name, "Esc in the Export of a Detached", () => FirstControl(export), NativeMethods.VK_ESCAPE, () => !NativeMethods.IsWindow(export));
                    WaitFor(name, "the Detached field gets the focus back",
                        () => NativeMethods.GetActiveWindow() == detachedHost && NativeMethods.GetFocus() == detachedEdit);
                }

                NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
                editor.ShowModal(host, handleKey);
                AssertEqual(name + ": Highlighting returned with Export open", failure is not null || ExportWindows().Count == (exportFirst ? 0 : 1), true);
                RunViewerLoop();
                AssertFinished(name);
                AssertEqual(name + ": no Export window", Field("_exportWindow").GetValue(viewer) is null, true);
                Field("_detectedEncoding").SetValue(viewer, null);
                AuxiliaryWindowRegistry.Unregister(disabled);
                NativeMethods.DestroyWindow(disabled);

                (bool Highlighting, bool Export, bool Details) EnabledWindows() => (NativeMethods.IsWindowEnabled(highlighting),
                    NativeMethods.IsWindowEnabled(export), NativeMethods.IsWindowEnabled(NativeMethods.GetAncestor(Details()!.TextButton, NativeMethods.GA_ROOT)));

                void CloseDialog(string label)
                {
                    steps.Enqueue(() => NativeMethods.PostMessageW(FindDialog(host), NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero));
                    WaitFor(name, label + " closes", () => FindDialog(host, visible: false) == IntPtr.Zero && NativeMethods.IsWindowEnabled(highlighting));
                }
            }

            void CheckConfiguration(object editor, Action show) => Check(editor.GetType().Name,
                () => (IntPtr)editor.GetType().GetField("_hwnd", Instance)!.GetValue(editor)!, show, export: false);

            void Check(string name, Func<IntPtr> window, Action show, bool export)
            {
                ViewportCopyRequest? copy = null;
                clicked.Clear();

                PressKey("Enter in the table", () => table.Hwnd, NativeMethods.VK_RETURN, () => Details() is not null);
                PressKey("Esc in the table", () => table.Hwnd, NativeMethods.VK_ESCAPE, () => Details() is null);
                PressKey("Tab in the toolbar", () => open, NativeMethods.VK_TAB, () => NativeMethods.GetFocus() == paste);
                PressKey("Shift+Tab in the toolbar", () => paste, NativeMethods.VK_TAB, () => NativeMethods.GetFocus() == open, shift: true);
                PressKey("Right in the toolbar", () => open, NativeMethods.VK_RIGHT, () => NativeMethods.GetFocus() == paste);
                PressKey("Enter in the toolbar", () => open, NativeMethods.VK_RETURN, () => clicked.Count == 1 && clicked[0] == open);
                PressKey("Left in a Filter", () => filterRegex, NativeMethods.VK_LEFT, () => NativeMethods.GetFocus() == filterEdit);
                PressKey("Tab in a Detached", () => detachedEdit, NativeMethods.VK_TAB,
                    () => NativeMethods.GetFocus() == NativeMethods.GetNextDlgTabItem(detachedHost, detachedEdit, false));
                PressKey("Ctrl+Tab", () => table.Hwnd, NativeMethods.VK_TAB, () => NativeMethods.GetFocus() == nextPane, control: true);
                PressSave("Ctrl+S in the table", () => table.Hwnd, shift: false);
                PressSave("Ctrl+S in a Detached", () => detachedEdit, shift: false);
                if (export)
                {
                    PressKey("Ctrl+Shift+S in the table", () => table.Hwnd, NativeMethods.VK_S,
                        () => ExportWindows().Count == 1 && FindDialog(host, visible: false) == IntPtr.Zero, control: true, shift: true);
                }
                else
                {
                    PressSave("Ctrl+Shift+S in the table", () => table.Hwnd, shift: true);
                }

                PressKey("Ctrl+Shift+V in the table", () => table.Hwnd, NativeMethods.VK_V, () => editRequests.Count == 1, control: true, shift: true,
                    prepare: () =>
                    {
                        // A pending copy gives the text, so the test does not read the clipboard.
                        copy = new ViewportCopyRequest();
                        typeof(ViewportPaneWindow).GetField("_pendingCopy", Instance)!.SetValue(table, copy);
                        typeof(ViewportPaneWindow).GetField("s_pendingCopy", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, copy);
                    });
                steps.Enqueue(() =>
                {
                    copy!.Complete();
                    edits.Drain();
                    AssertEqual($"{name}: the canceled append leaves the queue", editRequests.Count, 0);
                });

                // The row details have their own keys, and save like they do without a configuration window.
                PressKey("Enter opens the details again", () => table.Hwnd, NativeMethods.VK_RETURN, () => Details() is not null);
                PressSave("Ctrl+S in the row details", () => Details()!.FieldsPane.Hwnd, shift: false);

                PressClose("Ctrl+W in the table", () => table.Hwnd, closes: true);
                PressClose("Ctrl+W in a Detached", () => detachedEdit, closes: true);

                // What is typed in the window is not for the viewer. Only a configuration closes the document.
                PressClose("Ctrl+W in the window", () => FirstControl(window()), closes: !export);
                foreach (bool shift in new[] { false, true })
                {
                    PressKey($"Ctrl+{(shift ? "Shift+" : "")}S in the window", () => FirstControl(window()), NativeMethods.VK_S,
                        () => FindDialog(host, visible: false) == IntPtr.Zero, control: true, shift: shift);
                }

                PressKey("Tab in the window", () => FirstControl(window()), NativeMethods.VK_TAB,
                    () => IsSecondControlFocused(window()));
                steps.Enqueue(() =>
                {
                    AssertEqual($"{name}: still open with the details", (NativeMethods.IsWindow(window()), Details() is not null), (true, true));
                    Details()!.Dispose();
                    NativeMethods.DestroyWindow(window());
                });

                NativeMethods.PostMessageW(host, NextStep, IntPtr.Zero, IntPtr.Zero);
                show();
                AssertFinished(name);

                void PressKey(string label, Func<IntPtr> target, int key, Func<bool> worked, bool control = false, bool shift = false, Action? prepare = null) =>
                    Press(name, label, target, key, worked, control, shift, prepare);

                void PressClose(string label, Func<IntPtr> target, bool closes)
                {
                    PressKey(label, target, NativeMethods.VK_W, () => true, control: true);
                    // The request to close arrives one message later.
                    steps.Enqueue(() =>
                    {
                        AssertEqual($"{name}, {label}", closeRequests, closes ? 1 : 0);
                        closeRequests = 0;
                    });
                }

                // No file is loaded, so both commands answer with a message instead of a file dialog.
                // The message has its own loop, where the keys of the window would not work.
                void PressSave(string label, Func<IntPtr> target, bool shift)
                {
                    bool enabled = true;
                    PressKey(label, target, NativeMethods.VK_S, () =>
                    {
                        enabled = NativeMethods.IsWindowEnabled(window());
                        IntPtr dialog = FindDialog(host, visible: false);
                        var text = new StringBuilder(512);
                        NativeMethods.GetWindowTextW(NativeMethods.GetDlgItem(dialog, MessageTextId), text, text.Capacity);
                        NativeMethods.PostMessageW(dialog, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        return text.ToString() == $"Wait for the file to finish loading before {(shift ? "exporting" : "saving")}.";
                    }, control: true, shift: shift);
                    steps.Enqueue(() => AssertEqual($"{name}, {label}: enabled during the message", enabled, false));
                    WaitFor(name, label + ": enabled after the message", () => NativeMethods.IsWindowEnabled(window()));
                }
            }

            void Press(string name, string label, Func<IntPtr> target, int key, Func<bool> worked, bool control = false, bool shift = false, Action? prepare = null)
            {
                steps.Enqueue(() =>
                {
                    prepare?.Invoke();
                    IntPtr hwnd = target();
                    NativeMethods.SetFocus(hwnd);
                    AssertEqual($"{name}, {label}: focus", NativeMethods.GetFocus(), hwnd);
                    keyboard.SetModifiers(control, alt: false, shift);
                    NativeMethods.PostMessageW(hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero);
                });
                steps.Enqueue(() =>
                {
                    keyboard.SetModifiers();
                    AssertEqual($"{name}, {label}", worked(), true);
                });
            }

            void WaitFor(string name, string label, Func<bool> done)
            {
                int attempts = 0;
                steps.Enqueue(() =>
                {
                    waiting = !done();
                    AssertEqual($"{name}: {label}", waiting && ++attempts > 250, false);
                });
            }

            void AssertFinished(string name)
            {
                keyboard.SetModifiers();
                if (failure is not null)
                {
                    throw failure;
                }

                AssertEqual($"{name}: all keys were tested", steps.Count, 0);
            }
        }
        finally
        {
            Details()?.Dispose();
            NativeMethods.RemoveWindowSubclass(host, driver, 1);
            type.GetMethod("DisposeResources", Instance)!.Invoke(viewer, null);
            NativeMethods.DestroyWindow(host);
            GC.KeepAlive(driver);
        }

        FieldInfo Field(string name) => type.GetField(name, Instance)!;
        static IntPtr Handle(object window, string field) => (IntPtr)window.GetType().GetField(field, Instance)!.GetValue(window)!;
        static IntPtr FirstControl(IntPtr window) => NativeMethods.GetNextDlgTabItem(window, IntPtr.Zero, false);
        static bool IsSecondControlFocused(IntPtr window) =>
            NativeMethods.GetFocus() == NativeMethods.GetNextDlgTabItem(window, FirstControl(window), false) && NativeMethods.GetFocus() != FirstControl(window);
        RowDetailsWindow? Details() => (RowDetailsWindow?)Field("_rowDetails").GetValue(viewer);

        static List<IntPtr> ExportWindows() => AuxiliaryWindowRegistry.GetOpenWindowsSnapshot().Where(hwnd =>
        {
            var name = new char[64];
            return name.AsSpan(0, NativeMethods.GetClassNameW(hwnd, name, name.Length)).SequenceEqual("LogBladeExportOptionsWindow");
        }).ToList();

        static IntPtr LevelControl(object branch, string name)
        {
            object level = ((IList)branch.GetType().GetProperty("Levels")!.GetValue(branch)!)[0]!;
            return (IntPtr)level.GetType().GetField(name)!.GetValue(level)!;
        }
    }
}
