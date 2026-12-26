using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

internal readonly record struct RestoreFileVersion(uint Volume, ulong FileId, ulong Size, ulong LastWrite)
{
    public static RestoreFileVersion? Read(string path)
    {
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!NativeMethods.GetFileInformationByHandle(file, out var info))
        {
            // Some remote filesystems cannot supply a version. Re-read once instead.
            return null;
        }

        return new RestoreFileVersion(
            info.VolumeSerialNumber,
            ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow,
            ((ulong)info.FileSizeHigh << 32) | info.FileSizeLow,
            ((ulong)(uint)info.LastWriteTime.dwHighDateTime << 32) | (uint)info.LastWriteTime.dwLowDateTime);
    }
}

internal sealed partial class ViewerWindow
{
    // Only automatic batch restoration holds this reference, through the first reader.
    private DocumentSessionStartup? _documentStartup;
    private NativeMethods.WINDOWPLACEMENT? _initialPlacement;
    private int _restorePauseDepth;
    private bool _deferredInitialOpen;
    private OpenWorkerResult? _deferredRestoreResult;
    private bool _fileChangedDuringRestore;
    private DocumentSessionStore? _documentSessionStore;
    private DocumentSessionEntry? _restoredEntry;
    private readonly string _documentSessionPath = DocumentSessionStore.StorePath;

    private void SetSessionControlsEnabled(bool enabled)
    {
        ReadOnlySpan<IntPtr> controls =
            [_pasteButton, _parserCombo, _highlightingButton, _themeButton, _regexReferenceButton, _guideButton];
        foreach (IntPtr control in controls)
        {
            NativeMethods.EnableWindow(control, enabled);
        }

        foreach (SearchLevelState level in _searchLevels)
        {
            NativeMethods.EnableWindow(level.InputVisibilityButton, enabled);
            NativeMethods.EnableWindow(level.DetachButton, enabled);
            NativeMethods.EnableWindow(level.MoveUpButton, enabled);
            SetSearchLevelEditingEnabled(level, enabled && !level.IsParserFilter);
        }
    }

    private void EndDocumentRestore()
    {
        if (_documentStartup is null)
        {
            return;
        }

        if (_restoredEntry is null)
        {
            _documentStartup.Release();
        }

        _documentStartup = null;
        _initialPlacement = null;
        SetSessionControlsEnabled(true);
    }

    // Native dialogs and reservations keep pumping messages. Do not publish
    // a reader, open Detached windows or report a read error over either.
    private bool ShouldDeferOpen => _windowReservation is not null || _closeAllPending ||
        (_documentStartup is not null && _restorePauseDepth != 0);

    private void PauseDocumentRestore() => _restorePauseDepth++;

    private void EndRestorePause(bool closing)
    {
        // EndCloseAll resumes an opening that was held by the reservation.
        if (--_restorePauseDepth == 0 && (closing || !_closeAllPending))
        {
            ResumeDeferredOpen(discard: closing || _documentStartup is null);
        }
    }

    private void ResumeDeferredOpen(bool discard)
    {
        bool start = _deferredInitialOpen;
        _deferredInitialOpen = false;
        OpenWorkerResult? result = _deferredRestoreResult;
        _deferredRestoreResult = null;
        if (discard || _closing)
        {
            result?.Discard();
        }
        else if (result is not null)
        {
            // A dialog or reservation can also have held the already checked result.
            result.RestoreChecked = false;
            ApplyOpenResult(result);
        }
        else if (start)
        {
            BeginInitialOpen();
        }
    }

    // A deferred explicit open has no pre-read version, so it also gets one
    // fresh page under the watcher. Ordinary explicit opens stay single-pass.
    private bool NeedsFileCheck(OpenWorkerResult result) =>
        _documentStartup is not null || (result.DeferredByReservation && _contentSource.IsFile);

    private bool CanReuseRestoreReader(OpenWorkerResult result, string path)
    {
        if (result.Reader is null)
        {
            result.RestoreVersion = RestoreFileVersion.Read(path);
            return false;
        }

        // Start watching before the check. Further writes go through the normal
        // change notification path, never through an unbounded open/recheck loop.
        result.RestoreWatcher ??= CreateFileWatcher(path, result.RequestId);
        result.RestoreChecked = true;
        RestoreFileVersion? previous = result.RestoreVersion;
        result.RestoreVersion = RestoreFileVersion.Read(path);
        return previous.HasValue && previous == result.RestoreVersion;
    }

    private void ShowInitialWindow(int showCommand)
    {
        NativeMethods.ShowWindow(_hwnd, showCommand);
        NativeMethods.UpdateWindow(_hwnd);
        if (_documentStartup is not null)
        {
            _initialPlacement = WindowStateStore.GetNativePlacement(_hwnd);
        }
    }

