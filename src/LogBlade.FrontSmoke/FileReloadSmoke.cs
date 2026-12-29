using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

internal static partial class Program
{
    private static void RunFileReload(string tempRoot)
    {
        const int LineHeight = 16;
        const int LineCount = 80;
        string path = Path.Combine(tempRoot, "file-reload.log");
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 1000, 300, IntPtr.Zero, IntPtr.Zero, module, IntPtr.Zero);
        AssertEqual("reload host created", host != IntPtr.Zero, true);
        try
        {
            foreach (bool table in new[] { false, true })
            {
                TestCopy(table);
                TestScrollDuringReload(table);
                TestJumpToEnd(table);
                TestSelectToEnd(table);
                TestScrollUpFromEnd(table);
                TestShorterFile(table);
            }
        }
        finally
        {
            NativeMethods.DestroyWindow(host);
        }

        void TestCopy(bool table) => WithPane(table, "copy", (pane, name, copied) =>
        {
            Click(pane, row: 1);
            Press(pane, NativeMethods.VK_C, control: true);
            AssertEqual(name + "the selected row is copied", copied()?.EndsWith(Line("A", 1)), true);

            // The old position of the row is now inside "835=".
            Write([Line("A", 0)[1..], "8" + Line("B", 1), Line("A", 2)]);
            Reload(pane);
            Press(pane, NativeMethods.VK_C, control: true);
            AssertEqual(name + "a part of another row is not copied", copied(), null);
        });

        void TestScrollDuringReload(bool table) => WithPane(table, "scroll during a reload", (pane, name, _) =>
        {
            Write(Lines("B"));
            pane.QueueTailRefreshIfAtEnd();
            Press(pane, NativeMethods.VK_DOWN, alt: true);
            WaitForTablePane(pane);
            AssertSequence(name + "every row shows the new content", pane.Reader!.CurrentRows,
                [.. Lines("B").Skip(1).Take(pane.Reader.CurrentRows.Count)]);

            AppendLines("LAST", 1);
            pane.QueueTailRefreshIfAtEnd();
            Press(pane, NativeMethods.VK_DOWN, alt: true);
            WaitForTablePane(pane);
            JumpToEnd(pane);
            WaitForTablePane(pane);
            AssertEqual(name + "the added row can be reached", pane.Reader!.CurrentRows[^1], Line("LAST", 0));
        });

        void TestJumpToEnd(bool table)
        {
            WithPane(table, "jump before the reload", (pane, name, _) =>
            {
                AppendLines("NEW", 1);
                pane.QueueTailRefreshIfAtEnd();
                JumpToEnd(pane);
                WaitForTablePane(pane);
                AssertAtEnd(pane, name + "the first jump shows the added row", Line("NEW", 0));
                AppendLines("NEXT", 1);
                Reload(pane);
                AssertAtEnd(pane, name + "the end is followed", Line("NEXT", 0));
            });
            WithPane(table, "change during the jump", (pane, name, _) =>
            {
                JumpToEnd(pane);
                WaitForViewportResult(pane);
                AppendLines("NEW", 1);
                pane.QueueTailRefreshIfAtEnd();
                WaitForTablePane(pane);
                AssertAtEnd(pane, name + "the added row is shown", Line("NEW", 0));
            });
        }

        void TestSelectToEnd(bool table)
        {
            foreach (bool notified in new[] { true, false })
            {
                string when = notified ? "before the reload" : "before the notification";
                WithPane(table, "Ctrl+End " + when, (pane, name, copied) =>
                {
                    Change(pane, notified);
                    Press(pane, NativeMethods.VK_END, control: true);
                    Press(pane, NativeMethods.VK_C, control: true);
                    WaitForTablePane(pane);
                    AssertCopied(name + "a queued copy gets the added row", copied(), 1, "NEW14");
                    Reload(pane);
                    AssertAtEnd(pane, name + "the added row is shown", Line("NEW", 14));
                    Press(pane, NativeMethods.VK_C, control: true);
                    AssertCopied(name + "the added row stays selected", copied(), 1, "NEW14");
                });
                WithPane(table, "Ctrl+Shift+End " + when, (pane, name, copied) =>
                {
                    Change(pane, notified);
                    Press(pane, NativeMethods.VK_END, control: true, shift: true);
                    WaitForTablePane(pane);
                    Press(pane, NativeMethods.VK_C, control: true);
                    AssertCopied(name + "every row is copied", copied(), LineCount + 15, "NEW14");
                });
            }

            WithPane(table, "Ctrl+Alt+End before the reload", (pane, name, copied) =>
            {
                Change(pane, notified: true);
                JumpToEnd(pane);
                WaitForTablePane(pane);
                Press(pane, NativeMethods.VK_C, control: true);
                AssertCopied(name + "the selection does not change", copied(), 1, "A0");
            });
            WithPane(table, "Ctrl+End in a shorter file", (pane, name, copied) =>
            {
                Write([.. Lines("A").Take(LineCount / 2)]);
                pane.QueueTailRefreshIfAtEnd();
                Press(pane, NativeMethods.VK_END, control: true);
                WaitForTablePane(pane);
                Press(pane, NativeMethods.VK_C, control: true);
                AssertCopied(name + "the last row is copied", copied(), 1, $"A{(LineCount / 2) - 1}");
            });

            void Change(ViewportPaneWindow pane, bool notified)
            {
                Click(pane, row: 0);
                AppendLines("NEW", 15);
                if (notified)
                {
                    pane.QueueTailRefreshIfAtEnd();
                }
            }

            // In the table, Ctrl+End selects one cell, so only its value is copied.
            static void AssertCopied(string name, string? text, int rows, string lastValue)
            {
                string[] lines = (text ?? string.Empty).Split("\r\n");
                AssertEqual(name + ": rows", lines.Length, rows);
                AssertEqual($"{name}: last row [{lines[^1]}] has {lastValue}", lines[^1].Contains(lastValue), true);
            }
        }

