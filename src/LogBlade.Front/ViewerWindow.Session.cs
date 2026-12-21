using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal sealed partial class ViewerWindow
{
    private SavedFileSession? _startupFileSession;

    private SavedFileSession CaptureFileSession(SavedWindowPlacement? placement)
    {
        ReadBranchLevelsFromControls(_rootSearchBranch);
        return new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            MainWindow = placement,
            MainView = _mainPane?.CaptureSessionView(),
            SearchAreaRatio = SavedFileSession.ValidRatio(_customSearchAreaRatio),
            ParserFilters = CaptureFilterLevels(_rootSearchBranch, 0, _parserFilterLevelCount),
            ManualFilters = CaptureFilterLevels(_rootSearchBranch, _parserFilterLevelCount, _activeSearchLevelCount),
            EmptyFilter = CaptureEmptyFilter(_rootSearchBranch),
            DetachedBranches = _detachedSearchBranches.Select(CaptureDetachedBranch).ToArray()
        };
    }

    private JsonElement CaptureDetachedBranch(SearchBranchState branch)
    {
        ReadBranchLevelsFromControls(branch);
        SearchBranchState? parent = branch.Parent;
        int parserPrefixCount = parent?.IsRoot == true ? _parserFilterLevelCount : 0;
        return new SavedDetachedBranch
        {
            Number = branch.Number,
            ParentNumber = parent?.Number ?? 0,
            ParentManualPrefixCount = Math.Max(0, branch.ParentPrefixCount - parserPrefixCount),
            Window = WindowStateStore.CapturePlacement(branch.Window?.Hwnd ?? IntPtr.Zero),
            Filters = CaptureFilterLevels(branch, 0, branch.ActiveLevelCount),
            EmptyFilter = CaptureEmptyFilter(branch)
        }.ToJson();
    }

    private static SavedFilterLevel[] CaptureFilterLevels(SearchBranchState branch, int start, int end) =>
        branch.Levels.Skip(start).Take(end - start).Select(level => CaptureFilterLevel(level, empty: false)).ToArray();

    private static SavedFilterLevel? CaptureEmptyFilter(SearchBranchState branch) =>
        branch.ActiveLevelCount < branch.Levels.Count
            ? CaptureFilterLevel(branch.Levels[branch.ActiveLevelCount], empty: true)
            : null;

    private static SavedFilterLevel CaptureFilterLevel(SearchLevelState level, bool empty) =>
        new()
        {
            Query = empty ? string.Empty : level.Query,
            UseRegex = level.UseRegex,
            IgnoreCase = level.IgnoreCase,
            InvertMatch = level.InvertMatch,
            ShowInputPane = level.ShowInputPane,
            ResultRatio = empty ? null : SavedFileSession.ValidRatio(level.CustomResultRatio),
            View = empty ? null : level.PendingSessionView ?? level.ResultsPane?.CaptureSessionView()
        };

    private void RestoreFileSessionLayout(SavedFileSession session)
    {
        SavedFilterLevel[] manualFilters = SavedFileSession.IsValidFilterChain(session.ManualFilters)
            ? session.ManualFilters!
            : Array.Empty<SavedFilterLevel>();
        IntPtr instance = NativeMethods.GetModuleHandleW(null);
        _updatingSearchControls = true;
        try
        {
            RestoreManualFilterLevels(_rootSearchBranch, manualFilters, session.EmptyFilter, instance);
            RestoreParserFilterPresentation(session.ParserFilters);
            _customSearchAreaRatio = SavedFileSession.ValidRatio(session.SearchAreaRatio);

            var restoredBranches = new Dictionary<int, SearchBranchState> { [0] = _rootSearchBranch };
            foreach (SavedDetachedBranch savedBranch in session.GetRestorableBranches(manualFilters.Length))
            {
                if (!restoredBranches.TryGetValue(savedBranch.ParentNumber, out SearchBranchState? parent))
                {
                    continue;
                }

                SearchBranchState? branch = RestoreDetachedBranch(savedBranch, parent);
                if (branch is not null)
                {
                    restoredBranches.Add(branch.Number, branch);
                    _nextDetachedBranchNumber = Math.Max(_nextDetachedBranchNumber, branch.Number);
                }
            }
        }
        finally
        {
            _updatingSearchControls = false;
        }

        _detachedSearchBranches.Sort((left, right) => left.Number.CompareTo(right.Number));
        ReparentSearchLevelsForCurrentHost();
        UpdateDetachedBranchActions();
        UpdateLayout();
    }

    private void RestoreParserFilterPresentation(SavedFilterLevel[]? parserFilters)
    {
        if (parserFilters is null || parserFilters.Length != _parserFilterLevelCount)
        {
            return;
        }

        for (int i = 0; i < parserFilters.Length; i++)
        {
            SearchLevelState level = _searchLevels[i];
            if (parserFilters[i]?.Options != new SearchOptions(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch))
            {
                return;
            }
        }

        for (int i = 0; i < parserFilters.Length; i++)
        {
            SavedFilterLevel saved = parserFilters[i];
            _parserFilterInputVisibility[i] = saved.ShowInputPane;
            RestoreFilterPresentation(_searchLevels[i], saved);
        }
    }

    private SearchBranchState? RestoreDetachedBranch(
        SavedDetachedBranch saved,
        SearchBranchState parent)
    {
        var branch = new SearchBranchState(saved.Number, _nextDetachedSearchDebounceTimerId++, new SearchBranchRuntime())
        {
            Parent = parent,
            ParentPrefixCount = saved.ParentManualPrefixCount + (parent.IsRoot ? _parserFilterLevelCount : 0)
        };
        var window = new DetachedFilterWindow(this, _hwnd, branch.Id, branch.Number);
        branch.Window = window;

        try
        {
            // The native edit subclass needs to find the branch while setting the filter text.
            _detachedSearchBranches.Add(branch);
            window.Show(saved, activate: false, deferShow: _documentStartup is not null && NativeMethods.IsIconic(_hwnd));
            return branch;
        }
        catch (InvalidOperationException ex)
        {
            foreach (SearchLevelState level in branch.Levels)
            {
                DestroySearchLevel(level);
            }

            _detachedSearchBranches.Remove(branch);
            window.CloseWithoutRemoving();
            AppLog.Instance.Error(
                "window.state.branch_restore_failed",
                "failed",
                new LogField("branch", saved.Number.ToString()),
                new LogField("reason", ex.Message));
            return null;
        }
    }

    internal void InitializeRestoredDetachedBranch(DetachedFilterWindow window, SavedDetachedBranch saved)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(window.BranchId);
        if (branch is null || !ReferenceEquals(branch.Window, window))
        {
            throw new InvalidOperationException("The Detached branch must be registered before restoring its controls.");
        }

        RestoreManualFilterLevels(branch, saved.Filters!, saved.EmptyFilter, NativeMethods.GetModuleHandleW(null));
        ReparentDetachedSearchLevels(branch);
        UpdateBranchActionButtons(branch);
    }

    private void RestoreManualFilterLevels(
        SearchBranchState branch,
        IReadOnlyList<SavedFilterLevel> filters,
        SavedFilterLevel? empty,
        IntPtr instance)
    {
        int start = branch.IsRoot ? _parserFilterLevelCount : 0;
        int activeCount = start + filters.Count;
        while (branch.Levels.Count <= activeCount)
        {
            CreateSearchLevel(instance, branch.Levels);
        }

        for (int i = branch.Levels.Count - 1; i > activeCount; i--)
        {
            DestroySearchLevel(branch.Levels[i]);
            branch.Levels.RemoveAt(i);
        }

        for (int i = 0; i < filters.Count; i++)
        {
            SavedFilterLevel saved = filters[i];
            SearchLevelState level = branch.Levels[start + i];
            SetSearchLevelControls(level, new SearchLevelSnapshot(saved.Query!, saved.UseRegex, saved.IgnoreCase, saved.InvertMatch));
            SetSearchLevelParserFilterState(level, isParserFilter: false);
            RestoreFilterPresentation(level, saved);
        }

        SearchLevelState emptyLevel = branch.Levels[activeCount];
        SetSearchLevelControls(emptyLevel, new SearchLevelSnapshot(
            string.Empty, empty?.UseRegex ?? true, empty?.IgnoreCase ?? false, empty?.InvertMatch ?? false));
        SetSearchLevelParserFilterState(emptyLevel, isParserFilter: false);
        SetSearchLevelInputVisibility(emptyLevel, empty?.ShowInputPane ?? GetDefaultSearchInputVisibility(isParserFilter: false));
        emptyLevel.CustomResultRatio = null;
        emptyLevel.PendingSessionView = null;
        branch.ActiveLevelCount = activeCount;
    }

    private void RestoreFilterPresentation(SearchLevelState level, SavedFilterLevel saved)
    {
        SetSearchLevelInputVisibility(level, saved.ShowInputPane);
        level.CustomResultRatio = SavedFileSession.ValidRatio(saved.ResultRatio);
        level.PendingSessionView = saved.View;
    }

    private void DiscardPendingSessionViews(SearchBranchState branch, int? changedLevel = null)
    {
        for (int i = changedLevel ?? 0; i < branch.Levels.Count; i++)
        {
            branch.Levels[i].PendingSessionView = null;
        }

        foreach (SearchBranchState child in GetDirectChildBranches(branch))
        {
            if (changedLevel is not int index || BranchUsesLocalLevel(child.ParentPrefixCount, index))
            {
                DiscardPendingSessionViews(child);
            }
        }
    }

    private static SavedViewportState? TakePendingSessionView(SearchLevelState level, SearchWorkerResult result)
    {
        if (!result.Success || !result.IsFinal || result.IsAppendUpdate)
        {
            return null;
        }

        SavedViewportState? view = level.PendingSessionView;
        level.PendingSessionView = null;
        return view;
    }
}
