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
        RunOnDedicatedThread("grid selection clearing", RunGridSelectionClearing);
        Run("table copy memory", RunTableCopyMemory);
        Run("table export", () => RunTableExport(tempRoot));
        Run("stage preview keeps the records of the viewer", RunStagePreviewRecords);
        RunOnDedicatedThread("table viewport pane", RunTableViewportPane);
        RunOnDedicatedThread("table in the main window", () => RunTableInMainWindow(tempRoot));
        RunOnDedicatedThread("row details", () => RunRowDetails(tempRoot));
        RunOnDedicatedThread("row details text", RunRowDetailsText);
        RunOnDedicatedThread("row details columns", RunRowDetailsColumns);
        RunOnDedicatedThread("row details visible width", RunRowDetailsVisibleWidth);
        RunOnDedicatedThread("row details scroll", RunRowDetailsScroll);
        RunOnDedicatedThread("row details one key", RunRowDetailsOneKey);
        RunOnDedicatedThread("row details bars", RunRowDetailsBars);
        RunOnDedicatedThread("row details divider", RunRowDetailsDivider);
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
        AssertSequence("copied cells", selected[0].Cells!, "PETR4", "D", "35=D|55=PETR4|");
        AssertSequence("copied Text keeps its line breaks", selected[3].Cells!, "", "A", "35=A|\r\n55=x\r\ny|");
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

    private static void RunTableCopyMemory()
    {
        const int Rows = 1000;
        LogContentSource source = MemorySource(string.Join("\r\n", Enumerable.Range(0, Rows).Select(i => $"35=D{i}|55=PETR{i}|38={i}|")));
        AssertSequence("only the requested columns are copied", Read("35, 55, 38", [2, 3], out _)[7].Cells!, "PETR7", "7");
        AssertSequence("a value can be copied with Text", Read("35, 55, 38", [1, 4], out _)[7].Cells!, "D7", "35=D7|55=PETR7|38=7|");
        AssertSequence("Text can be copied alone", Read("35, 55, 38", [4], out long onlyText)[7].Cells!, "35=D7|55=PETR7|38=7|");
        Read("35", [1], out long oneColumn);
        Read(string.Join(",", Enumerable.Range(1, 256)), [35], out long manyColumns);
        AssertEqual($"columns that are not copied use no memory ({oneColumn}, {manyColumns} bytes)", manyColumns < oneColumn + (oneColumn / 4), true);
        AssertEqual($"copying only Text does not run the Regex ({onlyText}, {oneColumn} bytes)", onlyText < oneColumn / 2, true);

        IReadOnlyList<ViewportSelectedRow> Read(string columns, int[] selected, out long allocated)
        {
            using TableProjectedViewport table = TableViewport(source, TableRule(columns));
            table.ReadFromPercentage(0d, 10);
            table.ReadSelectedRows(true, [], [], selected);
            long before = GC.GetAllocatedBytesForCurrentThread();
            IReadOnlyList<ViewportSelectedRow> rows = table.ReadSelectedRows(true, [], [], selected);
            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            AssertEqual("every row is read", rows.Count, Rows);
            return rows;
        }
    }

    // The table and the results share this selection.
    private static void RunGridSelectionClearing()
    {
        const int LineHeight = 16;
        const int CharWidth = 8;
        string[] lines = [.. Enumerable.Range(0, 5).Select(i => $"35=TYPE{i}|55=PETR{i}|")];
        string content = string.Join("\r\n", lines);
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 1700, 300, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("grid host created", host != IntPtr.Zero, true);
        try
        {
            foreach (bool results in new[] { false, true })
            {
                string name = results ? "results: " : "table: ";
                string copied = "";
                LogContentSource source = MemorySource(content);
                var edits = new MemoryDocumentEdits(source, () => { }, () => null, (_, _) => { });
                using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, CharWidth,
                    onRowActivated: results ? (_, _, _) => { } : null,
                    reserveMemoryEdit: (kind, origin) => edits.Reserve(kind, origin),
                    clipboardWriter: (text, _) =>
                    {
                        copied = text;
                        return true;
                    }, getClipboardSequence: static () => 0);
                pane.Create(host, module);
                pane.SetBounds(new NativeMethods.RECT { right = 1650, bottom = 200 }, visible: true);
                ProjectedViewport reader = results
                    ? new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(source, Encoding.UTF8, 0,
                        new SearchOptions(@"35=(?<type>\w+)\|55=(?<symbol>\w+)", UseRegex: true, IgnoreCase: false)))
                    : TableViewport(source, TableRule("35, 55"));
                int visible = pane.GetVisibleDataLineCount(reader);
                reader.ReadFromPercentage(0d, visible);
                pane.SetReader(reader, visible);
                int[] widths = (int[])typeof(ViewportPaneWindow).GetMethod("CalculateColumnWidths", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(pane, [reader])!;
                int first = (widths[0] * CharWidth) + 12;
                int second = first + (widths[1] * CharWidth);

                Click(first, row: -1);
                Click(second, row: -1, control: true);
                Click(first, row: -1, control: true);
                AssertEqual(name + "another selected column keeps the rows", SelectedRows(), lines.Length);
                Click(second, row: -1, control: true);
                AssertCleared("unselecting the last column");

                Click(first, row: 1);
                Click(first, row: 1, control: true);
                AssertCleared("unselecting the last cell");

                Click(first, row: -1);
                Drag(first, second, control: true);
                AssertCleared("dragging over the last column to unselect it");

                Click(first, row: 1);
                Send(NativeMethods.WM_LBUTTONDBLCLK, first, 1);
                Send(NativeMethods.WM_LBUTTONUP, first, 1);
                AssertEqual(name + "double click selects a word", pane.TryGetTextSelectionForClipboard(false, out string word) && word.Length > 0, true);
                Press(NativeMethods.VK_A, control: true);
                Press(NativeMethods.VK_C, control: true);
                AssertEqual(name + "Ctrl+A after a double click copies every row", copied.Split("\r\n").Length, lines.Length);

                void AssertCleared(string action)
                {
                    AssertEqual(name + action + " leaves no row to delete", SelectedRows(), 0);
                    Press(NativeMethods.VK_DELETE);
                    edits.Drain();
                    AssertBytes(name + action + " deletes nothing", edits.Source, content);
                }

                int SelectedRows() => pane.TryGetSelectedRowKeys(out var keys) ? keys.Count : 0;

                void Send(uint message, int x, int row) => NativeMethods.SendMessageW(
                    pane.Hwnd, message, IntPtr.Zero, new IntPtr((((row + 1) * LineHeight + 4) << 16) | x));

                void Click(int x, int row, bool control = false) => WithModifiers(control, alt: false, shift: false, () =>
                {
                    Send(NativeMethods.WM_LBUTTONDOWN, x, row);
                    Send(NativeMethods.WM_LBUTTONUP, x, row);
                });

                void Drag(int from, int to, bool control) => WithModifiers(control, alt: false, shift: false, () =>
                {
                    Send(NativeMethods.WM_LBUTTONDOWN, from, -1);
                    Send(NativeMethods.WM_MOUSEMOVE, to, -1);
                    Send(NativeMethods.WM_LBUTTONUP, to, -1);
                });

                void Press(int key, bool control = false) => WithModifiers(control, alt: false, shift: false, () =>
                {
                    NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero);
                    WaitForTablePane(pane);
                });
            }
        }
        finally
        {
            NativeMethods.DestroyWindow(host);
        }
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
            string[] lines = [.. Enumerable.Range(0, 60).Select(i => $"35=D{i}|55=PETR{i}|")];
            LogContentSource source = MemorySource(string.Join("\r\n", lines));
            var edits = new MemoryDocumentEdits(source, () => { }, () => null, (_, _) => { });
            using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, CharWidth,
                reserveMemoryEdit: (kind, origin) => edits.Reserve(kind, origin),
                clipboardWriter: (text, _) =>
                {
                    copied.Add(text);
                    return true;
                }, getClipboardSequence: static () => 0);
            pane.Create(host, instance);
            pane.SetBounds(new NativeMethods.RECT { right = 1650, bottom = 200 }, visible: true);
            DisplayParserRule rule = TableRule("35, 55");
            TableProjectedViewport reader = TableViewport(source, rule);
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

            string row1 = "D1\tPETR1\t" + lines[1];
            string allRows = string.Join("\r\n", lines.Select((line, i) => $"D{i}\tPETR{i}\t{line}"));
            Mouse(() => Click(symbol + 20, row: 2));
            AssertEqual("a click selects one cell", Copy(), "PETR2");
            AssertEqual("a copied cell can include its column", Copy(headers: true), "55\r\nPETR2");
            AssertEqual("a selected cell gives its row to Delete", SelectedOffsets().Single(), Offset(2));
            Mouse(() => Click(2, row: 1));
            AssertEqual("a click on the empty column selects the whole row", Copy(), row1);
            AssertEqual("a copied row can include every column", Copy(headers: true), "35\t55\tText\r\n" + row1);
            Mouse(() => Click(symbol + 20, row: -1));
            AssertEqual("a click on a header selects the column", Copy(),
                string.Join("\r\n", Enumerable.Range(0, 60).Select(i => $"PETR{i}")));
            Mouse(() => Click(text + 20, row: -1));
            AssertEqual("the Text column copies the original log", Copy(), string.Join("\r\n", lines));
            Mouse(() => Click(2, row: -1));
            AssertEqual("a click on the corner selects everything", Copy(), allRows);

            Mouse(() => DragTo(symbol - 20, row: 1, symbol + 20, toRow: 3));
            AssertEqual("dragging selects a range of cells", Copy(), "D1\tPETR1\r\nD2\tPETR2\r\nD3\tPETR3");
            Mouse(() => Click(symbol + 20, row: 0));
            Mouse(() => Click(text + 20, row: 1), shift: true);
            AssertEqual("Shift+click extends the cells", Copy(), $"PETR0\t{lines[0]}\r\nPETR1\t{lines[1]}");
            Mouse(() => Click(symbol - 20, row: 0));
            Mouse(() => Click(symbol + 20, row: 2), control: true);
            AssertEqual("Ctrl+click adds rows and columns", Copy(), "D0\tPETR0\r\nD2\tPETR2");

            Mouse(() => Click(symbol + 20, row: 0));
            AssertKey(NativeMethods.VK_RIGHT, lines[0]);
            AssertKey(NativeMethods.VK_LEFT, "PETR0");
            AssertKey(NativeMethods.VK_HOME, "D0");
            AssertKey(NativeMethods.VK_DOWN, "D1");
            AssertKey(NativeMethods.VK_END, lines[1]);
            AssertKey(NativeMethods.VK_LEFT, "D1", control: true);
            AssertKey(NativeMethods.VK_RIGHT, lines[1], control: true);
            AssertKey(NativeMethods.VK_LEFT, "PETR1");
            AssertKey(NativeMethods.VK_NEXT, "PETR" + (1 + visible));
            AssertKey(NativeMethods.VK_PRIOR, "PETR1");
            AssertKey(NativeMethods.VK_DOWN, "PETR59", control: true);
            AssertKey(NativeMethods.VK_UP, "PETR0", control: true);
            AssertKey(NativeMethods.VK_RIGHT, "PETR0", alt: true);
            AssertKey(NativeMethods.VK_LEFT, "D0\tPETR0", shift: true);
            AssertKey(NativeMethods.VK_DOWN, "D0\tPETR0\r\nD1\tPETR1", shift: true);
            AssertKey(NativeMethods.VK_END, $"PETR0\t{lines[0]}\r\nPETR1\t{lines[1]}", shift: true);
            AssertKey(NativeMethods.VK_A, allRows, control: true);

            // The selected cell stays outside the screen while the log scrolls. A key starts from it, not from the screen.
            foreach (bool below in new[] { false, true })
            {
                int start = below ? 57 : 2;
                foreach ((int key, bool control, bool shift, int row, string expected) in new[]
                {
                    (NativeMethods.VK_LEFT, false, false, start, $"D{start}"),
                    (NativeMethods.VK_RIGHT, false, false, start, lines[start]),
                    (NativeMethods.VK_UP, false, false, start - 1, $"PETR{start - 1}"),
                    (NativeMethods.VK_DOWN, false, false, start + 1, $"PETR{start + 1}"),
                    (NativeMethods.VK_HOME, false, false, start, $"D{start}"),
                    (NativeMethods.VK_END, false, false, start, lines[start]),
                    (NativeMethods.VK_LEFT, true, false, start, $"D{start}"),
                    (NativeMethods.VK_LEFT, false, true, start, $"D{start}\tPETR{start}"),
                    (NativeMethods.VK_RIGHT, false, true, start, $"PETR{start}\t{lines[start]}"),
                    (NativeMethods.VK_UP, false, true, start - 1, $"PETR{start - 1}\r\nPETR{start}"),
                    (NativeMethods.VK_DOWN, false, true, start + 1, $"PETR{start}\r\nPETR{start + 1}"),
                    (NativeMethods.VK_HOME, false, true, start, $"D{start}\tPETR{start}"),
                    (NativeMethods.VK_END, false, true, start, $"PETR{start}\t{lines[start]}")
                })
                {
                    Keys(below ? NativeMethods.VK_END : NativeMethods.VK_HOME, control: true);
                    Mouse(() => Click(symbol + 20, row: 2));
                    int current = below ? 60 - visible + 2 : 2;
                    for (; current < start; current++)
                    {
                        Keys(NativeMethods.VK_DOWN);
                    }

                    AssertEqual("the starting cell is selected", Copy(), $"PETR{start}");
                    Keys(below ? NativeMethods.VK_HOME : NativeMethods.VK_END, control: true, alt: true);
                    AssertEqual("the selected row is outside the screen", pane.Reader!.CurrentRows.Contains(lines[start]), false);
                    AssertKey(key, expected, control, shift);
                    AssertEqual("the row returns at the nearest edge",
                        pane.Reader!.CurrentRows[below ? visible - 1 : 0], lines[row]);
                }
            }

            Mouse(() => Click(symbol + 20, row: 1));
            string deleted = Copy()["PETR".Length..];
            Keys(NativeMethods.VK_DELETE);
            edits.Drain();
            AssertBytes("Delete removes the row of the selected cell", edits.Source,
                string.Join("\r\n", lines.Where(line => line != $"35=D{deleted}|55=PETR{deleted}|")));

            // A record with a line break uses one row when several columns are copied.
            DisplayParserStage lineBreak = new() { Mode = DisplayParserMode.RegexReplace, Rule = ";", Template = @"\r\n" };
            SetTable(MemorySource("35=D|;55=x|\r\nplain\r\n35=8|99=y|"), TableRule("35, 99, 55", lineBreak));
            Keys(NativeMethods.VK_A, control: true);
            AssertEqual("records with line breaks use one copied row", Copy(headers: true),
                "35\t99\t55\tText\r\nD\t\tx\t35=D|  55=x|\r\n\t\t\tplain\r\n8\ty\t\t35=8|99=y|");
            Mouse(() => Click(2, row: 1));
            AssertEqual("empty cells are not copied", Copy(headers: true), "Text\r\nplain");
            Mouse(() => Click(2, row: 0));
            AssertEqual("an empty column is not copied", Copy(), "D\tx\t35=D|  55=x|");
            Keys(NativeMethods.VK_END);
            AssertEqual("only Text keeps its line breaks", Copy(), "35=D|\r\n55=x|");

            // A wide column shows its other edge before the selection moves, also when its row is outside the screen.
            string[] wide = [.. lines.Select(line => line + new string('x', ProjectedViewport.VisibleSegmentChars * 2))];
            SetTable(MemorySource(string.Join("\r\n", wide)), rule);
            pane.RestoreSessionPresentation(new SavedViewportState { ColumnHeaders = ["", "35", "55", "Text"], ColumnWidths = [0, 0, 0, 400] });
            Mouse(() => Click(text + 20, row: 2));
            Keys(NativeMethods.VK_RIGHT);
            int right = pane.CaptureSessionView()!.HorizontalOffset;
            AssertEqual("Right shows the end of a wide column", right > 0, true);
            Keys(NativeMethods.VK_END, control: true, alt: true);
            AssertKey(NativeMethods.VK_LEFT, wide[2]);
            AssertEqual("Left shows the start of the wide column", pane.CaptureSessionView()!.HorizontalOffset < right, true);
            AssertEqual("the row of the wide column returns", pane.Reader!.CurrentRows[0], wide[2]);
            AssertKey(NativeMethods.VK_LEFT, "PETR2");

            // A new parser keeps the rows. The columns are kept only when they are the same.
            SetTable(source, rule);
            Mouse(() => Click(symbol + 20, row: 2));
            SetTable(source, TableRule("35, 55"), preserveSelection: true);
            AssertEqual("the same columns keep the cell", Copy(), "PETR2");
            SetTable(source, TableRule("55"), preserveSelection: true);
            AssertEqual("other columns select the whole row", Copy(), "PETR2\t" + lines[2]);
            AssertKey(NativeMethods.VK_DOWN, "PETR3");
            var plain = new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
            plain.ReadFromPercentage(0d, plainLines);
            pane.SetReader(plain, plainLines, preserveSelection: true);
            AssertEqual("without a table the row stays selected", Copy(headers: true), lines[3]);
            Keys(NativeMethods.VK_DOWN);
            AssertEqual("arrows continue from the row", Copy(), lines[4]);
            SetTable(source, rule, preserveSelection: true);
            AssertEqual("a table selects every column of the row", Copy(), "D4\tPETR4\t" + lines[4]);
            AssertKey(NativeMethods.VK_DOWN, "D5");
            pane.SetReader(reader = TableViewport(source, rule), visible);
            reader.ReadFromPercentage(0d, visible);
            SetTable(source, TableRule("55"), preserveSelection: true);
            AssertEqual("a new table selects nothing by itself", pane.HasSelection, false);
            SetTable(source, rule);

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
            SetTable(source, other, preserveSelection: true);
            AssertEqual("text selected in a column is cleared with the columns", pane.HasSelection, false);

            void SetTable(LogContentSource content, DisplayParserRule parser, bool preserveSelection = false)
            {
                TableProjectedViewport next = TableViewport(content, parser);
                next.ReadFromPercentage(0d, visible);
                pane.SetReader(next, visible, preserveSelection: preserveSelection);
                WaitForTablePane(pane);
            }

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

            void DragTo(int x, int row, int toX, int toRow)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, Point(x, row));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_MOUSEMOVE, new IntPtr(1), Point(toX, toRow));
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, Point(toX, toRow));
            }

            void Mouse(Action action, bool control = false, bool shift = false) => WithModifiers(control, alt: false, shift, action);
            void Keys(int key, bool control = false, bool alt = false, bool shift = false) =>
                WithModifiers(control, alt, shift, () => Press(key));

            void AssertKey(int key, string expected, bool control = false, bool shift = false, bool alt = false)
            {
                Keys(key, control, alt, shift);
                AssertEqual($"cell selection after key {key:X2}, Ctrl={control}, Shift={shift}, Alt={alt}", Copy(), expected);
            }

            string Copy(bool headers = false)
            {
                copied.Clear();
                Keys(NativeMethods.VK_C, control: true, shift: headers);
                return copied.SingleOrDefault() ?? "";
            }

            long Offset(int row) => lines.Take(row).Sum(line => (long)line.Length + 2);
            IEnumerable<long> SelectedOffsets() => pane.TryGetSelectedRowKeys(out var keys) ? keys.Select(key => key.StartOffset) : [];

            void Press(int key)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero);
                WaitForTablePane(pane);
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
            AssertSelection("a Filter result selects the whole table row", 1, 2, 3);
            SetWidths([0, 25, 0, 60]);
            SavedViewportState saved = pane.CaptureSessionView()!;
            AssertEqual("session saves the reading position", saved.SourceOffset, offset);
            AssertEqual("session does not save a result row", saved.TopResult, null);

            SetField("_startupFileSession", new SavedFileSession { Version = SavedFileSession.CurrentVersion, MainView = saved });
            Open();
            AssertSequence("session restores the reading position", Cells(0), "", "S50", "D", lines[50]);
            AssertEqual("session restores the column widths", Widths()!.SequenceEqual([0, 25, 0, 60]), true);

            pane.SelectRowByOffset(offset);
            SetField("_parserPreviewActive", true);
            Reload(null);
            AssertSelection("removing the parser keeps the row selected");
            AssertEqual("without the parser the viewer shows only text", pane.Reader is IColumnViewportReader, false);
            AssertEqual("removing the parser keeps the position", pane.Reader!.TopOffset, offset);
            AssertEqual("text uses the line of the header", pane.Reader.CurrentRows.Count, pane.VisibleLineCount);
            AssertEqual("text view saves its position", pane.CaptureSessionView()!.SourceOffset, offset);
            Reload(TableRule("35"));
            AssertSequence("another table replaces the text", Cells(0), "", "D", lines[50]);
            AssertSelection("another table selects the whole row", 1, 2);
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

        void AssertSelection(string label, params int[] columns)
        {
            AssertEqual(label + ": row", pane.TryGetSelectedRowKeys(out var keys) ? keys.Single().StartOffset : -1, pane.Reader!.TopOffset);
            var selected = (HashSet<int>)typeof(ViewportPaneWindow).GetField("_cellSelectionColumns", instance)!.GetValue(pane)!;
            AssertEqual(label + ": columns", selected.SetEquals(columns), true);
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
