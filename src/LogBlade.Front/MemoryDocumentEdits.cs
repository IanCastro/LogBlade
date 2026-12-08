using System;
using System.Collections.Generic;
using System.IO;

internal enum MemoryEditKind
{
    Delete,
    Append,
    Undo
}

internal sealed class ViewportCopyRequest
{
    public ViewportCopyRequest(uint clipboardSequence = 0) => ClipboardSequence = clipboardSequence;

    public uint ClipboardSequence { get; }
    public bool IsPending { get; private set; } = true;
    public event Action<string?>? Completed;

    public void Complete(string? text = null)
    {
        if (!IsPending)
        {
            return;
        }

        IsPending = false;
        Action<string?>? completed = Completed;
        Completed = null;
        completed?.Invoke(text);
    }
}

internal sealed class MemoryDocumentEdits
{
    private readonly Queue<Request> _requests = new();
    private readonly Action _scheduleDrain;
    private readonly Func<long?> _getViewportOffset;
    private readonly Action<MemoryEditKind, OpenNavigation> _reload;
    private readonly Action<MemoryEditKind, IntPtr, Exception>? _reportFailure;
    private long _documentId;
    private long _revision;
    private long _nextEditId;
    private long _undoEditId;
    private MemoryContentUndoPoint? _undo;
    private bool _draining;

    public MemoryDocumentEdits(LogContentSource source, Action scheduleDrain, Func<long?> getViewportOffset,
        Action<MemoryEditKind, OpenNavigation> reload, Action<MemoryEditKind, IntPtr, Exception>? reportFailure = null)
    {
        Source = source;
        _scheduleDrain = scheduleDrain;
        _getViewportOffset = getViewportOffset;
        _reload = reload;
        _reportFailure = reportFailure;
    }

    public LogContentSource Source { get; private set; }

    public Request? Reserve(MemoryEditKind kind, IntPtr origin, string? text = null, ViewportCopyRequest? copy = null)
    {
        if (Source.IsFile || (kind == MemoryEditKind.Append && string.IsNullOrEmpty(text) && copy is not { IsPending: true }))
        {
            return null;
        }

        long undoTarget = _undoEditId;
        if (kind == MemoryEditKind.Undo)
        {
            foreach (Request earlier in _requests)
            {
                if (!earlier.Canceled && earlier.Kind != MemoryEditKind.Undo)
                {
                    undoTarget = earlier.Id;
                }
            }
        }

        var request = new Request(this, kind, origin, ++_nextEditId, _documentId, _revision, undoTarget, text, copy);
        _requests.Enqueue(request);
        return request;
    }

    public void ReplaceSource(LogContentSource source)
    {
        CancelDocument();
        Source = source;
    }

    public void CancelDocument()
    {
        _documentId++;
        _revision = 0;
        _undo = null;
        _undoEditId = 0;
        foreach (Request request in _requests)
        {
            request.Cancel();
        }
    }

    public void Drain()
    {
        if (_draining)
        {
            return;
        }

        _draining = true;
        try
        {
            while (_requests.TryPeek(out Request? request) && (request.Canceled || request.IsReady))
            {
                _requests.Dequeue();
                if (!request.Canceled && request.DocumentId == _documentId)
                {
                    request.Running = true;
                    try
                    {
                        Apply(request);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                        ArgumentException or InvalidOperationException or OverflowException)
                    {
                        _reportFailure?.Invoke(request.Kind, request.Origin, ex);
                    }
                }

                request.Finish();
            }
        }
        finally
        {
            _draining = false;
        }
    }

