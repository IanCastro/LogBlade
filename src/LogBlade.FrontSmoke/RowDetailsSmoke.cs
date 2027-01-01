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
    private static void RunRowDetails(string tempRoot)
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const int LineHeight = 16;
        const int CharWidth = 8;
        Type type = typeof(ViewerWindow);
        string[] lines =
        [
            "8=FIX|35=D|55=PETR4|448=A|448=B|",
            "35=8|9999=abc|",
            "Connected",
            "35=D|;58=two;lines|",
            .. Enumerable.Range(4, 100).Select(i => $"35=D|55=S{i}|38={i}|")
        ];
        string log = WriteLog(tempRoot, "row-details.log", string.Join("\r\n", lines));
        DisplayParserStage lineBreak = new() { Mode = DisplayParserMode.RegexReplace, Rule = ";", Template = @"\r\n" };
        DisplayParserRule rule = TableRule("35, 55", lineBreak);
        rule.Stages[^1].Rule = "(?s)" + rule.Stages[^1].Rule;
        rule.Stages[^1].ColumnDefinitions = "35=Type\n  D=New order\n448=Party";
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        IntPtr font = NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", "", NativeMethods.WS_OVERLAPPEDWINDOW,
            100, 100, 1200, 700, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("row details host created", host != IntPtr.Zero, true);
        var viewer = new ViewerWindow(LogContentSource.FromFile(log), ThemeSettingsStore.DefaultThemeName,
            parserRulesPath: Path.Combine(tempRoot, "row-details-rules.json"));
        using var pane = new ViewportPaneWindow(font, LineHeight, CharWidth,
            onRowDetailsRequested: () => type.GetMethod("OpenRowDetails", instance)!.Invoke(viewer, null));
        pane.Create(host, module);
        var paneBounds = new NativeMethods.RECT { right = 1150, bottom = 400 };
        pane.SetBounds(paneBounds, visible: true);
        NativeMethods.ShowWindow(host, NativeMethods.SW_SHOWNORMAL);
        SetField("_hwnd", host);
        SetField("_font", font);
        SetField("_mainPane", pane);
        SetField("_detectedEncoding", LogEncodingDetector.DetectEncoding(log));
        SetField("_parserPreviewActive", true);
        try
        {
            SetTable(rule);
            pane.Focus();
            int[] widths = (int[])typeof(ViewportPaneWindow).GetMethod("CalculateColumnWidths", instance)!.Invoke(pane, [pane.Reader])!;
            int type35 = (widths[0] * CharWidth) + 20;
            int text = ((widths[0] + widths[1] + widths[2]) * CharWidth) + 4;

            // Only the parser columns and the empty first column open the details.
            DoubleClick(text, row: 0);
            AssertEqual("a double click on Text selects a word", SelectedText(), "8");
            DoubleClick(type35, row: -1);
            DoubleClick(type35, row: 0, control: true);
            DoubleClick(type35, row: 0, shift: true);
            AssertEqual("Text, headers and modifiers do not open the details", Details(), null);

            DoubleClick(type35, row: 0);
            RowDetailsWindow details = Details()!;
            AssertEqual("the details are visible", NativeMethods.IsWindowVisible(details.Hwnd), true);
            AssertEqual("the table keeps the focus", NativeMethods.GetFocus(), pane.Hwnd);
            AssertDetails("every key is shown in the order of the record", lines[0],
                "8||FIX|", "35|Type|D|New order", "55||PETR4|", "448|Party|A|", "448|Party|B|");
            AssertSequence("the details have headers", ((IColumnViewportReader)details.FieldsPane.Reader!).ColumnHeaders, "", "Key", "Name", "Value", "Description");
            AssertEqual("the columns open with the size of their content", string.Join(" ", details.FieldsPane.CaptureSessionView()!.ColumnWidths!),
                string.Join(" ", new[] { "", "Key", "Party", "PETR4", "Description" }.Select(longest => details.FieldsPane.GetGridColumnWidthCharsForTextLength(longest.Length))));
            NativeMethods.GetWindowRect(details.Hwnd, out NativeMethods.RECT first);
            AssertEqual("the window opens with the width of the columns, without a minimum", (GridRoom(), first.right - first.left < 420), (0, true));
            AssertEqual("the row stays visible", pane.TryGetFocusedRowBounds(out NativeMethods.RECT row) && row.bottom <= first.top, true);

            // The details follow the row of the last click or key.
            Press(NativeMethods.VK_DOWN);
            AssertDetails("the arrow keys change the details", lines[1], "35|Type|8|", "9999||abc|");
            Click(type35, row: 2);
            AssertDetails("a line without pairs shows its text", lines[2]);
            Click(2, row: 3);
            AssertDetails("line breaks are kept only in the text", "35=D|\r\n58=two\r\nlines|", "35|Type|D|New order", "58||two  lines|");
            DoubleClick(text, row: 1);
            AssertDetails("selecting a word shows its row", lines[1], "35|Type|8|", "9999||abc|");
            Press(NativeMethods.VK_A, control: true);
            AssertDetails("selecting everything keeps the row", lines[1], "35|Type|8|", "9999||abc|");
            DoubleClick(type35, row: 1);
            AssertDetails("a double click after selecting text selects its cell", lines[1], "35|Type|8|", "9999||abc|");
            AssertEqual("the text is no longer selected", SelectedText(), "");
            Click(type35, row: 0);
            Click(type35, row: 2, control: true);
            Click(type35, row: 2, control: true);
            AssertDetails("Ctrl+click shows the clicked row, also when it is no longer selected", lines[2]);
            Click(type35, row: -1);
            AssertDetails("selecting a column keeps the row", lines[2]);
            Click(type35, row: -1, control: true);
            AssertDetails("without a selection the details are empty", "");

            // Selecting everything or a column moves the focus, but only a click on a row changes the details.
            foreach (bool header in new[] { false, true })
            {
                string command = header ? "a header" : "Ctrl+A";
                foreach (int clicked in new[] { 2, pane.VisibleDataLineCount - 1, 0 })
                {
                    Click(type35, row: 1);
                    if (header)
                    {
                        Click(type35, row: -1);
                    }
                    else
                    {
                        Press(NativeMethods.VK_A, control: true);
                    }

                    AssertEqual($"{command} keeps the row", DetailsText(), lines[1]);
                    Click(2, clicked, control: true);
                    AssertEqual($"after {command}, removing row {clicked} shows it", DetailsText(), lines[clicked]);
                    Click(2, clicked, control: true);
                    AssertEqual($"after {command}, adding row {clicked} shows it", DetailsText(), lines[clicked]);
                }
            }

            Click(type35, row: 4);
            Click(text, row: -1, control: true);
            AssertEqual("adding a column keeps the row", DetailsText(), lines[4]);
            Press(NativeMethods.VK_A, control: true);
            SetTable(TableRule("55, 35", lineBreak));
            AssertEqual("other columns keep the row while everything is selected", DetailsText(), lines[4]);
            Press(NativeMethods.VK_DOWN);
            AssertEqual("an arrow key chooses a row again", DetailsText() != lines[4], true);
            SetTable(rule);
            Press(NativeMethods.VK_HOME, control: true, alt: true);
            Click(type35, row: 4);
            Press(NativeMethods.VK_END, control: true, alt: true);
            AssertEqual("the selected row is outside the screen", pane.TryGetFocusedRowBounds(out _), false);
            AssertDetails("scrolling keeps the details", lines[4], "35|Type|D|New order", "55||S4|", "38||4|");
            pane.SynchronizeToSourceOffset(Encoding.UTF8.GetByteCount(string.Join("\r\n", lines[..50]) + "\r\n"), long.MaxValue);
            WaitForTablePane(pane);
            AssertDetails("a Filter result changes the details", lines[50], "35|Type|D|New order", "55||S50|", "38||50|");
            AssertEqual("a second double click uses the same window", ReferenceEquals(Details(), details), true);

            // After the user resizes a column, none of them changes.
            typeof(ViewportPaneWindow).GetField("_manualColumnWidths", instance)!.SetValue(details.FieldsPane, new[] { 1, 10, 30, 25, 20 });
            Press(NativeMethods.VK_DOWN);
            AssertEqual("a resized column is kept", string.Join(" ", details.FieldsPane.CaptureSessionView()!.ColumnWidths!), "1 10 30 25 20");

            // The parser and the file can change while the window is open.
            rule.Stages[^1].ColumnDefinitions = "55=Symbol";
            SetTable(rule);
            AssertDetails("new names are applied", lines[51], "35||D", "55|Symbol|S51", "38||51");
            string changed = string.Join("\r\n", lines).Replace("55=S", "55=T");
            File.WriteAllText(log, changed);
            pane.QueueReloadAfterFileChange();
            WaitForTablePane(pane);
            AssertDetails("a changed file is read again", lines[51].Replace('S', 'T'), "35||D", "55|Symbol|T51", "38||51");

            // The row is outside the screen, below or above the visible ones, when the file changes.
            string current = changed;
            foreach (bool atEnd in new[] { true, false })
            {
                Press(atEnd ? NativeMethods.VK_END : NativeMethods.VK_HOME, control: true, alt: true);
                string value = atEnd ? "E" : "H";
                File.WriteAllText(log, current = current.Replace(DetailsText(), $"35={value}|55=T51|38=51|"));
                Press(NativeMethods.VK_UP, alt: true);
                AssertDetails("scrolling does not read the row again", atEnd ? lines[51].Replace('S', 'T') : "35=E|55=T51|38=51|",
                    atEnd ? "35||D" : "35||E", "55|Symbol|T51", "38||51");
                Press(atEnd ? NativeMethods.VK_END : NativeMethods.VK_HOME, control: true, alt: true);
                ChangeFile();
                AssertDetails("a row outside the screen is read after the file changes", $"35={value}|55=T51|38=51|",
                    $"35||{value}", "55|Symbol|T51", "38||51");
            }

            IViewportReader shown = details.FieldsPane.Reader!;
            File.AppendAllText(log, "\r\n35=N|");
            ChangeFile();
            AssertEqual("a growing file does not replace the same details", ReferenceEquals(details.FieldsPane.Reader, shown), true);
            foreach (string longer in new[] { "35=H", "8=FIX" })
            {
                File.WriteAllText(log, current.Replace(longer, longer + "LONGER"));
                ChangeFile();
                AssertDetails("a row that is no longer at its position is not shown", "");
                File.WriteAllText(log, current);
                ChangeFile();
                AssertEqual("the row returns with its previous content", DetailsText(), "35=H|55=T51|38=51|");
            }

            // A key that replaces the reading of a changed file does not lose the change.
            Click(type35, row: 4);
            foreach (bool atEnd in new[] { false, true })
            {
                if (atEnd)
                {
                    Press(NativeMethods.VK_END, control: true, alt: true);
                }

                string value = atEnd ? "S" : "R";
                File.WriteAllText(log, current = current.Replace(DetailsText(), $"35={value}|55=T4|38=4|"));
                pane.QueueTailRefreshIfAtEnd();
                Press(atEnd ? NativeMethods.VK_UP : NativeMethods.VK_DOWN, alt: true);
                AssertDetails("scrolling during a reload shows the new row", $"35={value}|55=T4|38=4|",
                    $"35||{value}", "55|Symbol|T4", "38||4");
            }

            // The old position of the row is now inside "835=".
            foreach (bool atEnd in new[] { true, false })
            {
                Press(atEnd ? NativeMethods.VK_END : NativeMethods.VK_HOME, control: true, alt: true);
                File.WriteAllText(log, current.Replace(lines[3] + "\r\n", lines[3][1..] + "\r\n8"));
                ChangeFile();
                AssertDetails("a part of another row is not shown", "");
                File.WriteAllText(log, current);
                ChangeFile();
                AssertEqual("the row is shown again", DetailsText(), "35=S|55=T4|38=4|");
            }

            File.WriteAllText(log, lines[0]);
            ChangeFile();
            AssertDetails("a shorter file does not have the row", "");
            File.WriteAllText(log, current);
            ChangeFile();
            pane.SetStatus("Loading file...");
            NativeMethods.UpdateWindow(pane.Hwnd);
            AssertDetails("the previous file is not shown while another one opens", "");
            SetTable(rule, load: true);
            Click(type35, row: 0);
            AssertDetails("the details return with the new file", lines[0], "8||FIX", "35||D", "55|Symbol|PETR4", "448||A", "448||B");

            // A hidden table is not painted, but the details still follow its changes.
            pane.SetBounds(paneBounds, visible: false);
            rule.Stages[^1].ColumnDefinitions = "55=Ticker";
            SetTable(rule);
            AssertDetails("new names are applied while the table is hidden", lines[0], "8||FIX", "35||D", "55|Ticker|PETR4", "448||A", "448||B");
            pane.SetStatus("Loading file...");
            DispatchPaneMessages();
            AssertDetails("the previous file is not shown while the table is hidden", "");
            SetTable(rule, load: true);
            AssertDetails("a new file has no selected row", "");
            SetField("_previewParserRule", null);
            Reload();
            AssertEqual("a parser without a Table closes the details of a hidden table", Details(), null);
            pane.SetBounds(paneBounds, visible: true);
            rule.Stages[^1].ColumnDefinitions = "55=Symbol";
            SetTable(rule, load: true);
            DoubleClick(type35, row: 0);
            details = Details()!;
            SetField("_previewParserRule", null);
            Reload();
            AssertEqual("a parser without a Table closes the details", Details(), null);
            AssertEqual("the closed window is destroyed", NativeMethods.IsWindow(details.Hwnd), false);

            // Keyboard.
            AssertEqual("Enter without a table is ignored", Shortcut(NativeMethods.VK_RETURN, pane.Hwnd), false);
            AssertEqual("Esc without details is ignored", Shortcut(NativeMethods.VK_ESCAPE, pane.Hwnd), false);
            SetTable(rule, load: true);
            AssertEqual("nothing is selected", pane.HasSelection, false);
            AssertEqual("Ctrl+Enter is ignored", Shortcut(NativeMethods.VK_RETURN, pane.Hwnd, control: true), false);
            AssertEqual("Enter in another control is ignored", Shortcut(NativeMethods.VK_RETURN, host), false);
            AssertEqual("Enter opens the details", Shortcut(NativeMethods.VK_RETURN, pane.Hwnd), true);
            details = Details()!;
            AssertDetails("Enter uses the first visible row", lines[0], "8||FIX", "35||D", "55|Symbol|PETR4", "448||A", "448||B");
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd, repeated: true);
            AssertEqual("holding Enter keeps the focus in the table", NativeMethods.GetFocus(), pane.Hwnd);
            const int HideFocus = 1 | (NativeMethods.UISF_HIDEFOCUS << 16);
            NativeMethods.SendMessageW(details.Hwnd, NativeMethods.WM_CHANGEUISTATE, new IntPtr(HideFocus), IntPtr.Zero);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AssertEqual("a second Enter goes to the keys", NativeMethods.GetFocus(), details.FieldsPane.Hwnd);
            AssertEqual("Enter shows the focus", AppTheme.IsKeyboardFocusVisible(details.FieldsPane.Hwnd), true);
            foreach (IntPtr next in new[] { details.TextButton, details.TextEdit })
            {
                WithModifiers(control: false, alt: false, shift: false, () => NativeMethods.SendMessageW(
                    NativeMethods.GetFocus(), NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_TAB), IntPtr.Zero));
                AssertEqual("Tab follows the order on the screen", NativeMethods.GetFocus(), next);
            }

            // The repeated key is accepted without closing, because closing all would reach the other windows.
            foreach (IntPtr control in new[] { details.Hwnd, details.FieldsPane.Hwnd, details.TextButton, details.TextEdit })
            {
                AssertEqual("Ctrl+Shift+W in the details", Shortcut(NativeMethods.VK_W, control, control: true, repeated: true, shift: true), true);
                AssertEqual("Ctrl+W in the details", Shortcut(NativeMethods.VK_W, control, control: true), true);
                AssertEqual("Ctrl+W closes the document", PeekMessageW(out _, host, NativeMethods.WM_CLOSE, NativeMethods.WM_CLOSE, removeMessage: 1), true);
            }

            NativeMethods.SetActiveWindow(host);
            NativeMethods.SetActiveWindow(details.Hwnd);
            AssertEqual("the details keep their focus", NativeMethods.GetFocus(), details.TextEdit);
            NativeMethods.SetWindowPos(details.Hwnd, IntPtr.Zero, 140, 130, 500, 320, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            NativeMethods.SendMessageW(details.TextEdit, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
            AssertEqual("Esc closes the window", PeekMessageW(out NativeMethods.MSG close, details.Hwnd,
                NativeMethods.WM_CLOSE, NativeMethods.WM_CLOSE, removeMessage: 1), true);
            NativeMethods.DispatchMessageW(ref close);
            AssertEqual("the details are closed", Details(), null);
            AssertEqual("the pane stops reporting", pane.MessageProcessed, null);

            Press(NativeMethods.VK_A, control: true);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AssertEqual("Enter with everything selected shows one row", ((ProjectedViewport)Details()!.FieldsPane.Reader!).CurrentRows.Count, 3);
            Shortcut(NativeMethods.VK_ESCAPE, pane.Hwnd);

            // Shift with a header selects every row, but no row has the focus yet.
            SetTable(rule, load: true);
            Click(type35, row: -1, shift: true);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AssertEqual("Enter with only a column selected shows the first visible row", DetailsText(), lines[0]);
            Press(NativeMethods.VK_END, control: true, alt: true);
            AssertEqual("scrolling keeps that row", DetailsText(), lines[0]);
            Press(NativeMethods.VK_HOME, control: true, alt: true);
            Shortcut(NativeMethods.VK_ESCAPE, pane.Hwnd);

            // A row outside the screen is read from the file.
            Click(type35, row: 1);
            Press(NativeMethods.VK_END, control: true, alt: true);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AssertDetails("a row outside the screen can be opened", lines[1], "35||8", "9999||abc");
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT reopened);
            AssertEqual("the window returns to its position with the width of the columns",
                (reopened.left, reopened.top, reopened.right, reopened.bottom), (140, 130, 140 + Details()!.FittedWidth, 450));
            AssertEqual("the width is not the previous one", reopened.right != 640, true);
            AssertEqual("Esc in the table closes the details", Shortcut(NativeMethods.VK_ESCAPE, pane.Hwnd), true);
            AssertEqual("the details are closed from the table", Details(), null);

            // The bottom of the table would cover the row, and above the row the title bar would be outside the screen.
            NativeMethods.SetWindowPos(host, IntPtr.Zero, 100, 0, 1200, 700, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            SetField("_rowDetailsBounds", null);
            Press(NativeMethods.VK_HOME, control: true, alt: true);
            DoubleClick(type35, row: 10);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT below);
            AssertEqual("the details open below the row", pane.TryGetFocusedRowBounds(out row) && below.top == row.bottom, true);

            // The details stay in the work area of a monitor, even when the row or a part of the main window is outside it.
            Details()!.Dispose();
            pane.SetBounds(new NativeMethods.RECT { right = 900, bottom = 220 }, visible: true);
            WaitForTablePane(pane);
            Click(type35, row: 1);
            NativeMethods.RECT primary = WorkArea(default);
            int border = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXFRAME) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXPADDEDBORDER);
            foreach (bool rowVisible in new[] { true, false })
            {
                Press(rowVisible ? NativeMethods.VK_HOME : NativeMethods.VK_END, control: true, alt: true);
                AssertEqual("the selected row is visible", pane.TryGetFocusedRowBounds(out _), rowVisible);
                foreach ((int left, int top) in new[] { (100, primary.top), (primary.right - 200, 100), (primary.left - 600, 100), (100, primary.bottom - 60) })
                {
                    NativeMethods.SetWindowPos(host, IntPtr.Zero, left, top, 950, 290, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                    SetField("_rowDetailsBounds", null);
                    NativeMethods.RECT opened = OpenedBounds();
                    NativeMethods.RECT work = WorkArea(opened);
                    AssertEqual($"the details of the main window at {left}, {top} are in the work area, row visible: {rowVisible}",
                        opened.left + border >= work.left && opened.top >= work.top &&
                        opened.right - border <= work.right && opened.bottom - border <= work.bottom, true);
                }
            }

            // The invisible borders of a window at the edge of a monitor are outside it.
            foreach ((string label, int left, int top, int bottom, int expectedTop) in new[]
            {
                ("the title bar returns to the work area", primary.left + 300, primary.top - 200, primary.top + 120, primary.top),
                ("a window at the left edge keeps its position", primary.left - 7, primary.top + 50, primary.top + 370, primary.top + 50),
                ("a snapped window keeps its position", primary.left - 7, primary.top, primary.bottom + 7, primary.top)
            })
            {
                SetField("_rowDetailsBounds", new NativeMethods.RECT { left = left, top = top, right = left + 500, bottom = bottom });
                NativeMethods.RECT opened = OpenedBounds();
                AssertEqual(label, (opened.left, opened.top, opened.bottom), (left, expectedTop, expectedTop + bottom - top));
            }

            // A window that is larger than the work area fills it.
            SetField("_rowDetailsBounds", new NativeMethods.RECT { left = primary.left + 300, top = primary.top, right = primary.left + 800, bottom = primary.bottom + 48 });
            NativeMethods.RECT high = OpenedBounds();
            AssertEqual("a window that is too high ends in the work area", (high.left, high.top, high.bottom), (primary.left + 300, primary.top, primary.bottom + border));

            // The window can be as small as the user wants, like the main window. It reopens with that height.
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            NativeMethods.SetWindowPos(Details()!.Hwnd, IntPtr.Zero, primary.left + 100, primary.top + 100, 200, 120, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT small);
            AssertEqual("the details accept a small size", (small.right - small.left, small.bottom - small.top), (200, 120));
            Details()!.Dispose();
            small = OpenedBounds();
            AssertEqual("the details keep a small height", small.bottom - small.top, 120);

            // A long value uses the width of the table.
            pane.SetStatus("");
            File.WriteAllText(log, $"35=D|\r\n35=D|58={new string('x', 500)}|\r\n35=D|58={new string('y', 40)}|");
            SetField("_rowDetailsBounds", null);
            NativeMethods.SetWindowPos(host, IntPtr.Zero, primary.left + 100, primary.top + 50, 950, 290, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            SetTable(rule);
            Click(type35, row: 1);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT wide);
            AssertEqual("a long value opens the window with the width of the table, in whole characters",
                (GridRoom(), wide.right - wide.left is > 900 - 56 - CharWidth and <= 900 - 56), (0, true));
            Details()!.Dispose();
            Click(type35, row: 2);
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT middle);
            AssertEqual("the window opens again with the width of another row", (GridRoom(), middle.right - middle.left < 900 - 56), (0, true));
            Details()!.Dispose();

            // An open window grows with its columns and never shrinks. Its left side stays where it is.
            NativeMethods.RECT start = OpenShort(primary.left + 50);
            AssertGrown("another row", row: 2, start.left);
            int grown = DetailsWidth();
            Click(type35, row: 0);
            AssertEqual("a shorter row keeps the width of the window", DetailsWidth(), grown);
            AssertGrown("a long value", row: 1, start.left);
            AssertEqual("the window grows until the width of the table", DetailsWidth(), wide.right - wide.left);

            // At the right side of the monitor there is only room to the left.
            start = OpenShort(primary.right - 220);
            Click(type35, row: 2);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT edge);
            AssertEqual("a window near the edge grows inside the work area", (GridRoom(), edge.right), (0, primary.right + border));
            start = OpenShort(primary.right - 220);
            NativeMethods.SetWindowPos(Details()!.Hwnd, IntPtr.Zero, primary.right - 60, start.top, start.right - start.left, start.bottom - start.top, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            Click(type35, row: 2);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out edge);
            AssertEqual("a window that the user moved outside the monitor keeps its right side", (GridRoom(), edge.right), (0, primary.right - 60 + start.right - start.left));

            // The height does not matter, but the width of the user is kept until the window is closed.
            start = OpenShort(primary.left + 50);
            NativeMethods.SetWindowPos(Details()!.Hwnd, IntPtr.Zero, start.left + 30, start.top, start.right - start.left, 250, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            AssertGrown("a window that was moved and has another height", row: 2, start.left + 30);
            foreach (int change in new[] { -20, 20 })
            {
                start = OpenShort(primary.left + 50);
                int chosen = start.right - start.left + change;
                NativeMethods.SetWindowPos(Details()!.Hwnd, IntPtr.Zero, start.left, start.top, chosen, 300, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
                Click(type35, row: 2);
                AssertEqual("the width chosen by the user is kept", (DetailsWidth(), GridRoom() < 0), (chosen, true));
            }

            // A double click on the right border also keeps the window inside the work area, and only moves it to grow.
            start = OpenShort(primary.right - 220);
            NativeMethods.SetWindowPos(Details()!.Hwnd, IntPtr.Zero, start.left, start.top, start.right - start.left + 10, start.bottom - start.top, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            Click(type35, row: 2);
            AssertEqual("the window near the edge needs more room", GridRoom() < 0, true);
            NativeMethods.SendMessageW(Details()!.Hwnd, NativeMethods.WM_NCLBUTTONDBLCLK, new IntPtr(NativeMethods.HTRIGHT), IntPtr.Zero);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out edge);
            AssertEqual("a double click grows the window inside the work area", (GridRoom(), edge.right), (0, primary.right + border));
            Click(type35, row: 0);
            NativeMethods.SendMessageW(Details()!.Hwnd, NativeMethods.WM_NCLBUTTONDBLCLK, new IntPtr(NativeMethods.HTRIGHT), IntPtr.Zero);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT shorter);
            AssertEqual("a double click shrinks the window without moving it", (GridRoom(), shorter.left, shorter.right < edge.right), (0, edge.left, true));

            // A narrow table also limits the window, when it opens and when it grows.
            foreach (int tableWidth in new[] { 400, 300 })
            {
                Details()!.Dispose();
                pane.SetBounds(new NativeMethods.RECT { right = tableWidth, bottom = 220 }, visible: true);
                WaitForTablePane(pane);
                Click(type35, row: 1);
                Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
                AssertEqual($"a long value opens with the width of a table with {tableWidth} px", DetailsWidth() > tableWidth - CharWidth && DetailsWidth() <= tableWidth, true);
                int opened = DetailsWidth();
                start = OpenShort(primary.left + 50);
                Click(type35, row: 1);
                AssertEqual($"the window grows until the width of a table with {tableWidth} px", DetailsWidth(), opened);
            }

            Details()!.Dispose();
            pane.SetBounds(new NativeMethods.RECT { right = 900, bottom = 220 }, visible: true);
            WaitForTablePane(pane);

            NativeMethods.RECT OpenShort(int left)
            {
                Details()?.Dispose();
                SetField("_rowDetailsBounds", new NativeMethods.RECT { left = left, top = primary.top + 400, right = left + 200, bottom = primary.top + 700 });
                Click(type35, row: 0);
                Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
                NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT opened);
                AssertEqual("a short row opens a narrow window", (GridRoom(), opened.right - opened.left < 260), (0, true));
                return opened;
            }

            void AssertGrown(string label, int row, int left)
            {
                int before = DetailsWidth();
                Click(type35, row);
                NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT after);
                AssertEqual(label + " makes the window wider", (GridRoom(), after.right - after.left > before, after.left), (0, true, left));
            }

            int DetailsWidth()
            {
                NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT current);
                return current.right - current.left;
            }

            // The main window keeps the text hidden or with its size.
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            (Details()!.TextShare, Details()!.TextHidden) = (0.5d, true);
            Details()!.Dispose();
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AssertEqual("the details return with the text hidden", (Details()!.TextShare, Details()!.TextHidden, NativeMethods.IsWindowVisible(Details()!.TextEdit)), (0.5d, true, false));
            AssertEqual("the button returns off", NativeMethods.SendMessageW(Details()!.TextButton, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero), IntPtr.Zero);
            Details()!.Dispose();

            // Closing LogBlade closes the details.
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            AuxiliaryWindowRegistry.CloseAll();
            AssertEqual("the details close with the main window", Details(), null);
        }
        finally
        {
            Details()?.Dispose();
            pane.Dispose();
            NativeMethods.DestroyWindow(host);
        }

        // What is left beside the columns and the vertical bar, which can appear for another row.
        int GridRoom()
        {
            NativeMethods.GetWindowRect(Details()!.FieldsPane.Hwnd, out NativeMethods.RECT grid);
            return grid.right - grid.left - (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CXBORDER)) -
                NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVSCROLL) - (Details()!.FieldsPane.CaptureSessionView()!.ColumnWidths!.Sum() * CharWidth);
        }

        RowDetailsWindow? Details() => (RowDetailsWindow?)type.GetField("_rowDetails", instance)!.GetValue(viewer);

        void AssertDetails(string label, string expectedText, params string[] fields)
        {
            RowDetailsWindow window = Details()!;
            WaitForTablePane(window.FieldsPane);
            var reader = (ProjectedViewport)window.FieldsPane.Reader!;
            string[] shown = [.. reader.ReadSelectedRows(true, [], []).Select(selected => string.Join("|", selected.Cells!))];
            AssertSequence(label + ": keys", shown, fields);
            AssertEqual(label + ": text", DetailsText(), expectedText);
        }

        NativeMethods.RECT OpenedBounds()
        {
            Shortcut(NativeMethods.VK_RETURN, pane.Hwnd);
            NativeMethods.GetWindowRect(Details()!.Hwnd, out NativeMethods.RECT bounds);
            Details()!.Dispose();
            return bounds;
        }

        static NativeMethods.RECT WorkArea(NativeMethods.RECT window)
        {
            var info = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            IntPtr monitor = NativeMethods.MonitorFromRect(ref window, NativeMethods.MONITOR_DEFAULTTONEAREST);
            AssertEqual("monitor found", NativeMethods.GetMonitorInfoW(monitor, ref info), true);
            return info.rcWork;
        }

        void DispatchPaneMessages()
        {
            while (PeekMessageW(out NativeMethods.MSG message, pane.Hwnd, 0, 0, removeMessage: 1))
            {
                NativeMethods.DispatchMessageW(ref message);
            }
        }

        string DetailsText()
        {
            var buffer = new StringBuilder(4096);
            NativeMethods.GetWindowTextW(Details()!.TextEdit, buffer, buffer.Capacity);
            return buffer.ToString();
        }

        void ChangeFile()
        {
            pane.QueueTailRefreshIfAtEnd();
            WaitForTablePane(pane);
        }

        void SetTable(DisplayParserRule next, bool load = false)
        {
            SetField("_previewParserRule", next);
            if (load)
            {
                pane.SetStatus("");
                File.WriteAllText(log, string.Join("\r\n", lines));
            }

            if (pane.Reader is null)
            {
                var empty = new ProjectedViewport(new LogRecordSource(log, Encoding.UTF8, 0), wrapLongLines: true);
                empty.ReadFromPercentage(0d, pane.VisibleLineCount);
                pane.SetReader(empty, pane.VisibleLineCount);
            }

            Reload();
        }

        void Reload()
        {
            AssertEqual("parser applied", type.GetMethod("ReloadMainReaderWithSelectedParser", instance)!.Invoke(viewer, null), true);
            WaitForTablePane(pane);
            DispatchPaneMessages();
        }

        void Click(int x, int row, bool control = false, bool shift = false) => WithModifiers(control, alt: false, shift, () =>
        {
            Mouse(NativeMethods.WM_LBUTTONDOWN, x, row);
            Mouse(NativeMethods.WM_LBUTTONUP, x, row);
        });

        void DoubleClick(int x, int row, bool control = false, bool shift = false)
        {
            Click(x, row, control, shift);
            WithModifiers(control, alt: false, shift, () =>
            {
                Mouse(NativeMethods.WM_LBUTTONDBLCLK, x, row);
                Mouse(NativeMethods.WM_LBUTTONUP, x, row);
            });
        }

        void Mouse(int message, int x, int row) => NativeMethods.SendMessageW(pane.Hwnd, (uint)message, IntPtr.Zero,
            new IntPtr((((row + 1) * LineHeight + 4) << 16) | x));

        void Press(int key, bool control = false, bool alt = false) => WithModifiers(control, alt, shift: false, () =>
        {
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero);
            WaitForTablePane(pane);
        });

        bool Shortcut(int key, IntPtr target, bool control = false, bool repeated = false, bool shift = false) => viewer.TryHandleViewerKeyDown(
            new NativeMethods.MSG
            {
                hwnd = target, message = NativeMethods.WM_KEYDOWN, wParam = new IntPtr(key),
                lParam = new IntPtr(repeated ? NativeMethods.KEYDOWN_PREVIOUS_STATE : 0)
            }, control, shift, alt: false);

        string SelectedText() => pane.TryGetTextSelectionForClipboard(false, out string selected) ? selected : "";
        void SetField(string name, object? value) => type.GetField(name, instance)!.SetValue(viewer, value);
    }

    // Name and Description appear only when the list has them, also for a row that uses none.
    private static void RunRowDetailsColumns()
    {
        const string Text = "35=D|55=PETR4|";
        using var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8, _ => { });
        window.Create(IntPtr.Zero, new NativeMethods.RECT { left = 100, top = 100, right = 700, bottom = 500 });
        window.ShowWithoutActivating();
        ViewportPaneWindow pane = window.FieldsPane;

        Check("without a list", null, "Key Value", "35|D", "55|PETR4");
        Check("names only", "35=MsgType\n55=Symbol", "Key Name Value", "35|MsgType|D", "55|Symbol|PETR4");
        Check("other names", "35=Type", "Key Name Value", "35|Type|D", "55||PETR4");
        typeof(ViewportPaneWindow).GetField("_manualColumnWidths", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pane, new[] { 1, 10, 30, 25 });
        Check("descriptions only", "35\n  D=New Order Single", "Key Value Description", "35|D|New Order Single", "55|PETR4|");
        Check("names and descriptions", "35=MsgType\n  D=New Order Single", "Key Name Value Description", "35|MsgType|D|New Order Single", "55||PETR4|");
        Check("a list for other keys", "54=Side\n  1=Buy", "Key Name Value Description", "35||D|", "55||PETR4|");
        Check("definitions that repeat the original", "35=35\n  D=D\n54=\n  1=", "Key Value", "35|D", "55|PETR4");
        string headers = Headers();
        window.Update(null, null, 0);
        AssertEqual("empty details keep the columns", Headers(), headers);

        // The new columns have the same widths as the previous ones, and still never shrink.
        const string Value = "12345678901";
        Show($"35={Value}|", $"35={Value[1..]}N");
        string widths = Widths();
        Show($"35={Value}|", $"35\n  {Value}=Meaning");
        AssertEqual("other columns with the same widths", (Headers(), Widths()), ("Key Value Description", widths));
        Show("35=D|", $"35\n  {Value}=Meaning");
        AssertEqual("another row keeps those widths", Widths(), widths);

        void Check(string label, string? list, string expectedHeaders, params string[] expectedRows)
        {
            string previous = pane.Reader is null ? "" : Headers();
            Show(Text, list);
            AssertEqual(label + ": columns", Headers(), expectedHeaders);
            string[][] rows = [.. ((IColumnViewportReader)pane.Reader!).CurrentCells.Select(cells => cells.Skip(1).ToArray())];
            AssertSequence(label + ": rows", [.. rows.Select(cells => string.Join('|', cells))], expectedRows);
            AssertEqual(label + ": copied rows",
                string.Join('\n', ((ProjectedViewport)pane.Reader!).ReadSelectedRows(true, [], []).Select(row => string.Join('|', row.Cells!))), string.Join('\n', expectedRows));
            if (previous != expectedHeaders)
            {
                AssertEqual(label + ": new columns have the size of their content", string.Join(' ', pane.CaptureSessionView()!.ColumnWidths!.Skip(1)),
                    string.Join(' ', expectedHeaders.Split(' ').Select((header, i) =>
                        pane.GetGridColumnWidthCharsForTextLength(Math.Max(header.Length, rows.Max(cells => cells[i].Length))))));
            }
        }

        void Show(string text, string? list)
        {
            DisplayParserRule rule = TableRule("35");
            rule.Stages[^1].ColumnDefinitions = list;
            using TableProjectedViewport table = TableViewport(MemorySource(text), rule);
            table.ReadFromPercentage(0d, 10);
            window.Update(table, table.CurrentRowSelectionKeys[0], fileVersion: 0);
            WaitForTablePane(pane);
        }

        string Widths() => string.Join(' ', pane.CaptureSessionView()!.ColumnWidths!);
        string Headers() => string.Join(' ', ((IColumnViewportReader)pane.Reader!).ColumnHeaders.Skip(1));
    }

    // Only the visible keys choose the width of the columns, which grow when a longer value appears.
    private static void RunRowDetailsVisibleWidth()
    {
        const int LongKey = 40;
        const int TitleBar = 2;
        string text = string.Concat(Enumerable.Range(1, 60).Select(key => $"{key}={(key == LongKey ? new string('v', 30) : "v" + key)}|"));
        using TableProjectedViewport table = TableViewport(MemorySource(text), TableRule("1"));
        table.ReadFromPercentage(0d, 10);

        Run("scrolling", (pane, _) =>
        {
            for (int i = 0; i < 60; i++)
            {
                ScrollLine(pane);
                AssertWidth($"after {i + 1} lines", pane, isLong: LastKey(pane) >= LongKey);
            }

            AssertEqual("the long value was scrolled out of the screen", FirstKey(pane) > LongKey, true);
            ScrollToTop(pane);
            AssertEqual("back at the first key", FirstKey(pane), 1);
            AssertWidth("scrolling back keeps the width", pane, isLong: true);
        });
        Run("a higher window", (pane, window) =>
        {
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 500, 900, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            window.TextHidden = true;
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 500, 950, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            WaitForTablePane(pane);
            AssertEqual("a higher window shows the long value", LastKey(pane) >= LongKey, true);
            AssertWidth("a higher window", pane, isLong: true);
        });
        // What the user drags must stay under the mouse, so the window grows at the end.
        Run("dragging the scroll bar", (pane, window) =>
        {
            int width = Width(window);
            NativeMethods.SetCapture(pane.Hwnd);
            ScrollToLongKey(pane);
            AssertWidth("a drag of the scroll bar", pane, isLong: true);
            AssertEqual("the window waits for the end of the scrolling", Width(window), width);
            NativeMethods.ReleaseCapture();
            AssertEqual("the window grows after the scrolling", Width(window), window.FittedWidth);
            AssertEqual("the window is wider after the scrolling", Width(window) > width, true);
        });
        Run("resizing the height", (pane, window) =>
        {
            int width = Width(window);
            NativeMethods.SendMessageW(window.Hwnd, NativeMethods.WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, width, 1100, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            WaitForTablePane(pane);
            AssertWidth("resizing the height", pane, isLong: true);
            AssertEqual("the window waits for the end of the resizing", Width(window), width);
            NativeMethods.SendMessageW(window.Hwnd, NativeMethods.WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
            AssertEqual("the window grows after the resizing", (Width(window), Width(window) > width), (window.FittedWidth, true));
        });
        Run("dragging the text bar", (pane, window) =>
        {
            int width = Width(window);
            NativeMethods.SetCapture(window.Hwnd);
            ScrollToLongKey(pane);
            AssertWidth("a drag of the text bar", pane, isLong: true);
            AssertEqual("the window waits for the end of the drag", Width(window), width);
            NativeMethods.ReleaseCapture();
            AssertEqual("the window grows after the drag", (Width(window), Width(window) > width), (window.FittedWidth, true));
        });
        Run("a column resized by the user", (pane, _) =>
        {
            typeof(ViewportPaneWindow).GetField("_manualColumnWidths", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pane, new[] { 1, 10, 12 });
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_BOTTOM), IntPtr.Zero);
            WaitForTablePane(pane);
            AssertEqual("scrolling keeps a resized column", string.Join(' ', pane.CaptureSessionView()!.ColumnWidths!), "1 10 12");
        });

        // A double click on the right border fits the columns and the window again, like opening it.
        Run("a double click on the right border", (pane, window) =>
        {
            (int Width, string Columns) opened = (Width(window), Columns(pane));
            ScrollToLongKey(pane);
            (int Width, string Columns) wide = (Width(window), Columns(pane));
            AssertEqual("the long value makes the window wider", wide.Width > opened.Width, true);
            SetWidth(window, wide.Width - 60);
            AssertFitted("a window narrower than its visible keys", wide);

            ScrollToTop(pane);
            DoubleClickBorder(window, TitleBar);
            AssertEqual("a double click on the title bar changes nothing", (Width(window), Columns(pane)), wide);
            AssertFitted("a window that grew", opened);
            SetWidth(window, opened.Width + 150);
            AssertFitted("a window wider than its visible keys", opened);
            ScrollToLongKey(pane);
            AssertEqual("the window grows with its columns again", (Width(window), Columns(pane)), wide);
            ScrollToTop(pane);

            typeof(ViewportPaneWindow).GetField("_manualColumnWidths", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(pane, new[] { 1, 30, 12 });
            SetWidth(window, opened.Width + 20);
            for (int i = 0; i < 10; i++)
            {
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_HSCROLL, new IntPtr(NativeMethods.SB_LINERIGHT), IntPtr.Zero);
            }

            AssertEqual("the columns were scrolled to the side", pane.CaptureSessionView()!.HorizontalOffset > 0, true);
            AssertFitted("a column resized by the user", opened);
            ScrollToLongKey(pane);
            AssertWidth("the resized column grows again", pane, isLong: true);

            void AssertFitted(string label, (int Width, string Columns) expected)
            {
                DoubleClickBorder(window, NativeMethods.HTRIGHT);
                WaitForTablePane(pane);
                NativeMethods.GetWindowRect(window.Hwnd, out NativeMethods.RECT bounds);
                AssertEqual(label + ": the visible keys choose the widths", (Width(window), Columns(pane)), expected);
                AssertEqual(label + ": only the right side moves", (bounds.left, bounds.top, bounds.bottom), (100, 100, 400));
                AssertEqual(label + ": the columns start at the left", pane.CaptureSessionView()!.HorizontalOffset, 0);
            }
        });

        void Run(string label, Action<ViewportPaneWindow, RowDetailsWindow> check)
        {
            using var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8, _ => { });
            window.Create(IntPtr.Zero, new NativeMethods.RECT { left = 100, top = 100, right = 600, bottom = 400 });
            window.Update(table, table.CurrentRowSelectionKeys[0], fileVersion: 0);
            window.Open(new NativeMethods.RECT { left = 100, top = 100, right = 100 + window.FittedWidth, bottom = 400 });
            WaitForTablePane(window.FieldsPane);
            AssertEqual(label + ": the long value is below the visible keys", LastKey(window.FieldsPane) < LongKey, true);
            AssertWidth(label + ": at first", window.FieldsPane, isLong: false);
            check(window.FieldsPane, window);
        }

        static void AssertWidth(string label, ViewportPaneWindow pane, bool isLong) =>
            AssertEqual(label, pane.CaptureSessionView()!.ColumnWidths![^1], pane.GetGridColumnWidthCharsForTextLength(isLong ? 30 : "Value".Length));

        static string Columns(ViewportPaneWindow pane) => string.Join(' ', pane.CaptureSessionView()!.ColumnWidths!);

        static void DoubleClickBorder(RowDetailsWindow window, int hit) =>
            NativeMethods.SendMessageW(window.Hwnd, NativeMethods.WM_NCLBUTTONDBLCLK, new IntPtr(hit), IntPtr.Zero);

        static void SetWidth(RowDetailsWindow window, int width)
        {
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, width, 300, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            AssertEqual("the user chooses another width", Width(window), width);
        }

        static void ScrollToTop(ViewportPaneWindow pane)
        {
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_TOP), IntPtr.Zero);
            WaitForTablePane(pane);
        }

        static void ScrollToLongKey(ViewportPaneWindow pane)
        {
            while (LastKey(pane) < LongKey)
            {
                ScrollLine(pane);
            }
        }

        static void ScrollLine(ViewportPaneWindow pane)
        {
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_LINEDOWN), IntPtr.Zero);
            WaitForTablePane(pane);
        }

        static int Width(RowDetailsWindow window)
        {
            NativeMethods.GetWindowRect(window.Hwnd, out NativeMethods.RECT bounds);
            return bounds.right - bounds.left;
        }

        static int FirstKey(ViewportPaneWindow pane) => int.Parse(((IColumnViewportReader)pane.Reader!).CurrentCells[0][1]);
        static int LastKey(ViewportPaneWindow pane) => int.Parse(((IColumnViewportReader)pane.Reader!).CurrentCells[^1][1]);
    }

    // The keys scroll like a list: only when they do not fit, and never past the last one.
    private static void RunRowDetailsScroll()
    {
        const int CharWidth = 8;
        DisplayParserRule rule = TableRule("1");
        rule.Stages[^1].ColumnDefinitions = "0=Name\n  0=Meaning";
        string[] lines =
        [
            .. new[] { 3, 60 }.Select(count => string.Concat(Enumerable.Range(1, count).Select(key => $"{key}=v{key}|"))),
            "1=" + new string('v', 500) + "|2=v2|3=v3|",
            "123456789=v|"
        ];
        using TableProjectedViewport table = TableViewport(MemorySource(string.Join("\r\n", lines)), rule);
        table.ReadFromPercentage(0d, 10);
        using var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, CharWidth, _ => { });
        window.Create(IntPtr.Zero, new NativeMethods.RECT { left = 100, top = 100, right = 800, bottom = 500 });
        window.ShowWithoutActivating();
        ViewportPaneWindow pane = window.FieldsPane;

        Show(0);
        AssertBars("every key fits", vertical: false, horizontal: false);
        Wheel(-1);
        AssertEqual("the wheel does not hide keys that fit", VisibleKeys(), (1, 3));

        Show(1);
        AssertBars("some keys do not fit", vertical: true, horizontal: false);
        int page = pane.VisibleDataLineCount;
        AssertEqual("a row starts at its first key", VisibleKeys(), (1, page));
        NativeMethods.SCROLLINFO bar = Bar();
        AssertEqual("the bar has the size of the list", (bar.nMin, bar.nMax, (int)bar.nPage, bar.nPos), (0, 59, page, 0));
        for (int top = 60 - page; top >= 0; top--)
        {
            Drag(top);
            AssertEqual($"dragging the bar to {top} shows that key", VisibleKeys(), (top + 1, top + page));
            AssertEqual("the bar stays where it was dragged", Bar().nPos, top);
        }

        foreach ((string name, Action toEnd) in new (string, Action)[]
        {
            ("the wheel", () => Repeat(30, () => Wheel(-1))),
            ("the arrow of the bar", () => Repeat(70, () => Scroll(NativeMethods.SB_LINEDOWN))),
            ("the page of the bar", () => Repeat(10, () => Scroll(NativeMethods.SB_PAGEDOWN))),
            ("Page Down", () => Repeat(10, () => Press(NativeMethods.VK_NEXT))),
            ("the down arrow", () => Repeat(70, () => Press(NativeMethods.VK_DOWN))),
            ("Alt+Ctrl+End", () => Press(NativeMethods.VK_END, control: true, alt: true))
        })
        {
            Press(NativeMethods.VK_HOME, control: true, alt: true);
            AssertEqual("back at the first key", VisibleKeys(), (1, page));
            toEnd();
            AssertEqual(name + " stops with the last page full", VisibleKeys(), (61 - page, 60));
            if (name is "Page Down" or "the down arrow")
            {
                AssertEqual(name + " selects the last key", pane.FocusedRow, ((ISelectableViewportReader)pane.Reader!).CurrentRowSelectionKeys[^1]);
            }
        }

        // Another size keeps the first key, unless there is more room than keys below it.
        Resize(700, 300);
        AssertEqual("a smaller window keeps the first key", VisibleKeys().First, 61 - page);
        Resize(700, 400);
        Wheel(1);
        AssertEqual("the wheel leaves the end at once", VisibleKeys(), (58 - page, 57));
        Resize(700, 600);
        AssertEqual("a larger window is full", VisibleKeys(), (61 - pane.VisibleDataLineCount, 60));

        // The columns keep their width, and the horizontal bar shows the ones that do not fit.
        string widths = Widths();
        Resize(200, 500);
        AssertBars("the columns do not fit", vertical: true, horizontal: true);
        AssertEqual("a narrow window keeps the columns", Widths(), widths);
        Resize(700, 500);
        AssertBars("the columns fit again", vertical: true, horizontal: false);
        Resize(900, 500);
        AssertEqual("a wide window keeps the columns", Widths(), widths);
        Show(0);
        AssertBars("the bars are hidden again", vertical: false, horizontal: false);
        AssertEqual("another row keeps the columns", Widths(), widths);
        Show(3);
        AssertEqual("a longer key makes its column wider", Widths() != widths, true);
        widths = Widths();
        Show(0);
        AssertEqual("a shorter key keeps the columns", Widths(), widths);

        // A long value leaves room for the description and for the vertical bar.
        Resize(700, 500);
        Show(2);
        AssertBars("a long value fits", vertical: false, horizontal: false);
        string wider = Widths();
        AssertEqual("only the value grows", wider != widths && wider.Split(' ').Where((_, i) => i != 3).SequenceEqual(widths.Split(' ').Where((_, i) => i != 3)), true);
        Resize(700, 150);
        AssertBars("the vertical bar does not hide a column", vertical: true, horizontal: false);
        Resize(400, 500);
        AssertBars("the long value does not fit", vertical: false, horizontal: true);
        Show(0);
        Show(2);
        Resize(900, 500);
        Show(0);
        AssertEqual("the columns never shrink and grow only for another value", Widths(), wider);
        window.Update(null, null, 0);
        AssertBars("empty details have no bars", vertical: false, horizontal: false);

        void Show(int row)
        {
            window.Update(table, table.CurrentRowSelectionKeys[row], fileVersion: 0);
            WaitForTablePane(pane);
        }

        void Resize(int width, int height)
        {
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, width, height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            WaitForTablePane(pane);
        }

        (int First, int Last) VisibleKeys()
        {
            IReadOnlyList<IReadOnlyList<string>> cells = ((IColumnViewportReader)pane.Reader!).CurrentCells;
            return (int.Parse(cells[0][1]), int.Parse(cells[^1][1]));
        }

        void AssertBars(string label, bool vertical, bool horizontal)
        {
            long style = (long)NativeMethods.GetWindowLongPtrW(pane.Hwnd, NativeMethods.GWL_STYLE);
            AssertEqual(label + ": bars", ((style & NativeMethods.WS_VSCROLL) != 0, (style & NativeMethods.WS_HSCROLL) != 0), (vertical, horizontal));
        }

        string Widths() => string.Join(' ', pane.CaptureSessionView()!.ColumnWidths!);

        NativeMethods.SCROLLINFO Bar()
        {
            NativeMethods.SCROLLINFO info = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(),
                fMask = NativeMethods.SIF_RANGE | NativeMethods.SIF_PAGE | NativeMethods.SIF_POS
            };
            NativeMethods.GetScrollInfo(pane.Hwnd, NativeMethods.SB_VERT, ref info);
            return info;
        }

        void Drag(int position)
        {
            NativeMethods.SCROLLINFO info = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(), fMask = NativeMethods.SIF_POS, nPos = position
            };
            NativeMethods.SetScrollInfo(pane.Hwnd, NativeMethods.SB_VERT, ref info, false);
            Scroll(NativeMethods.SB_THUMBPOSITION);
        }

        void Scroll(int command) => Send(NativeMethods.WM_VSCROLL, new IntPtr(command));

        void Wheel(int notches) => Send(NativeMethods.WM_MOUSEWHEEL, new IntPtr((notches * NativeMethods.WHEEL_DELTA) << 16));

        void Press(int key, bool control = false, bool alt = false) => WithModifiers(control, alt, shift: false, () =>
            Send(alt ? NativeMethods.WM_SYSKEYDOWN : NativeMethods.WM_KEYDOWN, new IntPtr(key)));

        void Send(int message, IntPtr wParam)
        {
            NativeMethods.SendMessageW(pane.Hwnd, (uint)message, wParam, IntPtr.Zero);
            WaitForTablePane(pane);
        }

        static void Repeat(int times, Action action)
        {
            for (int i = 0; i < times; i++)
            {
                action();
            }
        }
    }

    // The horizontal bar of the keys is only there when it is needed, and it never takes the place of the only key.
    private static void RunRowDetailsOneKey()
    {
        const int LineHeight = 16;
        const int CharWidth = 8;
        using TableProjectedViewport table = TableViewport(
            MemorySource($"35=D|55=PETR4|54=1|\r\n35={new string('x', 60)}|55=PETR4|54=1|\r\n{string.Concat(Enumerable.Range(1, 30).Select(key => $"{key}={(key == 18 ? new string('y', 40) : "v")}|"))}\r\n{string.Concat(Enumerable.Range(1, 22).Select(key => $"{key}={new string('z', key == 20 ? 10 : 8)}|"))}"),
            TableRule("35"));
        table.ReadFromPercentage(0d, 10);
        ViewportRowSelectionKey[] rows = [.. table.CurrentRowSelectionKeys];
        var bounds = new NativeMethods.RECT { left = 100, top = 100, right = 800, bottom = 600 };

        using (RowDetailsWindow window = Create(row: 0))
        {
            Drag(window, -2000);
            AssertOneKey("every column fits", window, bar: false);
            SetSize(window, window.FittedWidth - (4 * CharWidth), 500);
            AssertOneKey("a narrow window", window, bar: true);
            SetSize(window, 700, 500);
            AssertOneKey("a wide window again", window, bar: false);

            // Without the vertical bar every column fits, and it is only there while some key is hidden.
            SetSize(window, window.FittedWidth - CharWidth, 500);
            Drag(window, 200);
            AssertEqual("every key and column fits", (HasBar(window, NativeMethods.WS_VSCROLL), HasBar(window, NativeMethods.WS_HSCROLL)), (false, false));
            Drag(window, -2000);
            AssertOneKey("the vertical bar leaves less room for the columns", window, bar: true);

            SetSize(window, window.FittedWidth, 500);
            AssertOneKey("the width of the columns", window, bar: false);
            window.Update(table, rows[1], fileVersion: 0);
            WaitForTablePane(window.FieldsPane);
            AssertOneKey("another row needs wider columns", window, bar: true);
        }

        // The window opens with the height that the text had. The size does not change when it is shown.
        using (RowDetailsWindow window = Create(row: 0, textShare: 1d))
        {
            window.Open(bounds);
            AssertOneKey("the window opens again", window, bar: false);
        }

        // A higher window shows a key that needs a wider column, and the window grows with it.
        // The last row only needs the place of the vertical bar, which is hidden when every key fits.
        foreach (int row in new[] { 2, 3 })
        {
            using RowDetailsWindow window = Create(row);
            window.Open(bounds with { right = bounds.left + window.FittedWidth, bottom = bounds.top + 300 });
            int before = window.FittedWidth;
            SetSize(window, before, 700);
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT keys);
            NativeMethods.GetWindowRect(window.TextEdit, out NativeMethods.RECT text);
            AssertEqual("a higher window can also grow in width", window.FittedWidth > before, true);
            NativeMethods.GetClientRect(window.Hwnd, out NativeMethods.RECT client);
            int width = client.right - (2 * 8);
            AssertEqual("the keys and the text use the new width", (keys.right - keys.left, text.right - text.left), (width, width));
        }

        RowDetailsWindow Create(int row, double? textShare = null)
        {
            var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, CharWidth, _ => { });
            window.TextShare = textShare ?? window.TextShare;
            window.Create(IntPtr.Zero, bounds);
            window.ShowWithoutActivating();
            window.Update(table, rows[row], fileVersion: 0);
            WaitForTablePane(window.FieldsPane);
            return window;
        }

        static void SetSize(RowDetailsWindow window, int width, int height)
        {
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, width, height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            WaitForTablePane(window.FieldsPane);
        }

        static void Drag(RowDetailsWindow window, int distance)
        {
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT keys);
            NativeMethods.POINT point = new() { y = keys.bottom };
            NativeMethods.ScreenToClient(window.Hwnd, ref point);
            foreach ((int message, int y) in new[]
            {
                (NativeMethods.WM_LBUTTONDOWN, point.y + 10),
                (NativeMethods.WM_MOUSEMOVE, point.y + 10 + distance),
                (NativeMethods.WM_LBUTTONUP, point.y + 10 + distance)
            })
            {
                NativeMethods.SendMessageW(window.Hwnd, (uint)message, IntPtr.Zero, new IntPtr((y << 16) | 100));
                WaitForTablePane(window.FieldsPane);
            }
        }

        static bool HasBar(RowDetailsWindow window, int style) =>
            (NativeMethods.GetWindowLongPtrW(window.FieldsPane.Hwnd, NativeMethods.GWL_STYLE).ToInt64() & style) != 0;

        static void AssertOneKey(string name, RowDetailsWindow window, bool bar)
        {
            NativeMethods.GetClientRect(window.FieldsPane.Hwnd, out NativeMethods.RECT client);
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT keys);
            NativeMethods.GetWindowRect(window.TextEdit, out NativeMethods.RECT text);
            AssertEqual($"{name}: the header and one key", (client.bottom, HasBar(window, NativeMethods.WS_HSCROLL)), (2 * LineHeight, bar));
            AssertEqual($"{name}: the space before the text", text.top - keys.bottom, 22);
        }
    }

    // The bar between the keys and the text resizes the text, and its button hides or shows it.
    private static void RunRowDetailsDivider()
    {
        const int LineHeight = 16;
        const int Gap = 22;
        const int Margin = 8;
        using TableProjectedViewport table = TableViewport(MemorySource("35=D|58=text|"), TableRule("35"));
        table.ReadFromPercentage(0d, 10);
        using var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, 8, _ => { });
        window.Create(IntPtr.Zero, new NativeMethods.RECT { left = 100, top = 100, right = 800, bottom = 600 });
        window.ShowWithoutActivating();
        window.Update(table, table.CurrentRowSelectionKeys[0], fileVersion: 0);
        WaitForTablePane(window.FieldsPane);

        (int keys, int text) = Heights();
        AssertEqual("the text starts with a third of the height", Math.Abs(((keys + text) / 3) - text) <= 1, true);
        Drag(-60);
        AssertEqual("dragging up makes the text larger", Heights(), (keys - 60, text + 60));
        Drag(100);
        AssertEqual("dragging down makes the text smaller", Heights(), (keys + 40, text - 40));
        Move(Gap, 30);
        AssertEqual("the mouse only resizes while the button is down", Heights(), (keys + 40, text - 40));
        Drag(-2000);
        AssertEqual("dragging to the top keeps one key, like the results", Heights().Keys, window.FieldsPane.MinimumHeightForOneDataLine);
        Drag(Heights().Text - text);
        AssertEqual("the height returns before the other limit", Heights(), (keys, text));
        Drag(2000);
        AssertEqual("dragging to the bottom keeps one line of text", (Heights().Text, NativeMethods.IsWindowVisible(window.TextEdit)), (LineHeight + 2, true));
        Drag(Heights().Text - text);
        AssertEqual("the original height returns", Heights(), (keys, text));

        // The text keeps its part of the window.
        NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 700, 800, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        AssertEqual("a higher window shares the new space", Math.Abs(Heights().Text - (text + 100)) <= 1, true);
        NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 700, 500, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        AssertEqual("the previous size has the previous heights", Heights(), (keys, text));

        DoubleClick();
        AssertEqual("a double click changes nothing", (Heights(), NativeMethods.IsWindowVisible(window.TextEdit)), ((keys, text), true));
        AssertEqual("the button is on while the text is shown", IsButtonOn(), true);
        AssertFocusOrder("shown", window.FieldsPane.Hwnd, window.TextButton, window.TextEdit);

        ClickButton();
        AssertEqual("the button hides the text", (NativeMethods.IsWindowVisible(window.TextEdit), IsButtonOn()), (false, false));
        AssertEqual("the keys use the space", Heights().Keys, keys + text + Margin);
        AssertFocusOrder("hidden", window.FieldsPane.Hwnd, window.TextButton);
        Drag(-100);
        AssertEqual("the bar does not move while the text is hidden", (Heights().Keys, NativeMethods.IsWindowVisible(window.TextEdit)), (keys + text + Margin, false));

        NativeMethods.SetFocus(window.TextButton);
        NativeMethods.SendMessageW(window.Hwnd, NativeMethods.WM_ACTIVATE, new IntPtr(NativeMethods.WA_INACTIVE), IntPtr.Zero);
        NativeMethods.SetFocus(window.Hwnd);
        AssertEqual("the button has the focus again when the window returns", NativeMethods.GetFocus(), window.TextButton);

        ClickButton();
        AssertEqual("the button shows the text again", (NativeMethods.IsWindowVisible(window.TextEdit), IsButtonOn()), (true, true));
        AssertEqual("the text has the previous height", Heights(), (keys, text));

        // Focus on the text is visible around it.
        uint unfocused = FramePixel();
        NativeMethods.SetFocus(window.TextButton);
        PressTab(window.TextButton);
        AssertEqual("Tab shows the focus of the text", (NativeMethods.GetFocus(), FramePixel()), (window.TextEdit, (uint)AppTheme.FocusColor));
        NativeMethods.SetFocus(window.FieldsPane.Hwnd);
        AssertEqual("the text without the focus", FramePixel(), unfocused);

        // The previous drawing would stay in the wrong place while the user resizes the window.
        int paints = 0;
        NativeMethods.SubclassProc countPaints = (hwnd, message, wParam, lParam, _, _) =>
        {
            paints += message == NativeMethods.WM_PAINT ? 1 : 0;
            return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
        };
        foreach (IntPtr part in new[] { window.FieldsPane.Hwnd, window.TextButton, window.TextEdit })
        {
            paints = 0;
            NativeMethods.SetWindowSubclass(part, countPaints, 99, 0);
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 640, 500, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            AssertEqual("resizing the window paints it at once", paints > 0, true);
            NativeMethods.RemoveWindowSubclass(part, countPaints, 99);
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 700, 500, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }

        GC.KeepAlive(countPaints);

        // One key and one line of text stay visible in any height.
        NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 700, 60, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        Drag(0);
        AssertEqual("the lowest window", Heights(), (window.FieldsPane.MinimumHeightForOneDataLine, LineHeight + 2));

        // Windows can report a move in the same place after a click.
        NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 700, 140, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        (int Keys, int Text) low = Heights();
        Drag(0);
        AssertEqual("a click in a low window changes nothing", (Heights(), NativeMethods.IsWindowVisible(window.TextEdit)), (low, true));

        NativeMethods.SendMessageW(window.TextButton, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_ESCAPE), IntPtr.Zero);
        AssertEqual("Esc on the button closes the details", PeekMessageW(out _, window.Hwnd,
            NativeMethods.WM_CLOSE, NativeMethods.WM_CLOSE, removeMessage: 1), true);

        bool IsButtonOn() => NativeMethods.SendMessageW(window.TextButton, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero) == new IntPtr(1);

        uint FramePixel()
        {
            NativeMethods.UpdateWindow(window.Hwnd);
            NativeMethods.GetWindowRect(window.TextEdit, out NativeMethods.RECT edit);
            NativeMethods.POINT point = new() { x = edit.left - 1, y = edit.top + 5 };
            NativeMethods.ScreenToClient(window.Hwnd, ref point);
            IntPtr hdc = NativeMethods.GetDC(window.Hwnd);
            uint pixel = GetPixel(hdc, point.x, point.y);
            NativeMethods.ReleaseDC(window.Hwnd, hdc);
            return pixel;
        }

        void ClickButton()
        {
            NativeMethods.SendMessageW(window.TextButton, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            WaitForTablePane(window.FieldsPane);
        }

        // Shift pressed on the real keyboard would move the focus to the other side.
        static void PressTab(IntPtr control) => WithModifiers(control: false, alt: false, shift: false, () =>
            NativeMethods.SendMessageW(control, NativeMethods.WM_KEYDOWN, new IntPtr(NativeMethods.VK_TAB), IntPtr.Zero));

        void AssertFocusOrder(string name, params IntPtr[] order)
        {
            NativeMethods.SetFocus(order[0]);
            for (int i = 1; i <= order.Length; i++)
            {
                PressTab(NativeMethods.GetFocus());
                AssertEqual($"{name}: Tab {i}", NativeMethods.GetFocus(), order[i % order.Length]);
            }
        }

        // The keys end where the divider starts.
        int DividerY()
        {
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT fields);
            NativeMethods.POINT point = new() { y = fields.bottom };
            NativeMethods.ScreenToClient(window.Hwnd, ref point);
            return point.y + (Gap / 2);
        }

        (int Keys, int Text) Heights()
        {
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT fields);
            NativeMethods.GetWindowRect(window.TextEdit, out NativeMethods.RECT edit);
            if (NativeMethods.IsWindowVisible(window.TextEdit))
            {
                AssertEqual("the space between the keys and the text", edit.top - fields.bottom, Gap);
            }

            return (fields.bottom - fields.top, edit.bottom - edit.top);
        }

        void Drag(int distance)
        {
            int y = DividerY();
            Send(NativeMethods.WM_LBUTTONDOWN, y);
            Send(NativeMethods.WM_MOUSEMOVE, y + (distance / 2));
            Send(NativeMethods.WM_MOUSEMOVE, y + distance);
            Send(NativeMethods.WM_LBUTTONUP, y + distance);
        }

        void Move(int from, int distance) => Send(NativeMethods.WM_MOUSEMOVE, DividerY() + from + distance);

        void DoubleClick()
        {
            int y = DividerY();
            Send(NativeMethods.WM_LBUTTONDOWN, y);
            Send(NativeMethods.WM_LBUTTONUP, y);
            Send(NativeMethods.WM_LBUTTONDBLCLK, y);
            Send(NativeMethods.WM_LBUTTONUP, y);
        }

        void Send(int message, int y)
        {
            NativeMethods.SendMessageW(window.Hwnd, (uint)message, IntPtr.Zero, new IntPtr((y << 16) | 200));
            WaitForTablePane(window.FieldsPane);
        }
    }

    // The horizontal bar takes the place of a key. It only appears when the window cannot grow with its columns.
    private static void RunRowDetailsBars()
    {
        const int LineHeight = 16;
        const int CharWidth = 8;
        const int Lines = 10;
        int[] longKeys = [0, 11, 19, 20, 42];
        string text = string.Join("\r\n",
        [
            .. longKeys.Select(longKey => string.Concat(Enumerable.Range(1, 42).Select(key => $"{key}={(key == longKey ? new string('y', 50) : "v" + key)}|"))),
            .. new[] { Lines, Lines + 1 }.Select(count => string.Concat(Enumerable.Range(1, count).Select(key => $"{key}={new string('z', 20)}|")))
        ]);
        using TableProjectedViewport table = TableViewport(MemorySource(text), TableRule("1"));
        table.ReadFromPercentage(0d, 10);
        ViewportRowSelectionKey[] rows = [.. table.CurrentRowSelectionKeys];
        DisplayParserRule rule = TableRule("1");
        rule.Stages[^1].ColumnDefinitions = "1\n  v1=First";
        using TableProjectedViewport described = TableViewport(MemorySource(text), rule);
        described.ReadFromPercentage(0d, 10);

        // On a hidden desktop, Windows waits two seconds to focus a window after the active one is destroyed.
        var windows = new List<RowDetailsWindow>();

        // The keys arrive one by one, or all of them before the first row is read.
        foreach (bool atOnce in new[] { false, true })
        {
            foreach ((string name, int longKey, int key, bool control, bool alt, int times, (int, int, int) narrow, (int, int, int) automatic) in new[]
            {
                ("one Down", 11, NativeMethods.VK_DOWN, false, false, 1, (3, 11, 11), (2, 11, 11)),
                ("three Downs", 11, NativeMethods.VK_DOWN, false, false, 3, (5, 13, 13), (4, 13, 13)),
                ("one Page Down", 20, NativeMethods.VK_NEXT, false, false, 1, (12, 20, 20), (11, 20, 20)),
                ("three Page Downs", 20, NativeMethods.VK_NEXT, false, false, 3, (30, 38, 38), (31, 40, 40)),
                ("Ctrl+End", 42, NativeMethods.VK_END, true, false, 1, (34, 42, 42), (33, 42, 42)),
                ("Alt+Ctrl+End", 42, NativeMethods.VK_END, true, true, 1, (34, 42, 10), (33, 42, 10))
            })
            {
                foreach (bool isNarrow in new[] { true, false })
                {
                    RowDetailsWindow window = Open(isNarrow, longKey);
                    Select(window, 10);
                    AssertEqual("ten keys at first", View(window), (1, 10, 10));
                    WithModifiers(control, alt, shift: false, () =>
                    {
                        for (int i = 0; i < times; i++)
                        {
                            Press(window, key, alt);
                            if (!atOnce)
                            {
                                WaitForTablePane(window.FieldsPane);
                            }
                        }

                        WaitForTablePane(window.FieldsPane);
                    });
                    string label = $"{name}, {(isNarrow ? "narrow" : "automatic")} window, {(atOnce ? "all at once" : "one by one")}";
                    AssertEqual(label, View(window), isNarrow ? narrow : automatic);
                    AssertEqual(label + ": bars", Bars(window), (true, isNarrow));
                }
            }
        }

        // Scrolling can hide the selected cell, and the horizontal bar does not bring it back.
        {
            RowDetailsWindow window = Open(isNarrow: true, longKey: 19, described);
            Scroll(window, NativeMethods.SB_BOTTOM);
            AssertEqual("the end of the bar", View(window), (33, 42, 0));
            for (int top = 32; top >= 20; top--)
            {
                Scroll(window, NativeMethods.SB_LINEUP);
            }

            Select(window, 28, DescriptionStart(window));
            AssertEqual("the long value is above the visible keys", (View(window), Bars(window), IsDescriptionVisible(window)), ((20, 29, 28), (true, false), true));
            Scroll(window, NativeMethods.SB_LINEUP);
            AssertEqual("scrolling to the long value", (View(window), Bars(window), IsDescriptionVisible(window)), ((19, 27, 28), (true, true), false));
        }

        // The window can change while the next key is read.
        foreach ((string name, int lines, (int, int, int) expected) in new[] { ("lower", 8, (6, 13, 13)), ("higher", 14, (2, 15, 13)) })
        {
            RowDetailsWindow window = Open(isNarrow: true, longKey: 0);
            Select(window, 10);
            WithModifiers(control: false, alt: false, shift: false, () =>
            {
                for (int i = 0; i < 3; i++)
                {
                    Press(window, NativeMethods.VK_DOWN, alt: false);
                }
            });

            SetLines(window, lines);
            WaitForTablePane(window.FieldsPane);
            AssertEqual($"a {name} window while three keys wait", View(window), expected);
        }

        {
            RowDetailsWindow window = Open(isNarrow: true, longKey: 0);
            Select(window, 10);
            WithModifiers(control: true, alt: false, shift: false, () => Press(window, NativeMethods.VK_END, alt: false));
            SetLines(window, 4);
            WaitForTablePane(window.FieldsPane);
            AssertEqual("a lower window while the last key is read", View(window), (39, 42, 42));
        }

        // A longer value moves the next column to the side, and the selected cell must stay visible.
        foreach ((string name, int longKey, int key, bool control, (int, int, int) expected) in new[]
        {
            ("Down", 11, NativeMethods.VK_DOWN, false, (3, 11, 11)),
            ("Page Down", 20, NativeMethods.VK_NEXT, false, (12, 20, 20)),
            ("Ctrl+End", 42, NativeMethods.VK_END, true, (34, 42, 42))
        })
        {
            RowDetailsWindow window = Open(isNarrow: true, longKey, described);
            Select(window, 10, DescriptionStart(window));
            WithModifiers(control, alt: false, shift: false, () => Press(window, key, alt: false));
            WaitForTablePane(window.FieldsPane);
            AssertEqual($"{name} in the description", (View(window), IsDescriptionVisible(window)), (expected, true));
        }

        // The user can also scroll to the side while the next key is read, and that wins.
        foreach (bool scrolls in new[] { false, true })
        {
            RowDetailsWindow window = Open(isNarrow: true, longKey: 11, described);
            SetSize(window, window.FittedWidth - (6 * CharWidth), Height(window));
            SetLines(window, Lines + 1);
            WaitForTablePane(window.FieldsPane);
            ScrollToSide(window, NativeMethods.SB_RIGHT);
            Select(window, 10, DescriptionStart(window));
            AssertEqual("the description needs the horizontal bar", (View(window), Bars(window), IsDescriptionVisible(window)), ((1, 10, 10), (true, true), true));
            WithModifiers(control: false, alt: false, shift: false, () => Press(window, NativeMethods.VK_DOWN, alt: false));
            if (scrolls)
            {
                ScrollToSide(window, NativeMethods.SB_LEFT);
            }

            WaitForTablePane(window.FieldsPane);
            AssertEqual($"scrolling to the side while a key waits: {scrolls}", (View(window), IsDescriptionVisible(window)), ((2, 11, 11), !scrolls));
            AssertEqual("the start of the columns", window.FieldsPane.CaptureSessionView()!.HorizontalOffset == 0, scrolls);
        }

        // One bar must not stay only because the other one takes its place.
        {
            RowDetailsWindow window = Create(longKeys.Length);
            SetSize(window, window.FittedWidth - CharWidth, Height(window));
            foreach (int extra in new[] { 0, 1, 0 })
            {
                Show(window, longKeys.Length + extra);
                AssertEqual($"a row with {Lines + extra} keys", (View(window), Bars(window)), extra == 0 ? ((1, 10, 0), (false, false)) : ((1, 9, 0), (true, true)));
            }

            Show(window, longKeys.Length);
            (int width, int height) = (window.FittedWidth, Height(window));
            foreach (int x in new[] { -5, -3, -2, -1, 0, 1 })
            {
                foreach (int y in new[] { -2, -1, 0, 1, 2 })
                {
                    var states = new List<((int, int, int), (bool, bool))>();
                    foreach (int distance in new[] { -100, 100 })
                    {
                        SetSize(window, width + distance, height + distance);
                        SetSize(window, width + (x * CharWidth), height + (y * LineHeight));
                        states.Add((View(window), Bars(window)));
                    }

                    AssertEqual($"the size {x} {y} does not depend on the previous one", states[0], states[1]);
                }
            }
        }

        windows.ForEach(window => window.Dispose());

        // The user chose the width of a narrow window, so it does not grow.
        RowDetailsWindow Open(bool isNarrow, int longKey, TableProjectedViewport? source = null)
        {
            RowDetailsWindow window = Create(Array.IndexOf(longKeys, longKey), source);
            if (isNarrow)
            {
                SetSize(window, window.FittedWidth + CharWidth, Height(window));
            }

            return window;
        }

        // The window opens with room for ten keys and half of a line.
        RowDetailsWindow Create(int row, TableProjectedViewport? source = null)
        {
            var window = new RowDetailsWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, CharWidth, _ => { }) { TextHidden = true };
            windows.Add(window);
            window.Create(IntPtr.Zero, new NativeMethods.RECT { left = 100, top = 100, right = 800, bottom = 600 });
            SetLines(window, Lines);
            window.Update(source ?? table, rows[row], fileVersion: 0);
            window.Open(new NativeMethods.RECT { left = 100, top = 100, right = 100 + window.FittedWidth, bottom = 100 + Height(window) });
            WaitForTablePane(window.FieldsPane);
            return window;
        }

        void Show(RowDetailsWindow window, int row)
        {
            window.Update(table, rows[row], fileVersion: 0);
            WaitForTablePane(window.FieldsPane);
        }

        static void SetLines(RowDetailsWindow window, int lines)
        {
            NativeMethods.GetWindowRect(window.Hwnd, out NativeMethods.RECT bounds);
            NativeMethods.GetWindowRect(window.FieldsPane.Hwnd, out NativeMethods.RECT keys);
            int height = ((lines + 1) * LineHeight) + (LineHeight / 2) + (2 * NativeMethods.GetSystemMetrics(NativeMethods.SM_CYBORDER));
            Resize(window, bounds.right - bounds.left, bounds.bottom - bounds.top + height - (keys.bottom - keys.top));
        }

        static void SetSize(RowDetailsWindow window, int width, int height)
        {
            Resize(window, width, height);
            WaitForTablePane(window.FieldsPane);
        }

        static void Resize(RowDetailsWindow window, int width, int height) =>
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, width, height, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

        static int Height(RowDetailsWindow window)
        {
            NativeMethods.GetWindowRect(window.Hwnd, out NativeMethods.RECT bounds);
            return bounds.bottom - bounds.top;
        }

        static void Press(RowDetailsWindow window, int key, bool alt) => NativeMethods.SendMessageW(
            window.FieldsPane.Hwnd, (uint)(alt ? NativeMethods.WM_SYSKEYDOWN : NativeMethods.WM_KEYDOWN), new IntPtr(key), IntPtr.Zero);

        static void Scroll(RowDetailsWindow window, int command)
        {
            NativeMethods.SendMessageW(window.FieldsPane.Hwnd, NativeMethods.WM_VSCROLL, new IntPtr(command), IntPtr.Zero);
            WaitForTablePane(window.FieldsPane);
        }

        static void Select(RowDetailsWindow window, int key, int column = 2)
        {
            int line = key - View(window).First + 1;
            IntPtr point = new((((line * LineHeight) + (LineHeight / 2)) << 16) | (CharWidth * (column + 1)));
            WithModifiers(control: false, alt: false, shift: false, () =>
            {
                NativeMethods.SendMessageW(window.FieldsPane.Hwnd, NativeMethods.WM_LBUTTONDOWN, new IntPtr(1), point);
                NativeMethods.SendMessageW(window.FieldsPane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
            });
        }

        // The first and the last visible key, and the selected one or 0.
        static (int First, int Last, int Selected) View(RowDetailsWindow window)
        {
            ViewportPaneWindow pane = window.FieldsPane;
            NativeMethods.GetClientRect(pane.Hwnd, out NativeMethods.RECT client);
            AssertEqual("the lines of the pane", pane.VisibleDataLineCount, (client.bottom / LineHeight) - 1);
            int[] keys = [.. ((IColumnViewportReader)pane.Reader!).CurrentCells.Take(pane.VisibleDataLineCount).Select(cells => int.Parse(cells[1]))];
            if (Bars(window).Vertical)
            {
                NativeMethods.SCROLLINFO info = new() { cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(), fMask = NativeMethods.SIF_POS };
                NativeMethods.GetScrollInfo(pane.Hwnd, NativeMethods.SB_VERT, ref info);
                AssertEqual("the vertical bar is at the first visible key", info.nPos + 1, keys[0]);
            }

            return (keys[0], keys[^1], pane.HasSelection ? (int)(pane.FocusedRow!.Value.StartOffset / 10) + 1 : 0);
        }

        static void ScrollToSide(RowDetailsWindow window, int command) =>
            NativeMethods.SendMessageW(window.FieldsPane.Hwnd, NativeMethods.WM_HSCROLL, new IntPtr(command), IntPtr.Zero);

        // The first character of the description in the pane, after the empty column at the left.
        static int DescriptionStart(RowDetailsWindow window)
        {
            SavedViewportState view = window.FieldsPane.CaptureSessionView()!;
            return view.ColumnWidths![..^1].Sum() - view.HorizontalOffset;
        }

        static bool IsDescriptionVisible(RowDetailsWindow window)
        {
            int[] widths = window.FieldsPane.CaptureSessionView()!.ColumnWidths!;
            NativeMethods.GetClientRect(window.FieldsPane.Hwnd, out NativeMethods.RECT client);
            int start = DescriptionStart(window);
            return start >= widths[0] && start + widths[^1] <= client.right / CharWidth;
        }

        static (bool Vertical, bool Horizontal) Bars(RowDetailsWindow window)
        {
            IntPtr pane = window.FieldsPane.Hwnd;
            long style = NativeMethods.GetWindowLongPtrW(pane, NativeMethods.GWL_STYLE).ToInt64();
            (bool vertical, bool horizontal) = ((style & NativeMethods.WS_VSCROLL) != 0, (style & NativeMethods.WS_HSCROLL) != 0);
            if (horizontal)
            {
                NativeMethods.SCROLLINFO info = new() { cbSize = (uint)Marshal.SizeOf<NativeMethods.SCROLLINFO>(), fMask = NativeMethods.SIF_PAGE };
                NativeMethods.GetScrollInfo(pane, NativeMethods.SB_HORZ, ref info);
                NativeMethods.GetClientRect(pane, out NativeMethods.RECT client);
                AssertEqual("the horizontal bar can show every column", (int)info.nPage, (client.right / CharWidth) - window.FieldsPane.CaptureSessionView()!.ColumnWidths![0]);
            }

            return (vertical, horizontal);
        }
    }

    // The complete text under the keys: long records, copying, colors, keys and the mouse.
    private static void RunRowDetailsText()
    {
        const uint GetZoom = NativeMethods.WM_USER + 224;
        const uint UseMouseMessages = NativeMethods.WM_USER + 275;
        DisplayParserRule rule = TableRule("35", new DisplayParserStage { Mode = DisplayParserMode.RegexReplace, Rule = ";", Template = @"\r\n" });
        string special = "35=D|58=a\u0001b\u000Bc\u0007d\u2028e\uFFFC|;\u00E9\uD83D\uDE00;last|";
        string manyLines = "35=A|" + string.Concat(Enumerable.Range(0, 200).Select(i => $";line {i}"));
        string longValue = "35=B|58=" + string.Concat(Enumerable.Repeat("12345678\u0001", 220_000)) + "|";
        string longAccents = "35=C|58=" + string.Concat(Enumerable.Repeat("informa\u00E7\u00E3o|", 90_000));
        using TableProjectedViewport table = TableViewport(MemorySource(string.Join("\r\n", special, manyLines, longValue, longAccents, manyLines.Replace("line", "text"))), rule);
        table.ReadFromPercentage(0d, 10);
        List<string> copied = [];
        IntPtr font = (IntPtr)typeof(ViewerWindow).GetMethod("CreateContentFont", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [NativeMethods.FW_NORMAL, false])!;
        NativeMethods.RECT bounds = new() { left = 100, top = 100, right = 700, bottom = 600 };
        using var window = new RowDetailsWindow(font, 16, 8, _ => { },
            text => { copied.Add(text); return true; });
        window.Create(IntPtr.Zero, bounds);
        window.ShowWithoutActivating();
        IntPtr edit = window.TextEdit;
        NativeMethods.SetFocus(edit);

        // A line break is one position of the control, and the positions of the other characters are the same.
        Show(0);
        string complete = special.Replace(";", "\r\n");
        int first = complete.IndexOf("e\uFFFC", StringComparison.Ordinal);
        int last = complete.IndexOf("ast|", StringComparison.Ordinal) - 2;
        string part = complete[first..(last + 2)];
        foreach ((string name, Action copy) in new (string, Action)[]
        {
            ("Ctrl+C", () => Press(NativeMethods.VK_C, control: true)),
            ("Ctrl+Insert", () => Press(NativeMethods.VK_INSERT, control: true)),
            ("the copy message", () => NativeMethods.SendMessageW(edit, NativeMethods.WM_COPY, IntPtr.Zero, IntPtr.Zero))
        })
        {
            Press(NativeMethods.VK_A, control: true);
            AssertCopy(name + " copies the original text", copy, complete);
            Select(first, last);
            AssertCopy(name + " copies a part of the text", copy, part);
            Select(first, first);
            copied.Clear();
            copy();
            AssertEqual(name + " without a selection copies nothing", copied.Count, 0);
        }

        // Only the keys that move in the text have an effect.
        Select(0, 0);
        Press(NativeMethods.VK_RIGHT, shift: true);
        AssertEqual("Shift+Right selects", Selection(), (0, 1));
        string shown = Text();
        foreach (int message in new[] { NativeMethods.WM_KEYDOWN, NativeMethods.WM_CHAR })
        {
            NativeMethods.SendMessageW(edit, (uint)message, new IntPtr(message == NativeMethods.WM_CHAR ? 'x' : NativeMethods.VK_DELETE), IntPtr.Zero);
        }

        AssertEqual("the text cannot be edited", Text(), shown);

        // The mouse selects, also from inside a selection, and does not change the size of the text.
        NativeMethods.SendMessageW(edit, UseMouseMessages, new IntPtr(0x20000000), new IntPtr(0x20000000));
        Select(0, 7);
        Drag(12, 60);
        (int start, int end) = Selection();
        AssertEqual("dragging a selected text selects again", start > 0 && start < end, true);
        NativeMethods.SendMessageW(edit, NativeMethods.WM_MOUSEWHEEL, new IntPtr((NativeMethods.WHEEL_DELTA << 16) | NativeMethods.MK_CONTROL), IntPtr.Zero);
        NativeMethods.SendMessageW(edit, GetZoom, out int numerator, out int denominator);
        AssertEqual("Ctrl and the wheel keep the size of the text", numerator, denominator);

        // Selecting everything and changing the theme keep the position. Another row starts at its first line.
        Show(1);
        NativeMethods.SendMessageW(edit, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_PAGEDOWN), IntPtr.Zero);
        int line = FirstLine();
        AssertEqual("the text scrolls", line > 0, true);
        Press(NativeMethods.VK_A, control: true);
        AssertEqual("Ctrl+A does not scroll", FirstLine(), line);
        Select(line * 9, (line * 9) + 20);
        (int, int) selected = Selection();
        try
        {
            AssertColors("the text has the color of the theme");
            ApplyTheme(ThemeSettingsStore.LightDefinition, window.Hwnd);
            AssertColors("an open window has the new color");
            AssertEqual("the new theme keeps the selection", Selection(), selected);
            AssertEqual("the new theme does not scroll", FirstLine(), line);
            Show(0);
            AssertColors("another row has the new color");
        }
        finally
        {
            ApplyTheme(ThemeSettingsStore.DefaultDefinition, window.Hwnd);
        }

        Show(1);
        NativeMethods.SetFocus(window.FieldsPane.Hwnd);
        NativeMethods.SendMessageW(edit, NativeMethods.WM_VSCROLL, new IntPtr(NativeMethods.SB_BOTTOM), IntPtr.Zero);
        Show(4);
        AssertEqual("a row starts at its first line", FirstLine(), 0);
        NativeMethods.SetFocus(edit);

        // The first row has an emoji. After one, some ways of showing a long text stay slow.
        foreach (int row in new[] { 2, 3 })
        {
            Show(0);
            var time = Stopwatch.StartNew();
            Show(row);
            Press(NativeMethods.VK_A, control: true);
            NativeMethods.SetWindowPos(window.Hwnd, IntPtr.Zero, 100, 100, 560, 500, NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
            NativeMethods.UpdateWindow(edit);
            AssertEqual($"long row {row} is shown quickly, took {time.ElapsedMilliseconds} ms", time.ElapsedMilliseconds < 5_000, true);
            AssertCopy($"long row {row} is copied", () => Press(NativeMethods.VK_C, control: true), row == 2 ? longValue : longAccents);
        }

        window.Dispose();
        NativeMethods.DeleteObject(font);

        void Show(int row) => window.Update(table, table.CurrentRowSelectionKeys[row], fileVersion: 0);

        void AssertCopy(string label, Action copy, string expected)
        {
            copied.Clear();
            copy();
            AssertEqual(label + ": times", copied.Count, 1);
            AssertEqual(label, copied[0] == expected, true);
        }

        void AssertColors(string label) => AssertEqual(label, RichTextColor(edit), AppTheme.TextColor);

        void Press(int key, bool control = false, bool shift = false) => WithModifiers(control, alt: false, shift, () =>
            NativeMethods.SendMessageW(edit, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero));

        void Drag(int from, int to)
        {
            NativeMethods.SendMessageW(edit, NativeMethods.WM_LBUTTONDOWN, new IntPtr(1), Point(from));
            for (int x = from; x <= to; x += 4)
            {
                NativeMethods.SendMessageW(edit, NativeMethods.WM_MOUSEMOVE, new IntPtr(1), Point(x));
            }

            NativeMethods.SendMessageW(edit, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, Point(to));

            static IntPtr Point(int x) => new((8 << 16) | x);
        }

        void Select(int start, int end) => NativeMethods.SendMessageW(edit, NativeMethods.EM_SETSEL, new IntPtr(start), new IntPtr(end));

        (int Start, int End) Selection()
        {
            NativeMethods.SendMessageW(edit, NativeMethods.EM_GETSEL, out int start, out int end);
            return (start, end);
        }

        int FirstLine() => NativeMethods.SendMessageW(edit, NativeMethods.EM_GETFIRSTVISIBLELINE, IntPtr.Zero, IntPtr.Zero).ToInt32();

        string Text()
        {
            var buffer = new StringBuilder(4096);
            NativeMethods.GetWindowTextW(edit, buffer, buffer.Capacity);
            return buffer.ToString();
        }
    }

    private static int RichTextColor(IntPtr edit)
    {
        const uint GetCharacterFormat = NativeMethods.WM_USER + 58;
        NativeMethods.CHARFORMATW format = new() { cbSize = (uint)Marshal.SizeOf<NativeMethods.CHARFORMATW>(), szFaceName = "" };
        NativeMethods.SendMessageW(edit, GetCharacterFormat, new IntPtr(NativeMethods.SCF_SELECTION), ref format);
        return format.crTextColor;
    }

    private static void ApplyTheme(ThemeDefinition definition, IntPtr window)
    {
        using AppTheme.PreparedThemeResources theme = AppTheme.PrepareDefinition(definition);
        AppTheme.ApplyPreparedPalette(theme, [window]);
    }
}
