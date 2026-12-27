using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

internal static partial class Program
{
    private static void RunTableViewportTests(string tempRoot)
    {
        Run("table projection", RunTableProjection);
        Run("table navigation", RunTableNavigation);
        Run("table regex reuse", RunTableRegexReuse);
        Run("table export", () => RunTableExport(tempRoot));
        Run("stage preview keeps the records of the viewer", RunStagePreviewRecords);
        RunOnDedicatedThread("table viewport pane", RunTableViewportPane);
        RunOnDedicatedThread("table in the main window", () => RunTableInMainWindow(tempRoot));
    }

    private static DisplayParserRule TableRule(string columns, params DisplayParserStage[] previous) => new()
    {
        Name = "Table",
        Stages =
        [
            .. previous,
            new() { Mode = DisplayParserMode.Table, Rule = @"(?<Key>\d+)=(?<Value>.*?)\|", Template = columns }
        ]
    };

    private static TableProjectedViewport TableViewport(LogContentSource source, DisplayParserRule rule) =>
        new(new LogRecordSource(source, Encoding.UTF8, 0, rule), DisplayParserTable.Create(rule)!);

    private static void RunTableProjection()
    {
        string longText = new string('x', ProjectedViewport.VisibleSegmentChars * 2) + "|35=8|";
        DisplayParserRule rule = TableRule("55, 35", new DisplayParserStage
        {
            Mode = DisplayParserMode.RegexReplace, Rule = ";", Template = @"\r\n"
        });
        using TableProjectedViewport table = TableViewport(
            MemorySource("35=D|55=PETR4|\r\nConnected\r\n" + longText + "\r\n35=A|;55=x;y|\r\n"), rule);
        table.ReadFromPercentage(0d, 10);

        AssertEqual("table is a grid", table is IColumnViewportReader, true);
        AssertSequence("table headers", table.ColumnHeaders, "", "55", "35", "Text");
        AssertEqual("Text is the last column", table.TextColumnIndex, 3);
        AssertEqual("long and multiline records use one row each", table.CurrentRows.Count, 4);
        AssertSequence("table row", table.CurrentCells[0], "", "PETR4", "D", "35=D|55=PETR4|");
        AssertSequence("row without pairs", table.CurrentCells[1], "", "", "", "Connected");
        AssertSequence("long row is complete", table.CurrentCells[2], "", "", "8", longText);
        AssertSequence("multiline row is shown in one line", table.CurrentCells[3], "", "", "A", "35=A|  55=x  y|");
        AssertEqual("rows keep the original text", table.CurrentRows[3], "35=A|\r\n55=x\r\ny|");
        AssertEqual("the source has no columns", table.Source.ColumnHeaders.Count, 0);

        IReadOnlyList<ViewportSelectedRow> selected = table.ReadSelectedRows(selectAll: true, [], []);
        AssertEqual("copied rows have only the text", selected.All(row => row.Cells is null), true);
        AssertEqual("copied text", selected[0].Text, "35=D|55=PETR4|");

        AssertEqual("text selection finds the row", table.TryReadTextSelectionContext(table.CurrentTextSegmentKeys[3], out var context), true);
        AssertEqual("text selection covers the complete record", context.Segments.Single().Length, table.CurrentRows[3].Length);
        AssertEqual("cell and text positions match", table.CurrentCells[3][^1].Length, context.Text.Length);

        using ProjectedViewport worker = table.CloneForWorker();
        AssertEqual("worker is a table", worker is TableProjectedViewport, true);
        AssertSequence("worker headers", worker.ColumnHeaders, "", "55", "35", "Text");
        AssertEqual("worker keeps the Text column", worker.TextColumnIndex, 3);
        AssertSequence("worker cells", worker.CurrentCells[0], "", "PETR4", "D", "35=D|55=PETR4|");
    }

