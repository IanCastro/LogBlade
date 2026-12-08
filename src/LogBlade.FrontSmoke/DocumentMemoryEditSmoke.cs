using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

internal static partial class Program
{
    private static void RunDocumentMemoryEditQueue()
    {
        const string Original = "alpha\r\nbeta\r\ngamma";
        const string Deleted = "alpha\r\ngamma";
        LogContentSource source = MemorySource(Original);
        var row = new ViewportRowSelectionKey(7, 11, 0);
        var edits = NewQueue(source);

        var deletion = Reserve(MemoryEditKind.Delete);
        Reserve(MemoryEditKind.Append, "added").Ready();
        edits.Drain();
        AssertBytes("append waits behind unresolved delete", edits.Source, Original);
        deletion.Ready([row]);
        edits.Drain();
        AssertBytes("delete then append", edits.Source, Deleted + "\r\nadded");

        edits.ReplaceSource(source);
        Reserve(MemoryEditKind.Append, "added").Ready();
        Reserve(MemoryEditKind.Delete).Ready([row]);
        edits.Drain();
        AssertBytes("append invalidates offsets of a later delete from an old reader", edits.Source, Original + "\r\nadded");

        edits.ReplaceSource(source);
        Reserve(MemoryEditKind.Delete).Ready([row]);
        var copy = new ViewportCopyRequest();
        var append = edits.Reserve(MemoryEditKind.Append, IntPtr.Zero, copy: copy)!;
        append.Ready();
        Reserve(MemoryEditKind.Undo).Ready();
        copy.Complete();
        edits.Drain();
        AssertBytes("undo bound to the canceled append does not undo the delete", edits.Source, Deleted);
        Reserve(MemoryEditKind.Undo).Ready();
        edits.Drain();
        AssertBytes("a new undo still undoes the successful delete", edits.Source, Original);

        Reserve(MemoryEditKind.Append, "first").Ready();
        Reserve(MemoryEditKind.Undo).Ready();
        Reserve(MemoryEditKind.Delete).Ready([row]);
        edits.Drain();
        AssertEqual("undo restores the original source object", ReferenceEquals(edits.Source, source), true);
        AssertBytes("restored bytes do not make the old deletion valid", edits.Source, Original);

        Reserve(MemoryEditKind.Delete).OnPaneCommandsCanceled();
        Reserve(MemoryEditKind.Append, "independent").Ready();
        edits.Drain();
        AssertBytes("canceled first edit releases the next independent edit", edits.Source, Original + "\r\nindependent");

        var canceledDelete = Reserve(MemoryEditKind.Delete);
        var undo = Reserve(MemoryEditKind.Undo);
        canceledDelete.OnPaneCommandsCanceled();
        undo.OnPaneCommandsCanceled();
        edits.Drain();
        AssertBytes("undo bound to a canceled delete leaves the previous edit intact", edits.Source, Original + "\r\nindependent");
        Reserve(MemoryEditKind.Undo).OnPaneCommandsCanceled();
        edits.Drain();
        AssertBytes("canceling pane commands releases an undo with a valid target", edits.Source, Original);

        AssertEqual("file-backed documents do not reserve edits",
            NewQueue(LogContentSource.FromFile("read-only.log")).Reserve(MemoryEditKind.Delete, IntPtr.Zero), null);

        var viewer = new ViewerWindow(source);
        var viewerEdits = ViewerEdits(viewer);
        viewerEdits.Reserve(MemoryEditKind.Append, IntPtr.Zero, "keep me")!.Ready();
        string? newWindowText = null;
        viewer.PasteClipboardText("new window", text => newWindowText = text);
        viewerEdits.Drain();
        AssertEqual("paste dispatches the text to the new window", newWindowText, "new window");
        AssertBytes("paste in another window keeps the original document queue", viewerEdits.Source, Original + "\r\nkeep me");

        var emptyViewer = new ViewerWindow(LogContentSource.FromMemory("Untitled", []));
        var emptyEdits = ViewerEdits(emptyViewer);
        emptyEdits.Reserve(MemoryEditKind.Append, IntPtr.Zero, "discard me")!.Ready();
        emptyViewer.PasteClipboardText("replacement", _ => throw new InvalidOperationException("Expected reuse of the current window"));
        emptyEdits.Drain();
        AssertBytes("paste replacing the document cancels its old queue", emptyEdits.Source, "\uFEFFreplacement");

        RunDocumentEditsWithPanes();

        MemoryDocumentEdits.Request Reserve(MemoryEditKind kind, string? text = null) => edits.Reserve(kind, IntPtr.Zero, text)!;
        static MemoryDocumentEdits NewQueue(LogContentSource content) => new(content, () => { }, () => null, (_, _) => { });
        static MemoryDocumentEdits ViewerEdits(ViewerWindow window) => (MemoryDocumentEdits)typeof(ViewerWindow)
            .GetField("_memoryEdits", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    }

    private static void RunDocumentEditsWithPanes()
    {
        string[] rows = Enumerable.Range(0, 30).Select(i => $"item {i}").ToArray();
        string original = string.Join("\r\n", rows);
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        IntPtr host = NativeMethods.CreateWindowExW(0, "STATIC", string.Empty, NativeMethods.WS_OVERLAPPEDWINDOW,
            -10000, -10000, 400, 240, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        AssertEqual("document queue fixture creates a host", host != IntPtr.Zero, true);
        try
        {
            ViewportPaneWindow log = null!;
            ViewportPaneWindow results = null!;
            string clipboard = "initial clipboard";
            uint clipboardSequence = 1;
            bool clipboardWritable = true;
            bool clipboardOpen = false;
            int clipboardWrites = 0;
            int clipboardCloses = 0;
            Action<string>? beforeClipboardOpen = null;
            List<(MemoryEditKind Kind, LogContentSource Source)> changes = new();
            MemoryDocumentEdits edits = null!;
            edits = new MemoryDocumentEdits(MemorySource(original), () => { }, () => null,
                (kind, _) =>
                {
                    changes.Add((kind, edits.Source));
                    log.SetStatus(string.Empty);
                    results.SetStatus(string.Empty);
                });
            using var logPane = CreatePane(grid: false);
            using var resultsPane = CreatePane(grid: true);
            log = logPane;
            results = resultsPane;

            ResetPanes();
            int page = results.VisibleDataLineCount;
            Press(results, NativeMethods.VK_NEXT);
            Press(results, NativeMethods.VK_DELETE);
            Press(log, NativeMethods.VK_Z, control: true);
            edits.Drain();
            AssertEqual("undo from the log waits for delete in results", changes.Count, 0);
            WaitForDocumentViewport(results);
            edits.Drain();
            AssertEqual("queued delete runs before cross-pane undo", changes.Select(change => change.Kind).SequenceEqual(new[] { MemoryEditKind.Delete, MemoryEditKind.Undo }), true);
            AssertBytes("reader replacement for PgDown preserves delete on the destination row", changes[0].Source,
                string.Join("\r\n", rows.Where((_, i) => i != page)));
            AssertBytes("cross-pane undo restores the document", edits.Source, original);

            ResetPanes();
            Press(results, NativeMethods.VK_NEXT);
            Press(results, NativeMethods.VK_DELETE);
            QueueAppend(log, "tail");
            edits.Drain();
            AssertEqual("append waits for the results viewport", changes.Count, 0);
            WaitForDocumentViewport(results);
            edits.Drain();
            AssertBytes("cross-pane append runs after delete", edits.Source,
                string.Join("\r\n", rows.Where((_, i) => i != page)) + "\r\ntail");

            ResetPanes();
            Press(results, NativeMethods.VK_NEXT);
            Press(results, NativeMethods.VK_DELETE);
            QueueAppend(log, "independent");
            results.SetStatus(string.Empty);
            WaitForDocumentViewport(results);
            edits.Drain();
            AssertBytes("pane cancellation releases an append from another pane", edits.Source, original + "\r\nindependent");

            ResetPanes();
            Press(results, NativeMethods.VK_NEXT);
            QueueAppend(results, "captured");
            ClickSecondRowAndWait();
            edits.Drain();
            AssertBytes("click cancels PgDown but not an append with captured text", edits.Source, original + "\r\ncaptured");

            ResetPanes();
            Press(results, NativeMethods.VK_NEXT);
            Press(results, NativeMethods.VK_DELETE);
            Press(log, NativeMethods.VK_Z, control: true);
            QueueAppend(log, "next edit");
            ClickSecondRowAndWait();
            edits.Drain();
            AssertEqual("click cancels delete waiting on PgDown and its bound undo",
                changes.Select(change => change.Kind).SequenceEqual(new[] { MemoryEditKind.Append }), true);
            AssertBytes("a canceled delete leaves all rows and releases the next edit", edits.Source, original + "\r\nnext edit");

            ResetPanes();
            var blocker = edits.Reserve(MemoryEditKind.Delete, log.Hwnd)!;
            Press(results, NativeMethods.VK_DOWN);
            Press(results, NativeMethods.VK_DELETE);
            ClickSecondRowAndWait();
            blocker.OnPaneCommandsCanceled();
            edits.Drain();
            AssertBytes("click preserves a delete's captured selection", edits.Source, string.Join("\r\n", rows.Skip(1)));

            ResetPanes();
            Press(results, NativeMethods.VK_NEXT);
            QueueAppend(results, "old document");
            edits.ReplaceSource(MemorySource("replacement"));
            ClickSecondRowAndWait();
            QueueAppend(log, "next edit");
            edits.Drain();
            AssertBytes("pane cancellation does not revive an append canceled by document replacement",
                edits.Source, "replacement\r\nnext edit");

            foreach (string scenario in new[] { "success", "empty", "write failure", "superseded after", "superseded before", "canceled" })
            {
                ResetPanes();
                if (scenario == "empty")
                {
                    Press(results, NativeMethods.VK_NEXT, alt: true);
                }
                else
                {
                    Press(results, NativeMethods.VK_DOWN);
                    Press(results, NativeMethods.VK_END);
                    Press(results, NativeMethods.VK_NEXT);
                }

                Press(results, NativeMethods.VK_C, control: true, shift: true);
                AssertEqual($"{scenario}: the results copy is pending", results.GetPendingCopy() is not null, true);

                if (scenario == "superseded before")
                {
                    Press(log, NativeMethods.VK_DOWN);
                    Press(log, NativeMethods.VK_C, control: true);
                    AssertEqual("a superseded copy is not an append dependency", results.GetPendingCopy(), null);
                }

                QueueAppend(results, clipboard);
                if (scenario == "superseded after")
                {
                    Press(log, NativeMethods.VK_C, control: true);
                }
                else if (scenario == "write failure")
                {
                    clipboardWritable = false;
                }
                else if (scenario == "canceled")
                {
                    ClickSecondRowAndWait();
                }

                WaitForDocumentViewport(results);
                const string ExternalText = "unrelated clipboard update";
                SetClipboard(ExternalText);
                if (scenario == "success")
                {
                    AssertEqual("a completed copy is not a dependency for the next append", results.GetPendingCopy(), null);
                    QueueAppend(results, clipboard);
                }

                edits.Drain();
                string expected = scenario switch
                {
                    "success" => original + "\r\nrow\r\n" + page + "\r\n" + ExternalText,
                    "superseded before" => original + "\r\n" + rows[0],
                    _ => original
                };
                AssertBytes($"append after a queued copy: {scenario}", edits.Source, expected);
                QueueAppend(log, "next");
                edits.Drain();
                AssertBytes($"{scenario} does not stall the next independent edit", edits.Source, expected + "\r\nnext");
            }

            foreach (bool appendBoundBeforeCopy in new[] { false, true })
            {
                ResetPanes();
                long destination = rows.Take(log.VisibleDataLineCount).Sum(row => row.Length + 2);
                Press(log, NativeMethods.VK_NEXT);
                Press(log, NativeMethods.VK_C, control: true);
                ViewportCopyRequest? pending = log.GetPendingCopy();
                AssertEqual("the log copy is waiting on PgDown", pending is not null, true);
                if (appendBoundBeforeCopy)
                {
                    QueueAppend(log, clipboard);
                }

                const string FilterText = "text cut from the Filter";
                SetClipboard(FilterText);
                if (!appendBoundBeforeCopy)
                {
                    QueueAppend(log, clipboard);
                }

                WaitForDocumentViewport(log);
                AssertEqual("the replaced copy cannot overwrite the Filter text", clipboard, FilterText);
                AssertEqual("the replaced copy does not cancel PgDown",
                    log.TryGetSelectedRowKeys(out var selected) && selected.Count == 1 ? selected[0].StartOffset : -1L, destination);
                edits.Drain();
                AssertBytes(appendBoundBeforeCopy ? "append bound to the old copy is canceled" : "append captures the newer Filter text",
                    edits.Source, appendBoundBeforeCopy ? original : original + "\r\n" + FilterText);
            }

            ResetPanes();
            int logPage = log.VisibleDataLineCount;
            Press(log, NativeMethods.VK_NEXT);
            Press(log, NativeMethods.VK_C, control: true);
            QueueAppend(log, clipboard);
            string? prepared = null;
            beforeClipboardOpen = text =>
            {
                prepared = text;
                SetClipboard("new contents before OpenClipboard");
            };
            WaitForDocumentViewport(log);
            AssertEqual("the clipboard changes after the old payload is prepared", prepared, rows[logPage]);
            AssertEqual("a stale copy cannot empty the opened clipboard", clipboardWrites, 0);
            AssertEqual("the opened clipboard is closed after detecting a mismatch", clipboardCloses, 1);
            AssertEqual("a stale copy preserves the newer clipboard text", clipboard, "new contents before OpenClipboard");
            AssertEqual("a late clipboard update does not cancel PgDown",
                log.TryGetSelectedRowKeys(out var destinationKeys) && destinationKeys.Count == 1 ? destinationKeys[0].StartOffset : -1L,
                (long)rows.Take(logPage).Sum(row => row.Length + 2));
            edits.Drain();
            AssertBytes("an append bound to a copy invalidated at write time is canceled", edits.Source, original);

            ResetPanes();
            clipboardSequence = 0;
            Press(log, NativeMethods.VK_NEXT);
            Press(log, NativeMethods.VK_C, control: true);
            SetClipboard("change without an initial sequence");
            AssertEqual("an unavailable sequence falls back to the pending copy ID", log.GetPendingCopy() is not null, true);
            Press(results, NativeMethods.VK_C, control: true);
            AssertEqual("a newer copy replaces the old ID even without an initial sequence", log.GetPendingCopy(), null);
            WaitForDocumentViewport(log);
            AssertEqual("the replaced copy does not overwrite the clipboard", clipboard, "change without an initial sequence");

            ViewportPaneWindow CreatePane(bool grid)
            {
                var pane = new ViewportPaneWindow(NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT), 16, 8,
                    onRowActivated: grid ? (_, _, _) => { } : null,
                    reserveMemoryEdit: (kind, origin) => edits.Reserve(kind, origin),
                    clipboardWriter: (text, expected) => ClipboardText.TryWriteIfUnchanged(expected,
                        () =>
                        {
                            beforeClipboardOpen?.Invoke(text);
                            return clipboardOpen = clipboardWritable;
                        },
                        () =>
                        {
                            AssertEqual("the final sequence must be read with the clipboard open", clipboardOpen, true);
                            return clipboardSequence;
                        },
                        () =>
                        {
                            clipboardWrites++;
                            SetClipboard(text);
                            return true;
                        },
                        () =>
                        {
                            clipboardCloses++;
                            clipboardOpen = false;
                        }),
                    getClipboardSequence: () => clipboardSequence);
                pane.Create(host, instance);
                pane.SetBounds(new NativeMethods.RECT { right = 320, bottom = 190 }, visible: true);
                return pane;
            }

            void ResetPanes()
            {
                edits.ReplaceSource(MemorySource(original));
                var main = new ProjectedViewport(new LogRecordSource(edits.Source, Encoding.UTF8, 0), wrapLongLines: true);
                main.ReadFromPercentage(0d, log.VisibleLineCount);
                log.SetReader(main, log.VisibleLineCount);
                var filtered = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(edits.Source, Encoding.UTF8, 0,
                    new SearchOptions(@"item (?<row>\d+)", UseRegex: true, IgnoreCase: false)));
                int visible = Math.Max(1, results.VisibleLineCount - 1);
                filtered.ReadFromPercentage(0d, visible);
                results.SetReader(filtered, visible);
                edits.Drain();
                changes.Clear();
                clipboard = "initial clipboard";
                clipboardSequence = 1;
                clipboardWritable = true;
                clipboardOpen = false;
                clipboardWrites = clipboardCloses = 0;
                beforeClipboardOpen = null;
            }

            void QueueAppend(ViewportPaneWindow pane, string fallback)
            {
                ViewportCopyRequest? copy = pane.GetPendingCopy();
                pane.QueueMemoryAppend(edits.Reserve(MemoryEditKind.Append, pane.Hwnd, copy is null ? fallback : null, copy)!);
            }

            void SetClipboard(string text)
            {
                clipboard = text;
                clipboardSequence++;
            }

            void ClickSecondRowAndWait()
            {
                ViewportRowSelectionKey clicked = ((ISelectableViewportReader)results.Reader!).CurrentRowSelectionKeys[1];
                var point = new IntPtr(64 | (36 << 16));
                NativeMethods.SendMessageW(results.Hwnd, NativeMethods.WM_LBUTTONDOWN, IntPtr.Zero, point);
                NativeMethods.SendMessageW(results.Hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, point);
                WaitForDocumentViewport(results);
                AssertEqual("canceled navigation does not replace the clicked row",
                    results.TryGetSelectedRowKeys(out var selected) && selected.SequenceEqual(new[] { clicked }), true);
            }
        }
        finally
        {
            NativeMethods.DestroyWindow(host);
        }

        static void Press(ViewportPaneWindow pane, int key, bool control = false, bool shift = false, bool alt = false)
        {
            var previous = new byte[256];
            AssertEqual("read edit fixture keyboard state", GetKeyboardState(previous), true);
            var state = (byte[])previous.Clone();
            state[NativeMethods.VK_CONTROL] = control ? (byte)0x80 : (byte)0;
            state[NativeMethods.VK_SHIFT] = shift ? (byte)0x80 : (byte)0;
            state[NativeMethods.VK_MENU] = 0;
            try
            {
                AssertEqual("set edit fixture keyboard state", SetKeyboardState(state), true);
                NativeMethods.SendMessageW(pane.Hwnd, (uint)(alt ? NativeMethods.WM_SYSKEYDOWN : NativeMethods.WM_KEYDOWN),
                    new IntPtr(key), new IntPtr(alt ? NativeMethods.KEYDOWN_ALT_CONTEXT : 0));
            }
            finally
            {
                SetKeyboardState(previous);
            }
        }
    }

    private static void WaitForDocumentViewport(ViewportPaneWindow pane)
    {
        var running = typeof(ViewportPaneWindow).GetProperty("ViewportWorkerRunning", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var timeout = Stopwatch.StartNew();
        const int Complete = NativeMethods.WM_APP_VIEWPORT_COMPLETE;
        while ((bool)running.GetValue(pane)! && timeout.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (PeekMessageW(out var message, pane.Hwnd, Complete, Complete, 1))
            {
                NativeMethods.DispatchMessageW(ref message);
            }
            else
            {
                Thread.Sleep(1);
            }
        }

        AssertEqual("document edit viewport worker completed", (bool)running.GetValue(pane)!, false);
    }

    private static LogContentSource MemorySource(string value) => LogContentSource.FromMemory("Pasted text", Encoding.UTF8.GetBytes(value));

    private static void AssertBytes(string scenario, LogContentSource source, string expected)
    {
        using Stream actual = source.OpenRead();
        using var bytes = new MemoryStream();
        actual.CopyTo(bytes);
        AssertEqual(scenario, Convert.ToHexString(bytes.ToArray()), Convert.ToHexString(Encoding.UTF8.GetBytes(expected)));
    }
}