    private void Apply(Request request)
    {
        if (request.Kind == MemoryEditKind.Undo)
        {
            if (_undo is MemoryContentUndoPoint undo && request.UndoTarget == _undoEditId)
            {
                Source = undo.Source;
                _undo = null;
                _undoEditId = 0;
                Commit(request.Kind, undo.ViewportOffset is long offset
                    ? new OpenNavigation(InitialViewportPosition.Offset, offset)
                    : default);
            }

            return;
        }

        if (request.Kind == MemoryEditKind.Delete && request.Revision != _revision)
        {
            return;
        }

        long? viewportOffset = _getViewportOffset();
        DetectedEncodingInfo encoding = LogEncodingDetector.DetectEncoding(Source);
        byte[] content;
        OpenNavigation navigation;
        if (request.Kind == MemoryEditKind.Delete)
        {
            MemoryContentEditResult edit = MemoryContentEditor.DeleteRows(Source, encoding, request.Rows!, viewportOffset);
            content = edit.Content;
            navigation = new OpenNavigation(InitialViewportPosition.Offset, edit.ViewportOffset,
                SelectRow: true, SelectionOffset: edit.AnchorOffset);
        }
        else
        {
            content = MemoryContentEditor.Append(Source, encoding, request.Text!);
            navigation = new OpenNavigation(InitialViewportPosition.End);
        }

        if (MemoryContentUndoPoint.Capture(Source, content, viewportOffset) is MemoryContentUndoPoint undoPoint)
        {
            Source = LogContentSource.FromMemory(Source.DisplayName, content);
            _undo = undoPoint;
            _undoEditId = request.Id;
            Commit(request.Kind, navigation);
        }
    }

    private void Commit(MemoryEditKind kind, OpenNavigation navigation)
    {
        _revision++;
        foreach (Request pending in _requests)
        {
            if (pending.Kind == MemoryEditKind.Delete ||
                (pending.Kind == MemoryEditKind.Append && pending.Text is null))
            {
                pending.Cancel();
            }
            else
            {
                // A reload clears the pane's old commands, not source-wide edits whose payload is already known.
                pending.PaneReady = true;
            }
        }

        _reload(kind, navigation);
    }

    internal sealed class Request
    {
        private readonly MemoryDocumentEdits _owner;
        private ViewportCopyRequest? _copy;

        internal Request(MemoryDocumentEdits owner, MemoryEditKind kind, IntPtr origin, long id, long documentId,
            long revision, long undoTarget, string? text, ViewportCopyRequest? copy)
        {
            _owner = owner;
            Kind = kind;
            Origin = origin;
            Id = id;
            DocumentId = documentId;
            Revision = revision;
            UndoTarget = undoTarget;
            Text = text;
            _copy = copy;
            if (copy is not null)
            {
                copy.Completed += ResolveCopy;
            }
        }

        internal MemoryEditKind Kind { get; }
        internal IntPtr Origin { get; }
        internal long Id { get; }
        internal long DocumentId { get; }
        internal long Revision { get; }
        internal long UndoTarget { get; }
        internal string? Text { get; private set; }
        internal IReadOnlyList<ViewportRowSelectionKey>? Rows { get; private set; }
        internal bool PaneReady { get; set; }
        internal bool Canceled { get; private set; }
        internal bool Running { get; set; }
        public bool Finished { get; private set; }
        internal bool IsReady => PaneReady && (Kind != MemoryEditKind.Append || Text is not null);
        public event Action? Completed;

        public void Ready(IReadOnlyList<ViewportRowSelectionKey>? rows = null)
        {
            if (Canceled || Finished || PaneReady)
            {
                return;
            }

            if (Kind == MemoryEditKind.Delete && (Revision != _owner._revision || rows is not { Count: > 0 }))
            {
                Cancel();
                return;
            }

            Rows = rows;
            PaneReady = true;
            _owner._scheduleDrain();
        }

        public void OnPaneCommandsCanceled()
        {
            if (DocumentId != _owner._documentId ||
                (Kind == MemoryEditKind.Delete && (Rows is null || Revision != _owner._revision)))
            {
                Cancel();
                return;
            }

            // A pending copy still has to resolve before its append can run.
            Ready();
        }

        internal void Cancel()
        {
            if (Canceled || Finished || Running)
            {
                return;
            }

            Canceled = true;
            DetachCopy();
            _owner._scheduleDrain();
        }

        internal void Finish()
        {
            Running = false;
            Finished = true;
            DetachCopy();
            Action? completed = Completed;
            Completed = null;
            completed?.Invoke();
        }

        private void ResolveCopy(string? text)
        {
            DetachCopy();
            if (string.IsNullOrEmpty(text))
            {
                Cancel();
                return;
            }

            Text = text;
            _owner._scheduleDrain();
        }

        private void DetachCopy()
        {
            if (_copy is not null)
            {
                _copy.Completed -= ResolveCopy;
                _copy = null;
            }
        }
    }
}