    private static void RunTableNavigation()
    {
        // Short records have one row in both viewers, so every move must land on the same rows.
        string content = string.Join("\r\n", Enumerable.Range(0, 400).Select(i => $"35=D|55=S{i}|" + new string('x', i * 7 % 90)));
        LogContentSource source = MemorySource(content);
        DisplayParserRule rule = TableRule("55");
        using TableProjectedViewport table = TableViewport(source, rule);
        using var plain = new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0, rule), wrapLongLines: true);
        var random = new Random(35);
        for (int step = 0; step < 3000; step++)
        {
            int visible = step % 10 == 0 ? random.Next(1, 40) : 20;
            int value = random.Next(0, 60);
            int kind = random.Next(0, 9);
            string moved = $"step {step}, move {kind}, value {value}, {visible} rows";
            int[] results = new ProjectedViewport[] { table, plain }.Select(reader =>
            {
                switch (kind)
                {
                    case 0: reader.ScrollByLines(value, visible); break;
                    case 1: reader.ScrollByLines(-value, visible); break;
                    case 2: reader.ReadFromPercentage(value * 100d / 59, visible); break;
                    case 3: reader.ReadFromOffset(value * content.Length / 60, visible); break;
                    case 4: reader.RefreshTail(visible); break;
                    case 5: reader.ReloadAfterFileChange(visible); break;
                    case 6: return MovePage(reader, value < 30 ? visible : -visible, visible);
                    case 7: return MoveRow(reader, value < 30 ? 1 : -1, visible);
                    default: reader.ScrollByLines(value < 30 ? 1 : -1, visible); break;
                }

                return 0;
            }).ToArray();

            AssertEqual(moved + ": selected row", results[0], results[1]);
            AssertEqual(moved + ": rows", table.CurrentRows.SequenceEqual(plain.CurrentRows), true);
            AssertEqual(moved + ": keys", table.CurrentRowSelectionKeys.SequenceEqual(plain.CurrentRowSelectionKeys), true);
            AssertEqual(moved + ": end", table.IsAtEnd, plain.IsAtEnd);
            AssertEqual(moved + ": scroll bar", table.ScrollPercentage, plain.ScrollPercentage);
            AssertEqual(moved + ": cells", table.CurrentCells.Count, table.CurrentRows.Count);
            if (table.CurrentRows.Count > 0)
            {
                AssertEqual(moved + ": first cell", table.CurrentCells[0][1],
                    DisplayParserTable.Create(rule)!.GetValues(table.CurrentRows[0])[0]);
            }
        }

        static int MovePage(ProjectedViewport reader, int delta, int visible) =>
            reader.MovePageSelection(reader.CurrentRowSelectionKeys.Count > 0 ? reader.CurrentRowSelectionKeys[0] : null, 0, delta, visible);

        static int MoveRow(ProjectedViewport reader, int direction, int visible) => reader.CurrentRowSelectionKeys.Count == 0
            ? 0
            : reader.MoveAdjacentRecordSelection(reader.CurrentRowSelectionKeys[0], 0, direction, visible);
    }

    private static void RunTableRegexReuse()
    {
        string content = string.Join("\r\n", Enumerable.Range(0, 100).Select(i => $"35={i}|"));
        using TableProjectedViewport table = TableViewport(MemorySource(content), TableRule("35"));
        table.ReadFromPercentage(0d, 10);
        ProjectedViewport current = table.CloneForWorker();
        AssertEqual("a worker keeps the cells already read", ReferenceEquals(current.CurrentCells[3], table.CurrentCells[3]), true);
        for (int i = 0; i < 80; i++)
        {
            ProjectedViewport next = current.CloneForWorker();
            current.Dispose();
            next.ScrollByLines(1, 10);
            current = next;
        }

        var cells = (System.Collections.IDictionary)typeof(TableProjectedViewport)
            .GetField("_cells", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(current)!;
        AssertEqual("cells of rows scrolled away are released", cells.Count <= 24, true);
        current.Dispose();
    }

    private static void RunTableExport(string tempRoot)
    {
        using TableProjectedViewport table = TableViewport(MemorySource("35=D|\r\nplain\r\n"), TableRule("35"));
        string path = Path.Combine(tempRoot, "table-export.txt");
        LogOutputExporter.SaveParsedLog(table.Source, path);
        AssertEqual("table exports only the text", File.ReadAllText(path), "35=D|\r\nplain");
    }

    private static void RunStagePreviewRecords()
    {
        DisplayParserStage lineBreak = new() { Mode = DisplayParserMode.RegexReplace, Rule = ";", Template = @"\r\n" };
        const string sample = "35=D|;55=PETR4|\r\n35=8|";
        AssertEqual("a line break from a previous stage keeps one table row",
            ParserStageEditorWindow.EvaluateStagePreview(sample, [lineBreak], TableRule("35, 55").Stages[0]),
            string.Join(Environment.NewLine, "35 | 55", "D | PETR4", "8 | "));

        DisplayParserStage wholeRecord = new() { Mode = DisplayParserMode.Regex, Rule = "(?s)^(.*)$", Template = "[$1]" };
        AssertEqual("another stage also receives the whole record",
            ParserStageEditorWindow.EvaluateStagePreview(sample, [lineBreak], wholeRecord),
            string.Join(Environment.NewLine, "[35=D|\r\n55=PETR4|]", "[35=8|]"));

        DisplayParserStage filter = new() { Mode = DisplayParserMode.Filter, Rule = "=" };
        AssertEqual("after a Filter each line is a result",
            ParserStageEditorWindow.EvaluateStagePreview(sample, [lineBreak, filter], wholeRecord),
            string.Join(Environment.NewLine, "[35=D|]", "[55=PETR4|]", "[35=8|]"));
    }

    private static void RunTableViewportPane()
    {
        const int LineHeight = 16;
        const int CharWidth = 8;
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 1700, 300, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        AssertEqual("table host created", host != IntPtr.Zero, true);
        try
        {
            List<string> copied = [];
            using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, CharWidth,
                clipboardWriter: (text, _) =>
                {
                    copied.Add(text);
                    return true;
                }, getClipboardSequence: static () => 0);
            pane.Create(host, instance);
            pane.SetBounds(new NativeMethods.RECT { right = 1650, bottom = 200 }, visible: true);
            DisplayParserRule rule = TableRule("35, 55");
            string[] lines = [.. Enumerable.Range(0, 60).Select(i => $"35=D|55=PETR{i}|")];
            TableProjectedViewport reader = TableViewport(MemorySource(string.Join("\r\n", lines)), rule);
            int plainLines = pane.VisibleDataLineCount;
            int visible = pane.GetVisibleDataLineCount(reader);
            AssertEqual("the header uses one line", visible, plainLines - 1);
            reader.ReadFromPercentage(0d, visible);
            pane.SetReader(reader, visible);
            AssertEqual("the first page needs no second read", ReferenceEquals(pane.Reader, reader), true);
            NativeMethods.UpdateWindow(pane.Hwnd);

            int[] widths = (int[])Call("CalculateColumnWidths", reader)!;
            AssertEqual("the empty first column is narrow", widths[0] <= 3, true);
            AssertEqual("Text is wider than the parser columns", widths[3] > widths[1] && widths[1] == widths[2], true);
            int symbol = (widths[0] + widths[1]) * CharWidth;
            int text = symbol + (widths[2] * CharWidth);

            WithModifiers(control: false, alt: false, shift: false, () =>
            {
                Click(symbol + 20, row: 2);
                AssertEqual("a click on any column selects the row", SelectedText(), lines[2]);
                Click(2, row: 1);
                AssertEqual("a click on the empty column selects the row", SelectedText(), lines[1]);
                Click(symbol + 20, row: -1);
                AssertEqual("a click on the header selects nothing", pane.HasSelection, false);

                Press(NativeMethods.VK_DOWN);
                Press(NativeMethods.VK_DOWN);
                AssertEqual("arrows move between rows", SelectedText(), lines[1]);
                Press(NativeMethods.VK_NEXT);
                AssertEqual("PgDn moves by the rows below the header", SelectedText(), lines[1 + visible]);
                Press(NativeMethods.VK_END);
                Press(NativeMethods.VK_HOME);
                AssertEqual("Home and End keep the row", SelectedText(), lines[1 + visible]);
            });

            WithModifiers(control: true, alt: false, shift: false, () => Press(NativeMethods.VK_C));
            AssertEqual("Ctrl+C copies the text", copied[^1], lines[1 + visible]);
            WithModifiers(control: true, alt: false, shift: true, () => Press(NativeMethods.VK_C));
            AssertEqual("Ctrl+Shift+C of a row adds no header", copied[^1], lines[1 + visible]);
            WithModifiers(control: true, alt: false, shift: false, () =>
            {
                Press(NativeMethods.VK_A);
                Press(NativeMethods.VK_C);
            });
            AssertEqual("Ctrl+A copies every line without columns", copied[^1], string.Join("\r\n", lines));

            WithModifiers(control: false, alt: false, shift: false, () => DoubleClick(symbol + 12, row: 0));
            string value = ((IColumnViewportReader)pane.Reader!).CurrentCells[0][2];
            AssertEqual("double click selects a value", Selected(headers: false), value);
            AssertEqual("the copied value can include its column", Selected(headers: true), "55\r\n" + value);
            WithModifiers(control: false, alt: false, shift: false, () => DoubleClick(text + 8, row: 0));
            AssertEqual("double click selects a word of the text", Selected(headers: false), "35");
            AssertEqual("the copied text can include its column", Selected(headers: true), "Text\r\n35");
            WithModifiers(control: false, alt: false, shift: false, () =>
            {
                Click(text + 4, row: 0);
                Drag(text + 4, text + 4 + (4 * CharWidth), row: 0);
            });
            AssertEqual("dragging selects part of the text", Selected(headers: false), "35=D");
            NativeMethods.InvalidateRect(pane.Hwnd, IntPtr.Zero, false);
            NativeMethods.UpdateWindow(pane.Hwnd);

            DisplayParserRule other = TableRule("55, 35");
            TableProjectedViewport otherReader = TableViewport(MemorySource(string.Join("\r\n", lines)), other);
            otherReader.ReadFromPercentage(0d, visible);
            pane.SetReader(otherReader, visible, preserveSelection: true);
            AssertEqual("text selected in a column is cleared with the columns", pane.HasSelection, false);

            object? Call(string name, params object?[] arguments) => typeof(ViewportPaneWindow)
                .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pane, arguments);

            IntPtr Point(int x, int row) => new((((row + 1) * LineHeight + 4) << 16) | x);

            void Click(int x, int row)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, Point(x, row));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, Point(x, row));
            }

            void DoubleClick(int x, int row)
            {
                Click(x, row);
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDBLCLK, IntPtr.Zero, Point(x, row));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, Point(x, row));
            }

            void Drag(int from, int to, int row)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, Point(from, row));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_MOUSEMOVE, new IntPtr(1), Point(to, row));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, Point(to, row));
            }

            void Press(int key)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero);
                WaitForTablePane(pane);
            }

            string SelectedText()
            {
                AssertEqual("one row is selected", pane.TryGetSelectedRowKeys(out var keys) && keys.Count == 1, true);
                return ((ISelectableViewportReader)pane.Reader!).ReadSelectedRows(false, [new(keys[0], keys[0])], [])[0].Text;
            }

            string Selected(bool headers) => pane.TryGetTextSelectionForClipboard(headers, out string selected) ? selected : "";
        }
        finally
        {
            NativeMethods.DestroyWindow(host);
        }
    }

    private static void RunTableInMainWindow(string tempRoot)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        Type type = typeof(ViewerWindow);
        string rulesPath = Path.Combine(tempRoot, "table-viewer-rules.json");
        string[] lines = [.. Enumerable.Range(0, 200).Select(i => $"35=D|55=S{i}|")];
        string log = WriteLog(tempRoot, "table-viewer.log", string.Join("\r\n", lines));
        DisplayParserRule rule = TableRule("55, 35");
        rule.FileNameRegex = @"table-viewer\.log";
        DisplayParserRuleStore.Save(rulesPath, [rule]);
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 1700, 400, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("table viewer host created", host != IntPtr.Zero, true);
        IntPtr combo = NativeMethods.CreateWindowExW(0, "COMBOBOX", "", NativeMethods.WS_CHILD | NativeMethods.CBS_DROPDOWNLIST,
            0, 0, 200, 200, host, IntPtr.Zero, module, IntPtr.Zero);
        using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8);
        pane.Create(host, module);
        pane.SetBounds(new NativeMethods.RECT { right = 1650, bottom = 200 }, visible: true);
        var viewer = new ViewerWindow(LogContentSource.FromFile(log), ThemeSettingsStore.DefaultThemeName, parserRulesPath: rulesPath);
        SetField("_hwnd", host);
        SetField("_parserCombo", combo);
        SetField("_mainPane", pane);
        try
        {
            type.GetMethod("LoadInitialParser", instance)!.Invoke(viewer, null);
            Open();
            AssertSequence("the file opens as a table", Cells(0), "", "S0", "D", lines[0]);
            AssertEqual("the page fits below the header", pane.Reader!.CurrentRows.Count, pane.VisibleDataLineCount);

            long offset = Encoding.UTF8.GetByteCount(string.Join("\r\n", lines[..50]) + "\r\n");
            pane.SynchronizeToSourceOffset(offset, long.MaxValue);
            WaitForTablePane(pane);
            AssertSequence("a Filter result opens its table row", Cells(0), "", "S50", "D", lines[50]);
            SetWidths([0, 25, 0, 60]);
            SavedViewportState saved = pane.CaptureSessionView()!;
            AssertEqual("session saves the reading position", saved.SourceOffset, offset);
            AssertEqual("session does not save a result row", saved.TopResult, null);

            SetField("_startupFileSession", new SavedFileSession { Version = SavedFileSession.CurrentVersion, MainView = saved });
            Open();
            AssertSequence("session restores the reading position", Cells(0), "", "S50", "D", lines[50]);
            AssertEqual("session restores the column widths", Widths()!.SequenceEqual([0, 25, 0, 60]), true);

            SetField("_parserPreviewActive", true);
            Reload(null);
            AssertEqual("without the parser the viewer shows only text", pane.Reader is IColumnViewportReader, false);
            AssertEqual("removing the parser keeps the position", pane.Reader!.TopOffset, offset);
            AssertEqual("text uses the line of the header", pane.Reader.CurrentRows.Count, pane.VisibleLineCount);
            AssertEqual("text view saves its position", pane.CaptureSessionView()!.SourceOffset, offset);
            Reload(TableRule("35"));
            AssertSequence("another table replaces the text", Cells(0), "", "D", lines[50]);
            AssertEqual("new columns start with their default widths", Widths(), null);
            SetField("_parserPreviewActive", false);
            SetField("_previewParserRule", null);

            ColumnListStore lists = ColumnListStore.ForRules(rulesPath);
            ColumnList list = ColumnList.Create("FIX") with { Definitions = "35=MsgType\r\n  D=New Order Single\r\n55=Symbol" };
            lists.Save([list]);
            rule.Stages[0].ColumnListId = list.Id;
            DisplayParserRuleStore.Save(rulesPath, [rule]);
            type.GetMethod("LoadInitialParser", instance)!.Invoke(viewer, null);
            Open();
            AssertSequence("the file opens with column names", Headers(), "", "Symbol", "MsgType", "Text");
            AssertSequence("the file opens with value meanings", Cells(0), "", "S0", "New Order Single", lines[0]);

            lists.Save([list with { Definitions = "35=Type" }]);
            type.GetMethod("ReloadParserRulesForDropdown", instance)!.Invoke(viewer, null);
            WaitForTablePane(pane);
            AssertSequence("a list changed in another window is applied", Headers(), "", "55", "Type", "Text");
            lists.Save([]);
            type.GetMethod("ReloadParserRulesForDropdown", instance)!.Invoke(viewer, null);
            WaitForTablePane(pane);
            AssertSequence("a deleted list shows the keys", Headers(), "", "55", "35", "Text");
            AssertSequence("a deleted list shows the values", Cells(0), "", "S0", "D", lines[0]);
            SetField("_parserPreviewActive", true);

            // The rules file is not validated when it is read. A bad Table must not block the log.
            foreach ((string name, string pattern, string columns) in new[]
            {
                ("invalid pattern", "(", "35"),
                ("unsupported pattern", @"(?<Key>\d+)=(?<Value>.*?)(?=\|)", "35"),
                ("missing Key", @"(\d+)=(?<Value>.*?)\|", "35"),
                ("missing Value", @"(?<Key>\d+)=(.*?)\|", "35"),
                ("no columns", @"(?<Key>\d+)=(?<Value>.*?)\|", " , "),
                ("repeated column", @"(?<Key>\d+)=(?<Value>.*?)\|", "35, 35")
            })
            {
                DisplayParserRule invalid = TableRule(columns, new DisplayParserStage
                {
                    Mode = DisplayParserMode.RegexReplace, Rule = "S", Template = "T"
                });
                invalid.Stages[^1].Rule = pattern;
                SetField("_previewParserRule", invalid);
                Open();
                AssertEqual(name + " opens without columns", pane.Reader is IColumnViewportReader, false);
                AssertEqual(name + " keeps the previous stages", pane.Reader!.CurrentRows[0], "35=D|55=T0|");
            }

            // The window does not show the Filters of an invalid parser, so a search must not use them.
            DisplayParserStage replace = new() { Mode = DisplayParserMode.RegexReplace, Rule = "S", Template = "T" };
            DisplayParserStage fixedFilter = new() { Mode = DisplayParserMode.Filter, Rule = "T7|" };
            DisplayParserRule tableThenFilter = TableRule("35", replace);
            tableThenFilter.Stages.Add(fixedFilter);
            DisplayParserRule badStageThenFilter = new()
            {
                Name = "Invalid",
                Stages = [replace, new() { Mode = DisplayParserMode.Regex, Rule = "(" }, fixedFilter]
            };
            DisplayParserRule valid = new() { Name = "Valid", Stages = [replace, fixedFilter] };
            foreach ((string name, DisplayParserRule parser, string[] queries, string expected) in new[]
            {
                ("Filter after a Table", tableThenFilter, new[] { "T5|" }, "35=D|55=T5|"),
                ("Filter before a Table", TableRule("35", replace, fixedFilter), ["T5|"], "35=D|55=T5|"),
                ("Filter after an invalid Regex", badStageThenFilter, ["T5|"], "35=D|55=T5|"),
                ("valid Filter", valid, ["T7|", "35"], "35=D|55=T7|")
            })
            {
                SetField("_previewParserRule", parser);
                AssertSequence(name + " finds the text that was searched", Search(queries), expected);
            }

            // Each key typed in a Filter asks for the rule once per pane, so it must not compile the Regex again.
            DisplayParserStage large = new()
            {
                Mode = DisplayParserMode.RegexReplace, Template = "$0",
                Rule = string.Join("|", Enumerable.Range(0, 100).Select(i => $"message type {i} [a-z]+"))
            };
            MethodInfo searchRule = type.GetMethod("GetEffectiveSearchParserRule", instance)!;
            foreach ((string name, DisplayParserRule parser) in new[]
            {
                ("valid", TableRule("35", large)), ("invalid", TableRule("35", large, fixedFilter))
            })
            {
                SetField("_previewParserRule", parser);
                searchRule.Invoke(viewer, null);
                long before = GC.GetAllocatedBytesForCurrentThread();
                searchRule.Invoke(viewer, null);
                long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                AssertEqual($"typing does not validate a parser that is {name} again ({allocated} bytes)", allocated < 64 * 1024, true);
            }
        }
        finally
        {
            type.GetMethod("StopFileWatcher", instance)!.Invoke(viewer, null);
            pane.Dispose();
            NativeMethods.DestroyWindow(host);
        }

        void Open()
        {
            type.GetMethod("BeginBackgroundOpen", instance)!.Invoke(viewer, [default(OpenNavigation)]);
            const uint complete = NativeMethods.WM_APP_OPEN_COMPLETE;
            NativeMethods.MSG message = default;
            AssertEqual("table file open completed", SpinWait.SpinUntil(
                () => PeekMessageW(out message, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
            var result = (OpenWorkerResult)GCHandle.FromIntPtr(message.lParam).Target!;
            AssertEqual("table file opened: " + result.Message, result.Success, true);
            type.GetMethod("OnOpenComplete", instance)!.Invoke(viewer, [message.lParam]);
            WaitForTablePane(pane);
        }

        string[] Search(string[] queries)
        {
            type.GetProperty("_activeSearchLevelCount", instance)!.SetValue(viewer, 0);
            SearchOptions[] options = [.. queries.Select(query => new SearchOptions(query, UseRegex: false, IgnoreCase: false))];
            type.GetMethod("DispatchSearch", instance)!.Invoke(viewer, [1L, options]);
            const uint complete = NativeMethods.WM_APP_SEARCH_COMPLETE;
            string[] rows = [];
            for (bool final = false; !final;)
            {
                NativeMethods.MSG message = default;
                AssertEqual("search completed", SpinWait.SpinUntil(
                    () => PeekMessageW(out message, host, complete, complete, 1), TimeSpan.FromSeconds(5)), true);
                GCHandle handle = GCHandle.FromIntPtr(message.lParam);
                var result = (SearchWorkerResult)handle.Target!;
                handle.Free();
                AssertEqual("search succeeded: " + result.Message, result.Success, true);
                final = result.IsFinal;
                if (final)
                {
                    FilteredLogRecordSource last = result.Readers![^1]!;
                    last.ReadFromPercentage(0d, 10);
                    rows = [.. last.CurrentDisplayTexts];
                }

                foreach (FilteredLogRecordSource? reader in result.Readers ?? [])
                {
                    reader?.Dispose();
                }
            }

            return rows;
        }

        void Reload(DisplayParserRule? next)
        {
            SetField("_previewParserRule", next);
            AssertEqual("parser applied", type.GetMethod("ReloadMainReaderWithSelectedParser", instance)!.Invoke(viewer, null), true);
            WaitForTablePane(pane);
        }

        IReadOnlyList<string> Headers() => ((IColumnViewportReader)pane.Reader!).ColumnHeaders;
        IReadOnlyList<string> Cells(int row) => ((IColumnViewportReader)pane.Reader!).CurrentCells[row];
        void SetField(string name, object? value) => type.GetField(name, instance)!.SetValue(viewer, value);
        FieldInfo WidthsField() => typeof(ViewportPaneWindow).GetField("_manualColumnWidths", instance)!;
        int[]? Widths() => (int[]?)WidthsField().GetValue(pane);
        void SetWidths(int[] widths) => WidthsField().SetValue(pane, widths);
    }

    private static void WaitForTablePane(ViewportPaneWindow pane)
    {
        PropertyInfo running = typeof(ViewportPaneWindow).GetProperty("ViewportWorkerRunning", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Stopwatch timeout = Stopwatch.StartNew();
        while ((bool)running.GetValue(pane)! && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (PeekMessageW(out NativeMethods.MSG message, pane.Hwnd,
                NativeMethods.WM_APP_VIEWPORT_COMPLETE, NativeMethods.WM_APP_VIEWPORT_COMPLETE, removeMessage: 1))
            {
                NativeMethods.DispatchMessageW(ref message);
            }
            else
            {
                Thread.Sleep(1);
            }
        }

        AssertEqual("table pane finished reading", (bool)running.GetValue(pane)!, false);
    }
}