        void TestScrollUpFromEnd(bool table)
        {
            foreach (int rows in new[] { 1, 2 })
            {
                foreach (bool beforeReload in new[] { false, true })
                {
                    string scenario = $"{rows} rows up {(beforeReload ? "before the reload" : "after the reload")}";
                    WithPane(table, scenario, (pane, name, _) =>
                    {
                        JumpToEnd(pane);
                        WaitForTablePane(pane);
                        int first = LineCount - pane.Reader!.CurrentRows.Count - rows;
                        if (beforeReload)
                        {
                            AppendLines("NEW", 10);
                            pane.QueueTailRefreshIfAtEnd();
                        }

                        for (int i = 0; i < rows; i++)
                        {
                            Press(pane, NativeMethods.VK_UP, alt: true);
                        }

                        WaitForTablePane(pane);
                        AssertEqual(name + "first row", pane.Reader!.CurrentRows[0], Line("A", first));
                        for (int change = 0; change < 2; change++)
                        {
                            AppendLines("MORE", 10);
                            Reload(pane);
                            AssertEqual(name + "added rows do not move the screen", pane.Reader!.CurrentRows[0], Line("A", first));
                        }
                    });
                }
            }
        }

        void TestShorterFile(bool table)
        {
            foreach (int rowsAboveEnd in new[] { 0, 1 })
            {
                WithPane(table, $"shorter file, {rowsAboveEnd} rows above the end", (pane, name, _) =>
                {
                    JumpToEnd(pane);
                    WaitForTablePane(pane);
                    int visible = pane.Reader!.CurrentRows.Count;
                    for (int i = 0; i < rowsAboveEnd; i++)
                    {
                        Press(pane, NativeMethods.VK_UP, alt: true);
                        WaitForTablePane(pane);
                    }

                    Write([.. Lines("A").Take(LineCount / 2)]);
                    Reload(pane);
                    AssertEqual(name + "the screen stays full", pane.Reader!.CurrentRows.Count, visible);
                    Write([]);
                    Reload(pane);
                    AssertEqual(name + "an empty file has no rows", pane.Reader!.CurrentRows.Count, 0);
                    Write(Lines("A"));
                    Reload(pane);
                    AssertAtEnd(pane, name + "a file that is written again shows its end", Line("A", LineCount - 1));
                });
            }
        }

        void WithPane(bool table, string scenario, Action<ViewportPaneWindow, string, Func<string?>> test)
        {
            string? text = null;
            Write(Lines("A"));
            using var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), LineHeight, 8,
                clipboardWriter: (value, _) =>
                {
                    text = value;
                    return true;
                }, getClipboardSequence: static () => 0);
            pane.Create(host, module);
            pane.SetBounds(new NativeMethods.RECT { right = 950, bottom = 200 }, visible: true);
            LogContentSource source = LogContentSource.FromFile(path);
            ProjectedViewport reader = table
                ? TableViewport(source, TableRule("35, 55"))
                : new ProjectedViewport(new LogRecordSource(source, Encoding.UTF8, 0), wrapLongLines: true);
            int visible = pane.GetVisibleDataLineCount(reader);
            reader.ReadFromPercentage(0d, visible);
            pane.SetReader(reader, visible);
            test(pane, $"{(table ? "table" : "plain viewer")}, {scenario}: ", () =>
            {
                string? copied = text;
                text = null;
                return copied;
            });
        }

        static string Line(string value, int number) => $"35={value}{number}|55=TEST|";
        static string[] Lines(string value) => [.. Enumerable.Range(0, LineCount).Select(i => Line(value, i))];
        void Write(string[] lines) => File.WriteAllText(path, string.Join("\r\n", lines));
        void AppendLines(string value, int count) =>
            File.AppendAllText(path, string.Concat(Enumerable.Range(0, count).Select(i => "\r\n" + Line(value, i))));

        static void Reload(ViewportPaneWindow pane)
        {
            pane.QueueTailRefreshIfAtEnd();
            WaitForTablePane(pane);
        }

        static void JumpToEnd(ViewportPaneWindow pane) => Press(pane, NativeMethods.VK_END, control: true, alt: true);

        static void AssertAtEnd(ViewportPaneWindow pane, string name, string lastRow)
        {
            AssertEqual(name, pane.Reader!.CurrentRows[^1], lastRow);
            AssertEqual(name + " in the last line", pane.Reader.CurrentRows.Count, pane.GetVisibleDataLineCount(pane.Reader));
        }

        static void Press(ViewportPaneWindow pane, int key, bool control = false, bool alt = false, bool shift = false) =>
            WithModifiers(control, alt, shift, () =>
                NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_KEYDOWN, new IntPtr(key), IntPtr.Zero));

        static void Click(ViewportPaneWindow pane, int row) => WithModifiers(control: false, alt: false, shift: false, () =>
        {
            int line = row + (pane.Reader is TableProjectedViewport ? 1 : 0);
            var point = new IntPtr((((line * LineHeight) + 4) << 16) | 4);
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
            NativeMethods.SendMessageW(pane.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
        });
    }

    // Waits for the read to finish, but leaves its result in the queue.
    private static void WaitForViewportResult(ViewportPaneWindow pane) =>
        AssertEqual("viewport read finished", SpinWait.SpinUntil(
            () => PeekMessageW(out _, pane.Hwnd, NativeMethods.WM_APP_VIEWPORT_COMPLETE, NativeMethods.WM_APP_VIEWPORT_COMPLETE, 0),
            TimeSpan.FromSeconds(5)), true);
}