    private void RestoreDocumentPlacement(SavedWindowPlacement? saved)
    {
        if (saved is null || !WindowStateStore.CanRestoreSessionPlacement(saved) ||
            WindowStateStore.GetNativePlacement(_hwnd) is not { } current)
        {
            return;
        }

        // Minimizing alone changes neither the normal bounds nor the user's intended layout.
        if (_initialPlacement is { } initial &&
            (!current.rcNormalPosition.Equals(initial.rcNormalPosition) ||
             WindowStateStore.RestoresMaximized(current) != WindowStateStore.RestoresMaximized(initial)))
        {
            return;
        }

        bool minimized = current.showCmd == NativeMethods.SW_SHOWMINIMIZED;
        bool maximized = saved.WindowState == WindowStateStore.MaximizedState;
        current.rcNormalPosition = new NativeMethods.RECT
        {
            left = saved.Left, top = saved.Top, right = saved.Left + saved.Width, bottom = saved.Top + saved.Height
        };
        current.flags = minimized && maximized ? NativeMethods.WPF_RESTORETOMAXIMIZED : 0;
        if (!minimized)
        {
            current.showCmd = (uint)(maximized ? NativeMethods.SW_SHOWMAXIMIZED : NativeMethods.SW_SHOWNOACTIVATE);
        }

        NativeMethods.SetWindowPlacement(_hwnd, ref current);
    }

    private static async Task PostInitialOpenAsync(IntPtr hwnd, DocumentSessionStartup? startup)
    {
        if (startup is not null)
        {
            await startup.Ready.ConfigureAwait(false);
        }

        NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_BEGIN_OPEN, IntPtr.Zero, IntPtr.Zero);
    }

    private void BeginInitialOpen()
    {
        if (_closing || _latestOpenRequestId != 0)
        {
            return;
        }

        if (ShouldDeferOpen)
        {
            _deferredInitialOpen = true;
            return;
        }

        if (_documentStartup is not { } startup)
        {
            BeginBackgroundOpen();
            return;
        }

        var warnings = new List<string>();
        try
        {
            _restoredEntry = startup.Complete(warnings.Add);
        }
        catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
        {
            warnings.Add("Could not restore the document session: " + ex.Message);
        }

        if (warnings.Count > 0)
        {
            NativeMethods.MessageBoxW(_hwnd, string.Join(Environment.NewLine, warnings), Program.AppTitle,
                NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING);
        }

        if (_restoredEntry is { } restored)
        {
            _documentSessionStore = startup.Store;
            PresentDocument(startup.Store, restored);
        }
        else
        {
            if (startup.IsChild)
            {
                // Do not leave a queued close that could outlive this restoration attempt.
                NativeMethods.SendMessageW(_hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                if (_closing)
                {
                    return;
                }
            }

            EndDocumentRestore();
            _contentFileSize = ContentFileSizeState.Known(0);
        }

        BeginBackgroundOpen();
    }

    private void PresentDocument(DocumentSessionStore store, DocumentSessionEntry restored)
    {
        LastOpenedFileState file = restored.File;
        _memoryEdits.ReplaceSource(LogContentSource.FromFile(file.FilePath));
        _contentFileSize = default;
        NativeMethods.SetWindowTextW(_hwnd, ComposeWindowTitle());
        ReloadParserRules(file.Parser);
        _startupFileSession = SavedFileSession.FromJson(file.Session);
        RestoreDocumentPlacement(_startupFileSession?.MainWindow);

        try
        {
            store.Consume(restored);
        }
        catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
        {
            // The live reservation still prevents another process from opening this window.
            AppLog.Instance.Error("document_session.consume", "failed", new LogField("reason", ex.Message));
        }
    }

    private bool TrySaveDocumentSession()
    {
        // Closing all windows adds every one that loaded a file, or was still restoring one, to the batch.
        bool joining = _closeAllPending && _documentSessionStore is null &&
            (_lastSuccessfullyOpenedFileState ?? _individualFileToRestore) is not null;
        if (joining)
        {
            _documentSessionStore = new DocumentSessionStore(_documentSessionPath);
        }

        Func<bool> save;
        if (_documentSessionStore is { } store)
        {
            save = () =>
            {
                CaptureCurrentSuccessfulFileState();
                LastOpenedFileState? snapshot = _lastSuccessfullyOpenedFileState ?? _restoredEntry?.File ?? _individualFileToRestore;
                return snapshot is { } file && store.SaveWindow(_restoredEntry, file, _closeAllGroup);
            };
        }
        else if (_closeAllGroup is { } group && _documentStartup is { } startup)
        {
            save = () => startup.KeepPending(group);
        }
        else
        {
            return true;
        }

        bool closing = false;
        PauseDocumentRestore();
        try
        {
            closing = SaveDocumentSessionForClose(save);
            return closing;
        }
        finally
        {
            if (joining && !closing)
            {
                _documentSessionStore = null;
            }

            EndRestorePause(closing);
        }
    }

    private bool SaveDocumentSessionForClose(Func<bool> save)
    {
        while (true)
        {
            try
            {
                bool saved = WithRestoreStateLock(() =>
                {
                    if (!save())
                    {
                        return false;
                    }

                    ClearIndividualCandidate();
                    return true;
                });
                if (!saved)
                {
                    AppLog.Instance.Info("document_session.return", "unchanged");
                }

                return true;
            }
            catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
            {
                AppLog.Instance.Error("document_session.return", "failed", new LogField("reason", ex.Message));
                string reason = ex switch
                {
                    System.Text.Json.JsonException => "The session file is invalid.",
                    UnauthorizedAccessException => "Access to the session file was denied.",
                    _ => "The session file could not be updated."
                };
                int choice = ConfigurationChangesDialog.ShowSessionSaveFailure(_hwnd, reason);
                if (choice != NativeMethods.IDYES)
                {
                    return choice == NativeMethods.IDNO;
                }
            }
        }
    }
}
