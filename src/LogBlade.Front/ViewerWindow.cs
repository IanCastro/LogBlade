using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

internal enum InitialViewportPosition
{
    Start,
    End,
    Offset
}

internal readonly record struct OpenNavigation(
    InitialViewportPosition Position,
    long Offset = 0,
    bool SelectRow = false,
    long? SelectionOffset = null);

internal sealed class OpenWorkerResult
{
    public long RequestId { get; set; }
    public bool Success { get; set; }
    public string? Message { get; set; }
    public DetectedEncodingInfo? DetectedEncoding { get; set; }
    public LogRecordSource? Reader { get; set; }
    public int PreloadedVisibleLines { get; set; }
    public InitialViewportPosition InitialPosition { get; set; }
    public bool SelectRowAfterLoad { get; set; }
    public long SelectedOffset { get; set; }
    public LastOpenedFileState? SavedFileStateToConsume { get; set; }
    public SavedFileSession? StartupSession { get; set; }
    public DisplayParserRule? ReaderParser { get; set; }
    public DisplayParserTable? ReaderTable { get; set; }
    public long? StartupViewportOffset { get; set; }
    public RestoreFileVersion? RestoreVersion { get; set; }
    public bool RestoreChecked { get; set; }
    public FileSystemWatcher? RestoreWatcher { get; set; }
    public bool DeferredByReservation { get; set; }

    public void Discard()
    {
        Reader?.Dispose();
        RestoreWatcher?.Dispose();
    }
}

internal sealed class SearchWorkerResult
{
    public long RuntimeId { get; set; }
    public long RequestId { get; set; }
    public string Query { get; set; } = string.Empty;
    public int SearchLevelCount { get; set; }
    public bool UseRegex { get; set; }
    public bool IgnoreCase { get; set; }
    public bool InvertMatch { get; set; }
    public SearchOptions[]? Options { get; set; }
    public bool Success { get; set; }
    public string? Message { get; set; }
    public FilteredLogRecordSource?[]? Readers { get; set; }
    public int[]? PreloadedVisibleLines { get; set; }
    public double ProgressPercentage { get; set; }
    public long MatchedLineCount { get; set; }
    public long[]? StageMatchedLineCounts { get; set; }
    public int SearchStartLevel { get; set; }
    public long ElapsedMilliseconds { get; set; }
    public bool IsFinal { get; set; }
    public bool IsAppendUpdate { get; set; }
    public bool IsStale { get; set; }
    public bool IsPaused { get; set; }
    public long ProcessedOffset { get; set; }
    public long TargetFileSize { get; set; }
}

internal readonly record struct FooterStatusRects(
    NativeMethods.RECT ProgressRect,
    NativeMethods.RECT FileSizeRect);

internal readonly record struct ToolbarLayout(
    NativeMethods.RECT OpenButtonRect,
    NativeMethods.RECT PasteButtonRect,
    NativeMethods.RECT ParserComboRect,
    NativeMethods.RECT HighlightingButtonRect,
    NativeMethods.RECT ThemeButtonRect,
    NativeMethods.RECT RegexReferenceButtonRect,
    NativeMethods.RECT GuideButtonRect);

internal readonly record struct ManualSearchMoveState(
    SearchOptions Options,
    bool ShowInputPane,
    double? CustomResultRatio);

internal readonly record struct SearchRowControls(
    IntPtr InputVisibility,
    IntPtr BranchAction,
    IntPtr Edit,
    IntPtr MoveUp,
    IntPtr Regex,
    IntPtr IgnoreCase,
    IntPtr InvertMatch)
{
    public const int ColumnCount = 7;

    public IntPtr this[int column] => column switch
    {
        0 => InputVisibility,
        1 => BranchAction,
        2 => Edit,
        3 => MoveUp,
        4 => Regex,
        5 => IgnoreCase,
        6 => InvertMatch,
        _ => throw new ArgumentOutOfRangeException(nameof(column))
    };

    public int IndexOf(IntPtr control)
    {
        for (int column = 0; column < ColumnCount; column++)
        {
            if (this[column] == control)
            {
                return column;
            }
        }

        return -1;
    }
}

internal sealed partial class ViewerWindow
{
    private enum LayoutRedrawMode
    {
        Deferred,
        Immediate
    }

    private const int TopBarHeight = 34;
    private const int TopBarPadding = 4;
    private const int OpenButtonWidth = 72;
    private const int PasteButtonWidth = 64;
    private const int ParserComboWidth = 360;
    private const int HighlightingButtonWidth = 110;
    private const int ReferenceButtonWidth = 36;
    private const int SearchInputRowHeight = 24;
    private const int SearchProgressRowHeight = 24;
    private const int SearchDebounceMs = 200;
    private const nuint SearchDebounceTimerId = 1;
    private const nuint FirstDetachedSearchDebounceTimerId = 2;
    private const int SearchHorizontalPadding = 4;
    private const int SearchVerticalPadding = 0;
    private const int SearchLevelVerticalGap = 0;
    private const int SearchControlGap = 4;
    private const int SearchProgressGap = 4;
    private const int SearchToggleGap = 8;
    private const int RegexToggleWidth = 72;
    private const int IgnoreCaseToggleWidth = 112;
    private const int InvertMatchToggleWidth = 120;
    private const int SearchInputVisibilityButtonWidth = 24;
    private const int SearchDetachButtonWidth = 24;
    private const int SearchMoveUpButtonWidth = 24;
    internal const string SearchInputVisibilityGlyph = "\uE890";
    private const string SearchDetachGlyph = "\uE8A7";
    private const string SearchReattachGlyph = "\uE72B";
    private const string SearchSwapGlyph = "\uE8AB";
    private const string SearchMoveUpGlyph = "^";
    private const string ThemeGlyph = "\uE790";
    private const uint ThemeMenuDarkCommand = 1;
    private const uint ThemeMenuLightCommand = 2;
    private const uint ThemeMenuHighContrastCommand = 3;
    private const uint ThemeMenuConfigureCommand = 4;
    private const uint ThemeMenuFirstCustomCommand = 5;
    private const int SearchResizeHitSlopPx = 4;
    private const string NoParserText = "Choose a parser...";
    private const string ConfigureParserText = "Configure parsers...";
    private const int DefaultWindowWidth = 1100;
    private const int DefaultWindowHeight = 760;
    internal const int DefaultParserRuleSampleCharacterLimit = 64 * 1024;
    private const int DefaultParserRuleSampleLineLimit = 3;

    private readonly MemoryDocumentEdits _memoryEdits;
    private LogContentSource _contentSource => _memoryEdits.Source;
    private bool _memoryEditDrainPosted;
    private LastOpenedFileState? _lastSuccessfullyOpenedFileState;
    private LastOpenedFileState? _savedFileStateToConsumeOnInitialOpen;
    // Closing all windows saves this one if no file has loaded, because the other windows clear its candidate.
    private readonly LastOpenedFileState? _individualFileToRestore;
    private bool _currentContentLoadedSuccessfully;
    private ContentFileSizeState _contentFileSize;
    private string _configuredThemeName;
    private IntPtr _hwnd;
    private IntPtr _font;
    private IntPtr _boldFont;
    private IntPtr _italicFont;
    private IntPtr _boldItalicFont;
    private IntPtr _openButton;
    private IntPtr _pasteButton;
    private IntPtr _parserCombo;
    private IntPtr _highlightingButton;
    private IntPtr _themeButton;
    private IntPtr _regexReferenceButton;
    private IntPtr _guideButton;
    private IntPtr _regexReferenceTooltipText;
    private IntPtr _guideTooltipText;
    private IntPtr _themeTooltipText;
    private IntPtr _searchInputVisibilityFont;
    private IntPtr _tooltipWindow;
    private TextReferenceWindow? _regexReferenceWindow;
    private LogBladeGuideWindow? _guideWindow;
    private ThemeEditorWindow? _themeEditorWindow;
    private FileSystemWatcher? _fileWatcher;
    private GCHandle _selfHandle;
    private int _lineHeight = 16;
    private int _charWidth = 8;
    private bool _firstRenderLogged;
    private bool _closing;
    private bool _configurationWindowOpen;
    private ExportOptionsWindow? _exportWindow;
    private bool _resourcesDisposed;
    private bool _windowStateSaved;
    private readonly string _windowStatePath = WindowStateStore.StorePath;
    private readonly WindowFocusRestore _focusRestore = new();
    private bool _updatingParserCombo;
    private bool _updatingSearchControls;
    private bool _systemThemeRefreshPending;
    private long _nextOpenRequestId;
    private long _latestOpenRequestId;
    private readonly string _parserRulesPath;
    private readonly ColumnListStore _columnLists;
    private List<DisplayParserRule> _parserRules = new();
    private RuleManagerWindow? _openRuleManager;
    private DisplayParserRule? _previewParserRule;
    private DisplayParserRule? _lastValidatedParserRule;
    private bool _lastValidatedParserRuleIsValid;
    private bool _parserPreviewActive;
    private List<HighlightRule> _highlightRules = new();
    private IReadOnlyList<CompiledHighlightRule> _compiledHighlightRules = Array.Empty<CompiledHighlightRule>();
    private int _selectedParserRuleIndex = -1;
    private readonly SearchBranchState _rootSearchBranch = SearchBranchState.CreateRoot();
    private readonly List<SearchBranchState> _detachedSearchBranches = new();
    private SearchBranchState? _detachedSearchContext;
    private readonly List<bool> _parserFilterInputVisibility = new();
    private int _nextDetachedBranchNumber;
    private nuint _nextDetachedSearchDebounceTimerId = FirstDetachedSearchDebounceTimerId;
    private int _parserFilterLevelCount;
    private bool _resetParserFilterInputVisibilityOnNextApply;
    private DetectedEncodingInfo? _detectedEncoding;
    private ViewportPaneWindow? _mainPane;
    private WindowLayout _layout;
    private long _nextSearchRequestId;
    private readonly CancellationTokenSource _pasteTransferCancellation = new();
    private long _pendingFileChangeRequestId;
    private double? _customSearchAreaRatio;
    private SearchPanelResizeState? _searchPanelResize;

    private List<SearchLevelState> _searchLevels => _rootSearchBranch.Levels;
    private int _activeSearchLevelCount
    {
        get => _rootSearchBranch.ActiveLevelCount;
        set => _rootSearchBranch.ActiveLevelCount = value;
    }

    private SearchBranchRuntime _mainSearchRuntime
    {
        get => _rootSearchBranch.Runtime;
        set => _rootSearchBranch.Runtime = value;
    }

    private object _searchCancellationSync => _mainSearchRuntime.CancellationSync;
    private long _latestSearchRequestId { get => _mainSearchRuntime.LatestRequestId; set => _mainSearchRuntime.LatestRequestId = value; }
    private CancellationTokenSource? _activeSearchCancellation { get => _mainSearchRuntime.ActiveCancellation; set => _mainSearchRuntime.ActiveCancellation = value; }
    private long _activeSearchWorkerRequestId { get => _mainSearchRuntime.ActiveWorkerRequestId; set => _mainSearchRuntime.ActiveWorkerRequestId = value; }
    private int _activeSearchWorkerStartLevel { get => _mainSearchRuntime.ActiveWorkerStartLevel; set => _mainSearchRuntime.ActiveWorkerStartLevel = value; }
    private bool _searchInProgress { get => _mainSearchRuntime.InProgress; set => _mainSearchRuntime.InProgress = value; }
    private bool _searchDisplayActive { get => _mainSearchRuntime.DisplayActive; set => _mainSearchRuntime.DisplayActive = value; }
    private double _searchProgressPercentage { get => _mainSearchRuntime.ProgressPercentage; set => _mainSearchRuntime.ProgressPercentage = value; }
    private long _searchMatchedLineCount { get => _mainSearchRuntime.MatchedLineCount; set => _mainSearchRuntime.MatchedLineCount = value; }
    private string _searchErrorText { get => _mainSearchRuntime.ErrorText; set => _mainSearchRuntime.ErrorText = value; }
    private bool _appendSearchPending { get => _mainSearchRuntime.AppendPending; set => _mainSearchRuntime.AppendPending = value; }
    private bool _appendSearchInProgress { get => _mainSearchRuntime.AppendInProgress; set => _mainSearchRuntime.AppendInProgress = value; }
    private bool _searchStale { get => _mainSearchRuntime.Stale; set => _mainSearchRuntime.Stale = value; }
    private PausedSearchCheckpoint? _pausedSearchCheckpoint { get => _mainSearchRuntime.PausedCheckpoint; set => _mainSearchRuntime.PausedCheckpoint = value; }
    private long _waitingForPausedSearchRequestId { get => _mainSearchRuntime.WaitingForPausedRequestId; set => _mainSearchRuntime.WaitingForPausedRequestId = value; }
    private int _pendingSearchStartLevel { get => _mainSearchRuntime.PendingStartLevel; set => _mainSearchRuntime.PendingStartLevel = value; }
    private PendingLowerSearchChange? _pendingLowerSearchChange { get => _mainSearchRuntime.PendingLowerChange; set => _mainSearchRuntime.PendingLowerChange = value; }

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static readonly NativeMethods.WindowProc s_searchEditProc = SearchEditProc;

    private sealed class SearchLevelState
    {
        public IntPtr SearchEdit;
        public IntPtr InputVisibilityButton;
        public IntPtr InputTooltipText;
        public IntPtr MoveUpButton;
        public IntPtr MoveUpTooltipText;
        public IntPtr DetachButton;
        public IntPtr DetachTooltipText;
        public IntPtr RegexCheckbox;
        public IntPtr IgnoreCaseCheckbox;
        public IntPtr InvertMatchCheckbox;
        public IntPtr OriginalSearchEditProc;
        public ViewportPaneWindow? ResultsPane;
        public string Query = string.Empty;
        public bool UseRegex = true;
        public bool IgnoreCase;
        public bool InvertMatch;
        public bool IsParserFilter;
        public bool ShowInputPane = true;
        public double? CustomResultRatio;
        public SavedViewportState? PendingSessionView;
        public SearchBranchButtonAction BranchButtonAction;

        public SearchRowControls RowControls => new(
            InputVisibilityButton,
            DetachButton,
            SearchEdit,
            MoveUpButton,
            RegexCheckbox,
            IgnoreCaseCheckbox,
            InvertMatchCheckbox);
    }

    private enum SearchBranchButtonAction
    {
        Detach,
        Reattach,
        SwapWithMain,
        SwapWithParent
    }

    private sealed class SearchBranchState
    {
        private static long s_nextId;

        private SearchBranchState(
            int number,
            nuint debounceTimerId,
            SearchBranchRuntime runtime,
            bool isRoot)
        {
            Id = Interlocked.Increment(ref s_nextId);
            Number = number;
            DebounceTimerId = debounceTimerId;
            Runtime = runtime;
            IsRoot = isRoot;
        }

        public SearchBranchState(int number, nuint debounceTimerId, SearchBranchRuntime runtime)
            : this(number, debounceTimerId, runtime, isRoot: false)
        {
        }

        public static SearchBranchState CreateRoot() =>
            new(0, SearchDebounceTimerId, new SearchBranchRuntime(), isRoot: true);

        public long Id { get; }
        public int Number { get; }
        public nuint DebounceTimerId { get; }
        public bool IsRoot { get; }
        public SearchBranchState? Parent { get; set; }
        public int ParentPrefixCount { get; set; }
        public List<SearchLevelState> Levels { get; } = new();
        public SearchBranchRuntime Runtime { get; set; }
        public DetachedFilterWindow? Window { get; set; }
        public int ActiveLevelCount { get; set; }
        public SearchLevelLayout[] Layouts { get; set; } = Array.Empty<SearchLevelLayout>();
    }

    private SearchBranchState? CurrentDetachedSearchBranch =>
        _detachedSearchContext ??
        (_detachedSearchBranches.Count == 1 ? _detachedSearchBranches[0] : null);

    private List<SearchLevelState> _detachedSearchLevels =>
        CurrentDetachedSearchBranch?.Levels ?? throw new InvalidOperationException("No detached filter branch is active.");

    private int _detachedActiveSearchLevelCount
    {
        get => CurrentDetachedSearchBranch?.ActiveLevelCount ?? 0;
        set => RequireDetachedSearchBranch().ActiveLevelCount = value;
    }

    private SearchBranchRuntime? _detachedSearchRuntime
    {
        get => CurrentDetachedSearchBranch?.Runtime;
        set => RequireDetachedSearchBranch().Runtime = value ?? new SearchBranchRuntime();
    }

    private DetachedFilterWindow? _detachedFilterWindow => CurrentDetachedSearchBranch?.Window;

    private nuint DetachedSearchDebounceTimerId =>
        CurrentDetachedSearchBranch?.DebounceTimerId ?? FirstDetachedSearchDebounceTimerId;

    private SearchLevelLayout[] _detachedSearchLevelLayouts
    {
        get => CurrentDetachedSearchBranch?.Layouts ?? Array.Empty<SearchLevelLayout>();
        set => RequireDetachedSearchBranch().Layouts = value;
    }

    private sealed class SearchPanelResizeState
    {
        public int StartY;
        public int AvailableHeight;
        public int DividerIndex;
        public bool IncludesMainPanel;
        public int[] VisibleSearchIndices = Array.Empty<int>();
        public double[] StartRatios = Array.Empty<double>();
        public double StartDividerPosition;
        public double[] MinimumPanelRatios = Array.Empty<double>();
        public bool DetachedHost;
    }

    private sealed class PausedSearchCheckpoint
    {
        public long ProcessedOffset;
        public long TargetFileSize;
        public SearchOptions[] Options = Array.Empty<SearchOptions>();
        public long MatchedLineCount;
        public double ProgressPercentage;
    }

    private sealed class PendingLowerSearchChange
    {
        public long SourceRequestId;
        public int StartLevel;
        public SearchOptions[] Options = Array.Empty<SearchOptions>();
    }

    private sealed class SearchBranchRuntime
    {
        private static long s_nextId;

        public SearchBranchRuntime()
        {
            Id = Interlocked.Increment(ref s_nextId);
        }

        public long Id { get; }
        public object CancellationSync { get; } = new();
        public long LatestRequestId;
        public CancellationTokenSource? ActiveCancellation;
        public long ActiveWorkerRequestId;
        public int ActiveWorkerStartLevel;
        public bool InProgress;
        public bool DisplayActive;
        public double ProgressPercentage;
        public long MatchedLineCount;
        public string ErrorText = string.Empty;
        public bool AppendPending;
        public bool AppendInProgress;
        public bool Stale;
        public PausedSearchCheckpoint? PausedCheckpoint;
        public long WaitingForPausedRequestId;
        public int PendingStartLevel;
        public PendingLowerSearchChange? PendingLowerChange;
        public bool RestartAfterPrefixCompletes;
        public bool FollowTailOnNextUpdate;
    }

    private SearchBranchState RequireDetachedSearchBranch() =>
        CurrentDetachedSearchBranch ?? throw new InvalidOperationException("No detached filter branch is active.");

    private SearchBranchState? FindDetachedSearchBranch(long branchId) =>
        _detachedSearchBranches.FirstOrDefault(branch => branch.Id == branchId);

    private SearchBranchState? FindDetachedSearchBranchByRuntime(long runtimeId) =>
        _detachedSearchBranches.FirstOrDefault(branch => branch.Runtime.Id == runtimeId);

    private SearchBranchState? FindDetachedSearchBranchByTimer(nuint timerId) =>
        _detachedSearchBranches.FirstOrDefault(branch => branch.DebounceTimerId == timerId);

    private IEnumerable<SearchBranchState> GetDirectChildBranches(SearchBranchState parent) =>
        _detachedSearchBranches.Where(branch => ReferenceEquals(branch.Parent, parent));

    private SearchBranchState[] GetDirectChildBranchSnapshot(SearchBranchState parent) =>
        GetDirectChildBranches(parent).ToArray();

    private SearchBranchState[] GetBranchSubtree(SearchBranchState root) =>
        _detachedSearchBranches
            .Where(branch => IsBranchDescendantOrSelf(branch, root))
            .OrderByDescending(GetBranchDepth)
            .ToArray();

    private static bool IsBranchDescendantOrSelf(SearchBranchState branch, SearchBranchState ancestor)
    {
        for (SearchBranchState? current = branch; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    private static int GetBranchDepth(SearchBranchState branch)
    {
        int depth = 0;
        for (SearchBranchState? current = branch.Parent; current is not null; current = current.Parent)
        {
            depth++;
        }

        return depth;
    }

    private static int GetEffectivePrefixCount(SearchBranchState branch)
    {
        int count = 0;
        for (SearchBranchState? current = branch; current.Parent is SearchBranchState parent; current = parent)
        {
            count += Math.Clamp(current.ParentPrefixCount, 0, parent.ActiveLevelCount);
        }

        return count;
    }

    private static List<SearchLevelState> GetEffectivePrefixLevels(SearchBranchState branch)
    {
        var levels = new List<SearchLevelState>();
        AppendEffectivePrefixLevels(branch, levels);
        return levels;
    }

    private static void AppendEffectivePrefixLevels(
        SearchBranchState branch,
        List<SearchLevelState> destination)
    {
        if (branch.Parent is not SearchBranchState parent)
        {
            return;
        }

        AppendEffectivePrefixLevels(parent, destination);
        int prefixCount = Math.Min(branch.ParentPrefixCount, parent.ActiveLevelCount);
        for (int i = 0; i < prefixCount && i < parent.Levels.Count; i++)
        {
            destination.Add(parent.Levels[i]);
        }
    }

    private static List<SearchLevelState> GetEffectiveLevels(SearchBranchState branch)
    {
        List<SearchLevelState> levels = GetEffectivePrefixLevels(branch);
        int activeCount = Math.Min(branch.ActiveLevelCount, branch.Levels.Count);
        for (int i = 0; i < activeCount; i++)
        {
            levels.Add(branch.Levels[i]);
        }

        return levels;
    }

    private T WithDetachedSearchBranch<T>(SearchBranchState branch, Func<T> action)
    {
        SearchBranchState? previous = _detachedSearchContext;
        _detachedSearchContext = branch;
        try
        {
            return action();
        }
        finally
        {
            _detachedSearchContext = previous;
        }
    }

    private void WithDetachedSearchBranch(SearchBranchState branch, Action action) =>
        WithDetachedSearchBranch(
            branch,
            () =>
            {
                action();
                return true;
            });

    private void ForEachDetachedSearchBranch(Action<SearchBranchState> action)
    {
        foreach (SearchBranchState branch in _detachedSearchBranches.ToArray())
        {
            WithDetachedSearchBranch(branch, () => action(branch));
        }
    }

    private readonly record struct SearchLevelSnapshot(string Query, bool UseRegex, bool IgnoreCase, bool InvertMatch);

    private readonly record struct ActiveSearchLevelSnapshot(
        int SourceIndex,
        SearchLevelSnapshot Snapshot,
        bool ShowInputPane);

    private readonly record struct SearchLevelLayout(
        NativeMethods.RECT InputVisibilityButtonRect,
        NativeMethods.RECT SearchDetachButtonRect,
        NativeMethods.RECT SearchEditRect,
        NativeMethods.RECT SearchMoveUpButtonRect,
        NativeMethods.RECT SearchRegexToggleRect,
        NativeMethods.RECT SearchIgnoreCaseToggleRect,
        NativeMethods.RECT SearchInvertMatchToggleRect,
        NativeMethods.RECT SearchResultsRect,
        int SearchResultsDividerY);

    private readonly record struct WindowLayout(
        NativeMethods.RECT ClientRect,
        NativeMethods.RECT TopBarRect,
        NativeMethods.RECT OpenButtonRect,
        NativeMethods.RECT PasteButtonRect,
        NativeMethods.RECT ParserComboRect,
        NativeMethods.RECT HighlightingButtonRect,
        NativeMethods.RECT ThemeButtonRect,
        NativeMethods.RECT RegexReferenceButtonRect,
        NativeMethods.RECT GuideButtonRect,
        NativeMethods.RECT ViewerRect,
        NativeMethods.RECT SearchAreaRect,
        SearchLevelLayout[] SearchLevelLayouts,
        NativeMethods.RECT SearchProgressRect);

    public ViewerWindow(string path)
        : this(LogContentSource.FromFile(path), ThemeSettingsStore.DefaultThemeName)
    {
    }

    public ViewerWindow(LogContentSource contentSource)
        : this(contentSource, ThemeSettingsStore.DefaultThemeName)
    {
    }

    internal ViewerWindow(
        LogContentSource contentSource,
        string configuredThemeName,
        LastOpenedFileState? savedFileStateToConsumeOnInitialOpen = null,
        string? parserRulesPath = null,
        DocumentSessionStore? documentSessionStore = null)
    {
        _memoryEdits = new MemoryDocumentEdits(contentSource, ScheduleMemoryEditDrain, GetMemoryEditViewportOffset,
            OnMemoryEdited, ReportMemoryEditFailure);
        _configuredThemeName = configuredThemeName;
        _parserRulesPath = parserRulesPath ?? DisplayParserRuleStore.StorePath;
        _columnLists = ColumnListStore.ForRules(_parserRulesPath);
        _documentSessionStore = documentSessionStore;
        _savedFileStateToConsumeOnInitialOpen = savedFileStateToConsumeOnInitialOpen;
        _individualFileToRestore = savedFileStateToConsumeOnInitialOpen;
        _startupFileSession = SavedFileSession.FromJson(savedFileStateToConsumeOnInitialOpen?.Session);
        _contentFileSize = contentSource.IsFile
            ? default
            : ContentFileSizeState.Known(contentSource.Length);
    }

    public void Run(DocumentSessionStartup? startup = null)
    {
        _documentStartup = startup;
        if (startup is not null)
        {
            _contentFileSize = default;
        }

        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        string className = CloseAllCoordination.Scope.ViewerClassName;
        AppLog.Instance.Info("window.create.begin", "begin", new LogField("class", className));

        string windowTitle = ComposeWindowTitle();
        NativeMethods.WNDCLASSEXW wc = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW,
            lpfnWndProc = s_wndProc,
            hInstance = hInstance,
            hIcon = AppIcon.Big,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = className,
            hIconSm = AppIcon.Small
        };

        ushort atom = NativeMethods.RegisterClassExW(ref wc);
        if (atom == 0)
        {
            AppLog.Instance.Error(
                "window.create.failed",
                "failed",
                new LogField("class", className),
                new LogField("stage", "register_class_failed"),
                new LogField("reason", "RegisterClassExW failed"));
            throw new InvalidOperationException("RegisterClassExW failed.");
        }

        SavedWindowPlacement? startupPlacement = _startupFileSession?.MainWindow;
        SavedWindowPlacement? savedWindowState = WindowStateStore.CanRestoreSessionPlacement(startupPlacement)
            ? startupPlacement
            : WindowStateStore.Load();
        int initialX = savedWindowState?.Left ?? NativeMethods.CW_USEDEFAULT;
        int initialY = savedWindowState?.Top ?? NativeMethods.CW_USEDEFAULT;
        int initialWidth = savedWindowState?.Width ?? DefaultWindowWidth;
        int initialHeight = savedWindowState?.Height ?? DefaultWindowHeight;
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            className,
            windowTitle,
            NativeMethods.WS_OVERLAPPEDWINDOW | NativeMethods.WS_CLIPCHILDREN,
            initialX,
            initialY,
            initialWidth,
            initialHeight,
            IntPtr.Zero,
            IntPtr.Zero,
            hInstance,
            GCHandle.ToIntPtr(_selfHandle));

        if (_hwnd == IntPtr.Zero)
        {
            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            AppLog.Instance.Error(
                "window.create.failed",
                "failed",
                new LogField("class", className),
                new LogField("stage", "create_window_failed"),
                new LogField("reason", "CreateWindowExW failed"));
            throw new InvalidOperationException("CreateWindowExW failed.");
        }

        NativeMethods.SetWindowTextW(_hwnd, windowTitle);
        AppIcon.ApplyToWindow(_hwnd);
        int showCommand = savedWindowState is null
            ? NativeMethods.SW_SHOWDEFAULT
            : savedWindowState.WindowState == WindowStateStore.MaximizedState
                ? NativeMethods.SW_SHOWMAXIMIZED
                : NativeMethods.SW_SHOWNORMAL;
        StartCoordinationListener();
        ShowInitialWindow(showCommand);
        _ = PostInitialOpenAsync(_hwnd, startup);

        NativeMethods.MSG msg;
        int getMessageResult;
        while ((getMessageResult = NativeMethods.GetMessageW(out msg, IntPtr.Zero, 0, 0)) > 0)
        {
            if (TryHandleKey(msg))
            {
                continue;
            }

            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessageW(ref msg);
        }

        if (getMessageResult < 0)
        {
            throw new InvalidOperationException("GetMessageW failed.");
        }

        AppLog.Instance.Info("shutdown", "normal_exit");
    }

    private string ComposeWindowTitle()
    {
        if (_contentSource.FilePath is not string path)
        {
            return Program.AppTitle + " - " + _contentSource.DisplayName;
        }

        string fileName = Path.GetFileName(path);
        string directory = Path.GetDirectoryName(path) ?? string.Empty;
        return fileName + " - " + Program.AppTitle + " - " + directory;
    }

    private static ViewerWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr ptr = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return WindowHandleTarget.Get<ViewerWindow>(ptr);
    }

    private static ViewerWindow? FromSearchEditHandle(IntPtr hwnd)
    {
        IntPtr parent = NativeMethods.GetParent(hwnd);
        if (parent == IntPtr.Zero)
        {
            return null;
        }

        return FromHandle(parent) ?? DetachedFilterWindow.FromHandle(parent)?.Owner;
    }

    private static IntPtr SearchEditProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        ViewerWindow? self = FromSearchEditHandle(hwnd);
        SearchLevelState? level = self?.FindSearchLevelByEdit(hwnd);
        if (msg == NativeMethods.WM_KEYDOWN &&
            wParam.ToInt32() == NativeMethods.VK_A &&
            IsControlKeyDown() &&
            self is not null)
        {
            NativeMethods.SendMessageW(hwnd, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
            return IntPtr.Zero;
        }

        IntPtr originalProc = level?.OriginalSearchEditProc ?? IntPtr.Zero;
        return originalProc == IntPtr.Zero
            ? NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam)
            : NativeMethods.CallWindowProcW(originalProc, hwnd, msg, wParam, lParam);
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (msg == NativeMethods.WM_NCCREATE)
            {
                NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
                GCHandle handle = GCHandle.FromIntPtr(create.lpCreateParams);
                NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, GCHandle.ToIntPtr(handle));
                return new IntPtr(1);
            }

            ViewerWindow? self = FromHandle(hwnd);
            if (self is null)
            {
                return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            }

            switch (msg)
            {
                case NativeMethods.WM_CREATE:
                    AppTheme.ApplyTopLevelWindow(hwnd);
                    self.OnCreate(hwnd);
                    AppTheme.ApplyChildren(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_SIZE:
                    self.OnSize(wParam.ToInt32());
                    return IntPtr.Zero;
                case NativeMethods.WM_ACTIVATE:
                    self._focusRestore.OnActivate(hwnd, wParam);
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_ENABLE when wParam != IntPtr.Zero:
                    self._focusRestore.OnEnable(hwnd);
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_ACTIVATEAPP when wParam == IntPtr.Zero:
                    self._focusRestore.OnDeactivate(hwnd);
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_SYSCOLORCHANGE:
                case NativeMethods.WM_SETTINGCHANGE when wParam == new IntPtr(NativeMethods.SPI_SETHIGHCONTRAST):
                    self.QueueSystemThemeRefresh();
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_COMMAND:
                    self.OnCommand(wParam, lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_DRAWITEM:
                    if (self.OnDrawItem(lParam))
                    {
                        return new IntPtr(1);
                    }

                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_CTLCOLOREDIT:
                case NativeMethods.WM_CTLCOLORLISTBOX:
                case NativeMethods.WM_CTLCOLORBTN:
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return AppTheme.HandleControlColor(msg, wParam, lParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_TIMER:
                    self.OnTimer((nuint)wParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_KEYDOWN:
                    if (self.OnKeyDown(wParam.ToInt32()))
                    {
                        return IntPtr.Zero;
                    }

                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_ERASEBKGND:
                    return new IntPtr(1);
                case NativeMethods.WM_PAINT:
                    self.OnPaint();
                    return IntPtr.Zero;
                case NativeMethods.WM_SETCURSOR:
                    if (self.OnSetCursor())
                    {
                        return new IntPtr(1);
                    }

                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_MOUSEMOVE:
                    self.OnMouseMove(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_LBUTTONUP:
                    self.OnLButtonUp();
                    return IntPtr.Zero;
                case NativeMethods.WM_DROPFILES:
                    self.OnFilesDropped(wParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_BEGIN_OPEN:
                    self.BeginInitialOpen();
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_COORDINATION:
                    self.DispatchCoordinationRequest();
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_COORDINATION_LISTEN:
                    self.ResumeCoordinationListener();
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_CLOSE_ALL_FAILED:
                    self.ShowCloseAllError();
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_RESERVATION_RELEASED:
                    self.ResumeAfterReservation();
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_OPEN_COMPLETE:
                    self.OnOpenComplete(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_MEMORY_EDITS:
                    self._memoryEditDrainPosted = false;
                    if (!self._closing)
                    {
                        self._memoryEdits.Drain();
                    }
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_SEARCH_COMPLETE:
                    self.OnSearchUpdate(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_FILE_CHANGED:
                    self.OnFileChanged(wParam.ToInt64());
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_PASTE_COMPLETE:
                    self.OnPastedTextLaunchComplete(lParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_APP_RESTORE_WINDOW_FOCUS:
                    if (!self._closing)
                    {
                        self._focusRestore.Restore(hwnd, wParam);
                    }

                    return IntPtr.Zero;
                case NativeMethods.WM_APP_REFRESH_SYSTEM_THEME:
                    self.RefreshSystemTheme();
                    return IntPtr.Zero;
                case NativeMethods.WM_CLOSE:
                    if (self._closing)
                    {
                        return IntPtr.Zero;
                    }

                    ConfigurationWindowCloseResult configurationClose =
                        AuxiliaryWindowRegistry.TryCloseTopConfigurationWindow();
                    if (configurationClose == ConfigurationWindowCloseResult.KeptOpen)
                    {
                        self.EndCloseAll();
                        return IntPtr.Zero;
                    }

                    if (configurationClose == ConfigurationWindowCloseResult.Closed)
                    {
                        NativeMethods.PostMessageW(hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        return IntPtr.Zero;
                    }

                    if (!self.TrySaveDocumentSession())
                    {
                        self.EndCloseAll();
                        return IntPtr.Zero;
                    }

                    self._closing = true;
                    self._memoryEdits.CancelDocument();
                    self.SaveWindowState();
                    AuxiliaryWindowRegistry.CloseAll();
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                case NativeMethods.WM_DESTROY:
                    self._closing = true;
                    self._memoryEdits.CancelDocument();
                    NativeMethods.DragAcceptFiles(hwnd, false);
                    self.SaveWindowState();
                    self.DisposeResources();
                    NativeMethods.PostQuitMessage(0);
                    return IntPtr.Zero;
                case NativeMethods.WM_NCDESTROY:
                    self.DisposeResources();
                    NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
                    if (self._selfHandle.IsAllocated)
                    {
                        self._selfHandle.Free();
                    }

                    self._hwnd = IntPtr.Zero;
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
                default:
                    return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
            }
        }
        catch (Exception ex)
        {
            AppLog.Instance.Fatal(
                "runtime.fatal",
                "window_proc_exception",
                new LogField("messageId", msg.ToString()),
                new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
                new LogField("message", ex.Message));
            AppLog.Instance.Flush();
            Environment.FailFast("Unexpected runtime fatal.", ex);
            return IntPtr.Zero;
        }
    }

    private void OnCreate(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _font = CreateContentFont(NativeMethods.FW_NORMAL, italic: false);

        if (_font == IntPtr.Zero)
        {
            _font = NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT);
        }

        _boldFont = CreateContentFont(NativeMethods.FW_BOLD, italic: false);
        _italicFont = CreateContentFont(NativeMethods.FW_NORMAL, italic: true);
        _boldItalicFont = CreateContentFont(NativeMethods.FW_BOLD, italic: true);
        _searchInputVisibilityFont = CreateSearchInputVisibilityFont();
        if (_searchInputVisibilityFont == IntPtr.Zero)
        {
            _searchInputVisibilityFont = _font;
        }

        MeasureFont();

        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        CreateParserControls(hInstance);
        CreateTooltipWindow(hInstance);
        _themeTooltipText = AddButtonTooltip(_themeButton, "Themes");
        _regexReferenceTooltipText = AddButtonTooltip(_regexReferenceButton, "Regex reference");
        _guideTooltipText = AddButtonTooltip(_guideButton, "LogBlade guide");
        LoadInitialParser();

        ReloadHighlightRules();

        _mainPane = new ViewportPaneWindow(
            _font,
            _lineHeight,
            _charWidth,
            boldFont: _boldFont,
            italicFont: _italicFont,
            boldItalicFont: _boldItalicFont,
            onUsefulPaint: OnMainPaneUsefulPaint,
            onPasteRequested: OpenClipboardText,
            reserveMemoryEdit: ReservePaneMemoryEdit,
            onRowDetailsRequested: OpenRowDetails);
        _mainPane.Create(_hwnd, hInstance);
        _mainPane.SetHighlightRules(_compiledHighlightRules);
        _mainPane.SetStatus("Loading file...");

        CreateSearchLevel(hInstance);
        ApplyParserFilterSearchLevels(GetValidEffectiveParserRule());
        if (_documentStartup is not null)
        {
            SetSessionControlsEnabled(false);
        }

        UpdateLayout();
        NativeMethods.DragAcceptFiles(_hwnd, true);
    }

    private void CreateParserControls(IntPtr hInstance)
    {
        _openButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Open...",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_openButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for open button.");
        }

        _pasteButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Paste",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_pasteButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for paste button.");
        }

        _parserCombo = NativeMethods.CreateWindowExW(
            0,
            "COMBOBOX",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWNLIST | NativeMethods.CBS_OWNERDRAWFIXED | NativeMethods.CBS_HASSTRINGS,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (_parserCombo == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for parser combo.");
        }

        NativeMethods.SendMessageW(_openButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(_pasteButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(_parserCombo, NativeMethods.WM_SETFONT, _font, new IntPtr(1));

        _highlightingButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Highlighting",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_highlightingButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for highlighting button.");
        }

        NativeMethods.SendMessageW(_highlightingButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));

        _themeButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            ThemeGlyph,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_themeButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for theme button.");
        }

        NativeMethods.SendMessageW(
            _themeButton,
            NativeMethods.WM_SETFONT,
            _searchInputVisibilityFont,
            new IntPtr(1));

        _regexReferenceButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            ".*",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_regexReferenceButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for Regex reference button.");
        }

        NativeMethods.SendMessageW(_regexReferenceButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));

        _guideButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "?",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (_guideButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for LogBlade guide button.");
        }

        NativeMethods.SendMessageW(_guideButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
    }

    private void CreateTooltipWindow(IntPtr hInstance)
    {
        NativeMethods.INITCOMMONCONTROLSEX controls = new()
        {
            dwSize = (uint)Marshal.SizeOf<NativeMethods.INITCOMMONCONTROLSEX>(),
            dwICC = NativeMethods.ICC_WIN95_CLASSES
        };
        NativeMethods.InitCommonControlsEx(ref controls);
        _tooltipWindow = NativeMethods.CreateWindowExW(
            NativeMethods.WS_EX_TOPMOST,
            NativeMethods.TOOLTIPS_CLASS,
            string.Empty,
            NativeMethods.WS_POPUP | NativeMethods.TTS_ALWAYSTIP | NativeMethods.TTS_NOPREFIX,
            0,
            0,
            0,
            0,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        AppTheme.ApplyTooltip(_tooltipWindow);
    }

    private IntPtr AddButtonTooltip(IntPtr button, string text)
    {
        if (_tooltipWindow == IntPtr.Zero || button == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        IntPtr tooltipText = Marshal.StringToHGlobalUni(text);
        NativeMethods.TOOLINFOW toolInfo = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.TOOLINFOW>(),
            uFlags = NativeMethods.TTF_IDISHWND | NativeMethods.TTF_SUBCLASS,
            hwnd = _hwnd,
            uId = (nuint)button,
            lpszText = tooltipText
        };
        IntPtr toolInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.TOOLINFOW>());
        try
        {
            Marshal.StructureToPtr(toolInfo, toolInfoPointer, fDeleteOld: false);
            NativeMethods.SendMessageW(
                _tooltipWindow,
                NativeMethods.TTM_ADDTOOLW,
                IntPtr.Zero,
                toolInfoPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(toolInfoPointer);
        }

        return tooltipText;
    }

    private void RemoveButtonTooltip(IntPtr button, ref IntPtr tooltipText)
    {
        if (_tooltipWindow != IntPtr.Zero && button != IntPtr.Zero)
        {
            NativeMethods.TOOLINFOW toolInfo = new()
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.TOOLINFOW>(),
                uFlags = NativeMethods.TTF_IDISHWND | NativeMethods.TTF_SUBCLASS,
                hwnd = _hwnd,
                uId = (nuint)button,
                lpszText = tooltipText
            };
            IntPtr toolInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.TOOLINFOW>());
            try
            {
                Marshal.StructureToPtr(toolInfo, toolInfoPointer, fDeleteOld: false);
                NativeMethods.SendMessageW(
                    _tooltipWindow,
                    NativeMethods.TTM_DELTOOLW,
                    IntPtr.Zero,
                    toolInfoPointer);
            }
            finally
            {
                Marshal.FreeHGlobal(toolInfoPointer);
            }
        }

        if (tooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(tooltipText);
            tooltipText = IntPtr.Zero;
        }
    }

    private void AddSearchInputTooltip(SearchLevelState level)
    {
        SetSearchInputTooltip(level, NativeMethods.TTM_ADDTOOLW);
    }

    private void UpdateSearchInputTooltip(SearchLevelState level)
    {
        SetSearchInputTooltip(level, NativeMethods.TTM_UPDATETIPTEXTW);
    }

    private void SetSearchInputTooltip(SearchLevelState level, uint message)
    {
        if (_tooltipWindow == IntPtr.Zero || level.InputVisibilityButton == IntPtr.Zero)
        {
            return;
        }

        IntPtr nextText = Marshal.StringToHGlobalUni(
            level.ShowInputPane ? "Hide input view" : "Show input view");
        NativeMethods.TOOLINFOW toolInfo = CreateSearchInputToolInfo(level, nextText);
        IntPtr toolInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.TOOLINFOW>());
        try
        {
            Marshal.StructureToPtr(toolInfo, toolInfoPointer, fDeleteOld: false);
            NativeMethods.SendMessageW(_tooltipWindow, message, IntPtr.Zero, toolInfoPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(toolInfoPointer);
        }

        if (level.InputTooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(level.InputTooltipText);
        }

        level.InputTooltipText = nextText;
    }

    private void RemoveSearchInputTooltip(SearchLevelState level)
    {
        if (_tooltipWindow != IntPtr.Zero && level.InputVisibilityButton != IntPtr.Zero)
        {
            NativeMethods.TOOLINFOW toolInfo = CreateSearchInputToolInfo(
                level,
                level.InputTooltipText);
            IntPtr toolInfoPointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.TOOLINFOW>());
            try
            {
                Marshal.StructureToPtr(toolInfo, toolInfoPointer, fDeleteOld: false);
                NativeMethods.SendMessageW(
                    _tooltipWindow,
                    NativeMethods.TTM_DELTOOLW,
                    IntPtr.Zero,
                    toolInfoPointer);
            }
            finally
            {
                Marshal.FreeHGlobal(toolInfoPointer);
            }
        }

        if (level.InputTooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(level.InputTooltipText);
            level.InputTooltipText = IntPtr.Zero;
        }
    }

    private NativeMethods.TOOLINFOW CreateSearchInputToolInfo(SearchLevelState level, IntPtr text) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NativeMethods.TOOLINFOW>(),
        uFlags = NativeMethods.TTF_IDISHWND | NativeMethods.TTF_SUBCLASS,
        hwnd = _hwnd,
        uId = (nuint)level.InputVisibilityButton,
        lpszText = text
    };

    private bool ReloadHighlightRules()
    {
        if (!HighlightRuleStore.TryLoad(out List<HighlightRule> rules, out Exception? error))
        {
            LogConfigurationReloadFailure("highlighting", HighlightRuleStore.StorePath, error);
            return false;
        }

        _highlightRules = rules;
        _compiledHighlightRules = HighlightRuleCompiler.Compile(_highlightRules);
        ApplyHighlightRulesToPanes();
        return true;
    }

    private void ApplyHighlightRulesToPanes()
    {
        _mainPane?.SetHighlightRules(_compiledHighlightRules);
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            _searchLevels[i].ResultsPane?.SetHighlightRules(_compiledHighlightRules);
        }

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            foreach (SearchLevelState level in branch.Levels)
            {
                level.ResultsPane?.SetHighlightRules(_compiledHighlightRules);
            }
        }
    }

    private void OpenHighlightRuleManager()
    {
        if (_configurationWindowOpen)
        {
            return;
        }

        ReloadHighlightRules();
        HighlightRuleManagerWindow manager = new(_highlightRules, ApplyHighlightRulePreview);
        bool saved;
        _configurationWindowOpen = true;
        try
        {
            saved = manager.ShowModal(_hwnd, TryHandleKeyDuringConfiguration);
        }
        finally
        {
            _configurationWindowOpen = false;
        }

        if (_closing)
        {
            return;
        }

        if (saved)
        {
            ReloadHighlightRules();
            return;
        }

        _compiledHighlightRules = HighlightRuleCompiler.Compile(_highlightRules);
        ApplyHighlightRulesToPanes();
    }

    private void OpenRegexReference()
    {
        if (_regexReferenceWindow is not null)
        {
            _regexReferenceWindow.Activate();
            return;
        }

        TextReferenceWindow window = new(
            "Regex reference",
            RegexReferenceContent.Text,
            () => _regexReferenceWindow = null);
        _regexReferenceWindow = window;
        try
        {
            window.Show(_hwnd);
        }
        catch
        {
            _regexReferenceWindow = null;
            window.Dispose();
            throw;
        }
    }

    private void OpenGuide()
    {
        if (_guideWindow is not null)
        {
            _guideWindow.Activate();
            return;
        }

        LogBladeGuideWindow window = new(() => _guideWindow = null);
        _guideWindow = window;
        try
        {
            window.Show(_hwnd);
        }
        catch
        {
            _guideWindow = null;
            window.Dispose();
            throw;
        }
    }

    private void ApplyHighlightRulePreview(IReadOnlyList<HighlightRule> rules)
    {
        if (_closing)
        {
            return;
        }

        _compiledHighlightRules = HighlightRuleCompiler.Compile(rules);
        ApplyHighlightRulesToPanes();
    }

    private void LoadInitialParser()
    {
        ReloadParserRules(_savedFileStateToConsumeOnInitialOpen?.Parser ?? default);
        if (_savedFileStateToConsumeOnInitialOpen is not null)
        {
            _resetParserFilterInputVisibilityOnNextApply = true;
        }
        else if (_contentSource.FilePath is string initialFilePath)
        {
            SelectParserForFile(initialFilePath, reloadRules: false);
        }
    }

    private bool ReloadParserRules(ParserSelection selection)
    {
        if (_parserCombo == IntPtr.Zero)
        {
            return false;
        }

        if (!DisplayParserRuleStore.TryLoad(_parserRulesPath, out List<DisplayParserRule> rules, out Exception? error))
        {
            LogConfigurationReloadFailure("parser", _parserRulesPath, error);
            if (_openRuleManager is null)
            {
                return false;
            }

            // The manager may have saved rules that are not in the old combo yet.
            rules = [.. _openRuleManager.SavedRules];
        }

        if (!_columnLists.TryReload(out Exception? columnListsError))
        {
            LogConfigurationReloadFailure("column_lists", _columnLists.FilePath, columnListsError);
        }

        rules.ForEach(_columnLists.Resolve);
        _parserRules = rules;
        _updatingParserCombo = true;
        NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
        NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, NoParserText);
        for (int i = 0; i < _parserRules.Count; i++)
        {
            if (DisplayParserRuleConfigurationValidator.HasUnsupportedMode(_parserRules[i]))
            {
                AppLog.Instance.Error("parser.unsupported_mode", "ignored", new LogField("parser", _parserRules[i].Name));
            }

            NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, _parserRules[i].Name);
        }

        NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, ConfigureParserText);
        _selectedParserRuleIndex = selection.ResolveIndex(_parserRules);
        SetParserComboSelection(_selectedParserRuleIndex);
        _updatingParserCombo = false;
        return true;
    }

    private static void LogConfigurationReloadFailure(string configuration, string path, Exception? error)
    {
        AppLog.Instance.Error(
            "configuration.reload_failed",
            "failed",
            new LogField("configuration", configuration),
            new LogField("path", path),
            new LogField("type", error?.GetType().FullName),
            new LogField("reason", error?.Message));
    }

    private void ReloadParserRulesForDropdown()
    {
        if (_configurationWindowOpen)
        {
            return;
        }

        DisplayParserRule? previousRule = GetValidEffectiveParserRule();
        ParserSelection selection = SelectedParser;
        if (!ReloadParserRules(selection))
        {
            return;
        }

        if (selection.Name is not null && _selectedParserRuleIndex < 0)
        {
            _resetParserFilterInputVisibilityOnNextApply = true;
        }

        ApplyParserRuleChangeIfNeeded(previousRule);
    }

    private void SetParserComboSelection(int ruleIndex)
    {
        int comboIndex = ruleIndex >= 0 ? ruleIndex + 1 : 0;
        SetParserComboIndex(comboIndex);
    }

    private void SetParserComboIndex(int comboIndex)
    {
        NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_SETCURSEL, new IntPtr(comboIndex), IntPtr.Zero);
    }

    internal static int ResolveParserRuleIndexForFile(
        IReadOnlyList<DisplayParserRule> rules,
        string path,
        int currentRuleIndex,
        Action<DisplayParserRule, ArgumentException>? onInvalidPattern = null)
    {
        string fileName = Path.GetFileName(path);
        if (fileName.Length > 0)
        {
            for (int i = 0; i < rules.Count; i++)
            {
                DisplayParserRule rule = rules[i];
                try
                {
                    if (DisplayParserFileNameMatcher.IsMatch(rule.FileNameRegex, fileName) &&
                        !DisplayParserRuleConfigurationValidator.HasUnsupportedMode(rule))
                    {
                        return i;
                    }
                }
                catch (ArgumentException ex)
                {
                    onInvalidPattern?.Invoke(rule, ex);
                }
            }
        }

        return currentRuleIndex >= 0 && currentRuleIndex < rules.Count
            ? currentRuleIndex
            : -1;
    }

    private void SelectParserForFile(string path, bool reloadRules)
    {
        if (reloadRules)
        {
            _ = ReloadParserRules(ActiveParserSelection);
        }

        int nextRuleIndex = ResolveParserRuleIndexForFile(
            _parserRules,
            path,
            _selectedParserRuleIndex,
            (rule, error) => AppLog.Instance.Error(
                "parser.auto_select.invalid_pattern",
                "ignored",
                new LogField("parser", rule.Name),
                new LogField("pattern", rule.FileNameRegex),
                new LogField("file", Path.GetFileName(path)),
                new LogField("reason", error.Message)));
        if (nextRuleIndex != _selectedParserRuleIndex)
        {
            _selectedParserRuleIndex = nextRuleIndex;
            _resetParserFilterInputVisibilityOnNextApply = true;
            SetParserComboSelection(_selectedParserRuleIndex);
        }

        if (_openRuleManager is not null)
        {
            // The new file uses the saved rule, not a preview from the previous document.
            _openRuleManager.SynchronizeForFile(_parserRules, SelectedParser);
            _parserPreviewActive = false;
            _previewParserRule = null;
        }

        if (_searchLevels.Count > 0)
        {
            ApplyParserFilterSearchLevels(GetValidEffectiveParserRule());
            UpdateLayout();
        }
    }

    private DisplayParserRule? SelectedParserRule =>
        _selectedParserRuleIndex >= 0 && _selectedParserRuleIndex < _parserRules.Count
            ? _parserRules[_selectedParserRuleIndex]
            : null;

    private ParserSelection SelectedParser => ParserSelection.From(SelectedParserRule);

    private ParserSelection ActiveParserSelection => _openRuleManager?.ActiveSelection ?? SelectedParser;

    private DisplayParserRule? ActiveParserRule => _parserPreviewActive ? _previewParserRule : SelectedParserRule;

    private DisplayParserRule? GetEffectiveParserRule()
    {
        DisplayParserRule? rule = ActiveParserRule;
        return rule is not null && !DisplayParserRuleConfigurationValidator.HasUnsupportedMode(rule)
            ? rule.Clone()
            : null;
    }

    private DisplayParserRule? GetEffectiveMainParserRule() =>
        DisplayParserEvaluator.CreateRuleBeforeFirstFilter(GetEffectiveParserRule());

    /// <summary>The Filters of an invalid rule are not on the screen, so a search uses only the text of the main viewer.</summary>
    private DisplayParserRule? GetEffectiveSearchParserRule() =>
        GetValidEffectiveParserRule() ?? GetEffectiveMainParserRule();

    private void OnParserSelectionChanged()
    {
        DisplayParserRule? previousRule = GetValidEffectiveParserRule();
        int selected = NativeMethods.SendMessageW(_parserCombo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32();
        int configureIndex = _parserRules.Count + 1;
        if (selected == configureIndex)
        {
            if (_configurationWindowOpen)
            {
                SetParserComboSelection(_selectedParserRuleIndex);
                return;
            }

            OpenRuleManager();
            return;
        }

        _selectedParserRuleIndex = selected > 0 && selected <= _parserRules.Count ? selected - 1 : -1;
        _resetParserFilterInputVisibilityOnNextApply = true;
        ApplyParserRuleChangeIfNeeded(previousRule);
    }

    private void OpenRuleManager()
    {
        if (_configurationWindowOpen)
        {
            return;
        }

        DisplayParserRule? ruleBeforeReload = GetValidEffectiveParserRule();
        if (ReloadParserRules(SelectedParser))
        {
            ApplyParserRuleChangeIfNeeded(ruleBeforeReload);
        }

        ParserSelection active = SelectedParser;
        RuleManagerWindow manager = new(
            _parserRules,
            active.Name,
            CreateDefaultParserRuleSample(),
            ApplyParserPreview,
            ResetParserFilterInputVisibilityForRuleSelection,
            _parserRulesPath,
            _columnLists);
        ParserSelection selection;
        SetParserComboIndex(_parserRules.Count + 1);
        NativeMethods.EnableWindow(_parserCombo, false);
        NativeMethods.EnableWindow(_highlightingButton, false);
        _configurationWindowOpen = true;
        DisplayParserRule? effectiveRuleBeforeClose = null;
        _openRuleManager = manager;
        try
        {
            selection = manager.ShowModal(_hwnd, TryHandleKeyDuringConfiguration);
            if (!_closing)
            {
                effectiveRuleBeforeClose = GetValidEffectiveParserRule();
            }
        }
        finally
        {
            _openRuleManager = null;
            _configurationWindowOpen = false;
            if (!_closing)
            {
                NativeMethods.EnableWindow(_parserCombo, true);
                NativeMethods.EnableWindow(_highlightingButton, true);
            }

            _parserPreviewActive = false;
            _previewParserRule = null;
        }

        if (_closing)
        {
            return;
        }

        if (!SelectedParser.HasSameIdentity(selection))
        {
            _resetParserFilterInputVisibilityOnNextApply = true;
        }

        ReloadParserRules(selection);
        ApplyParserRuleChangeIfNeeded(effectiveRuleBeforeClose);
    }

    private void ApplyParserPreview(DisplayParserRule? rule)
    {
        if (_closing)
        {
            return;
        }

        DisplayParserRule? previousRule = GetValidEffectiveParserRule();
        DisplayParserRule? validRule = null;
        if (rule is not null)
        {
            try
            {
                DisplayParserEvaluator.ValidateRule(rule);
                validRule = rule.Clone();
                _columnLists.Resolve(validRule);
            }
            catch (ArgumentException)
            {
                validRule = null;
            }
        }

        _parserPreviewActive = true;
        _previewParserRule = validRule;
        ApplyParserRuleChangeIfNeeded(previousRule);
    }

    private DisplayParserRule? GetValidEffectiveParserRule()
    {
        DisplayParserRule? rule = GetEffectiveParserRule();
        if (rule is null)
        {
            return null;
        }

        // Rules are replaced and never changed, so each one is validated once. Each key typed in a Filter comes here.
        if (!ReferenceEquals(_lastValidatedParserRule, ActiveParserRule))
        {
            try
            {
                DisplayParserEvaluator.ValidateRule(rule);
                _lastValidatedParserRuleIsValid = true;
            }
            catch (ArgumentException)
            {
                _lastValidatedParserRuleIsValid = false;
            }

            _lastValidatedParserRule = ActiveParserRule;
        }

        return _lastValidatedParserRuleIsValid ? rule : null;
    }

    private void ApplyParserRuleChangeIfNeeded(DisplayParserRule? previousRule)
    {
        DisplayParserRule? currentRule = GetValidEffectiveParserRule();
        if (!DisplayParserRuleProcessingComparer.AreEquivalent(previousRule, currentRule))
        {
            ApplyParserRuleChange();
            return;
        }

        if (_resetParserFilterInputVisibilityOnNextApply)
        {
            ApplyParserFilterSearchLevels(currentRule);
            UpdateLayout();
        }
    }

    private void ResetParserFilterInputVisibilityForRuleSelection()
    {
        _resetParserFilterInputVisibilityOnNextApply = true;
    }

    private bool OnKeyDown(int key)
    {
        if (key == NativeMethods.VK_O && IsControlKeyDown())
        {
            OpenFileInCurrentWindow();
            return true;
        }

        if (key == NativeMethods.VK_V && IsControlKeyDown() && !IsShiftKeyDown())
        {
            OpenClipboardText();
            return true;
        }

        return false;
    }

    private bool TryHandleKey(NativeMethods.MSG message) =>
        _exportWindow?.TryHandleMessage(message) == true ||
        TryHandleGlobalShortcut(message) ||
        _detachedSearchBranches.Any(branch => branch.Window?.TryHandleTabNavigation(message) == true) ||
        TryHandleTabNavigation(message);

    // The viewer stays usable while a configuration is open, so the message loop of the configuration runs this.
    // What is typed in the configuration is not for the viewer, except Ctrl+W and Ctrl+Shift+W.
    private bool TryHandleKeyDuringConfiguration(NativeMethods.MSG message) =>
        (message.wParam == new IntPtr(NativeMethods.VK_W) || !IsConfigurationControl(message.hwnd)) &&
        TryHandleKey(message);

    // The row details are registered with the configuration windows, but stay open beside the viewer.
    private bool IsConfigurationControl(IntPtr control) =>
        NativeMethods.GetAncestor(control, NativeMethods.GA_ROOT) != _rowDetails?.Hwnd &&
        AuxiliaryWindowRegistry.IsConfigurationControl(_hwnd, control);

    private bool TryHandleGlobalShortcut(NativeMethods.MSG message)
    {
        if (message.message != NativeMethods.WM_KEYDOWN)
        {
            return false;
        }

        return TryHandleViewerKeyDown(message, IsControlKeyDown(), IsShiftKeyDown(),
            (NativeMethods.GetKeyState(NativeMethods.VK_MENU) & 0x8000) != 0);
    }

    internal bool TryHandleViewerKeyDown(NativeMethods.MSG message, bool control, bool shift, bool alt)
    {
        int key = message.wParam.ToInt32();
        if (key == NativeMethods.VK_W)
        {
            if (!control || alt || _hwnd == IntPtr.Zero || message.hwnd == IntPtr.Zero ||
                (!IsViewerShortcutTarget(message.hwnd) &&
                    !AuxiliaryWindowRegistry.IsConfigurationControl(_hwnd, message.hwnd)))
            {
                return false;
            }

            if ((message.lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) == 0)
            {
                if (shift)
                {
                    RequestCloseAll(message.hwnd);
                }
                else
                {
                    NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }
            }

            return true;
        }

        if (_documentStartup is not null && control && IsViewerShortcutTarget(message.hwnd))
        {
            if (key is NativeMethods.VK_S or NativeMethods.VK_V)
            {
                return true;
            }

            if (key == NativeMethods.VK_O && !shift)
            {
                if ((message.lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) == 0)
                {
                    OpenFileInCurrentWindow();
                }

                return true;
            }
        }

        if (!control && !shift && !alt && TryHandleRowDetailsKey(message, key))
        {
            return true;
        }

        if (key is (NativeMethods.VK_UP or NativeMethods.VK_DOWN))
        {
            return !shift &&
                TryFocusAdjacentSearchControl(message.hwnd, moveBackward: key == NativeMethods.VK_UP);
        }

        if (key is (NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT or NativeMethods.VK_RETURN))
        {
            if (shift || control)
            {
                return false;
            }

            bool repeated = (message.lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) != 0;
            if (!alt && TryHandleToolbarKey(message.hwnd, key, repeated))
            {
                return true;
            }

            return key == NativeMethods.VK_RETURN
                ? TryActivateFocusedSearchButton(message.hwnd, repeated)
                : TryFocusAdjacentSearchControl(
                    message.hwnd,
                    moveBackward: key == NativeMethods.VK_LEFT,
                    horizontally: true,
                    repeated: repeated);
        }

        if (!control)
        {
            return false;
        }

        uint clipboardMessage = key switch
        {
            NativeMethods.VK_C => NativeMethods.WM_COPY,
            NativeMethods.VK_INSERT when !shift => NativeMethods.WM_COPY,
            NativeMethods.VK_X when !shift => NativeMethods.WM_CUT,
            _ => 0
        };
        if (clipboardMessage != 0 && !alt &&
            message.hwnd != IntPtr.Zero && message.hwnd == NativeMethods.GetFocus() &&
            FindSearchLevelByEdit(message.hwnd) is not null)
        {
            if (clipboardMessage == NativeMethods.WM_CUT)
            {
                if ((NativeMethods.GetWindowLongPtrW(message.hwnd, NativeMethods.GWL_STYLE).ToInt64() & NativeMethods.ES_READONLY) != 0)
                {
                    return false;
                }

                NativeMethods.SendMessageW(message.hwnd, NativeMethods.EM_GETSEL, out int start, out int end);
                if (start == end)
                {
                    return false;
                }
            }

            NativeMethods.SendMessageW(message.hwnd, clipboardMessage, IntPtr.Zero, IntPtr.Zero);
            return true;
        }

        if (key == NativeMethods.VK_TAB)
        {
            return TryHandleToolbarKey(message.hwnd, key, repeated: false, moveBackward: shift) ||
                TryFocusAdjacentPane(message.hwnd, moveBackward: shift);
        }

        if (key == NativeMethods.VK_V &&
            shift &&
            !_contentSource.IsFile &&
            IsViewerShortcutTarget(message.hwnd))
        {
            AppendClipboardTextToMemory(message.hwnd);
            return true;
        }

        if (key != NativeMethods.VK_S)
        {
            return false;
        }

        if (shift)
        {
            ExportCurrentOutput(message.hwnd);
        }
        else
        {
            SaveCurrentOutput(message.hwnd);
        }

        return true;
    }

    private bool TryHandleToolbarKey(IntPtr hwnd, int key, bool repeated, bool moveBackward = false)
    {
        if (hwnd == IntPtr.Zero || hwnd != NativeMethods.GetFocus())
        {
            return false;
        }

        ReadOnlySpan<IntPtr> controls =
            [_openButton, _pasteButton, _parserCombo, _highlightingButton, _themeButton, _regexReferenceButton, _guideButton];
        int index = controls.IndexOf(hwnd);
        if (index < 0 || !CanFocus(hwnd))
        {
            return false;
        }

        bool isParserCombo = hwnd == _parserCombo;
        if (key == NativeMethods.VK_RETURN && repeated)
        {
            return true;
        }

        if (isParserCombo && NativeMethods.SendMessageW(
                hwnd, NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero)
        {
            return false;
        }

        if (key == NativeMethods.VK_TAB)
        {
            return TryFocusAdjacentPane(hwnd, moveBackward, fromToolbar: true);
        }

        if (key == NativeMethods.VK_RETURN)
        {
            if (isParserCombo)
            {
                NativeMethods.SendMessageW(hwnd, NativeMethods.CB_SHOWDROPDOWN, new IntPtr(1), IntPtr.Zero);
            }
            else
            {
                NativeMethods.SendMessageW(hwnd, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
            }

            return true;
        }

        int step = key == NativeMethods.VK_LEFT ? -1 : 1;
        for (int i = index + step; i >= 0 && i < controls.Length; i += step)
        {
            if (CanFocus(controls[i]))
            {
                AppTheme.ShowKeyboardFocusCues(_hwnd);
                NativeMethods.SetFocus(controls[i]);
                break;
            }
        }

        return true;

        static bool CanFocus(IntPtr control) =>
            control != IntPtr.Zero && NativeMethods.IsWindowVisible(control) && NativeMethods.IsWindowEnabled(control);
    }

    private SearchBranchState? FindShortcutBranch(IntPtr hwnd) =>
        TryGetMainWindowTabChild(hwnd, out _)
            ? _rootSearchBranch
            : _detachedSearchBranches.Find(branch => branch.Window?.Contains(hwnd) == true);

    private bool TryActivateFocusedSearchButton(IntPtr hwnd, bool repeated)
    {
        if (hwnd == IntPtr.Zero ||
            hwnd != NativeMethods.GetFocus() ||
            !NativeMethods.IsWindowVisible(hwnd) ||
            !NativeMethods.IsWindowEnabled(hwnd) ||
            FindShortcutBranch(hwnd) is not SearchBranchState branch ||
            !branch.Levels.Exists(level => level.SearchEdit != hwnd && level.RowControls.IndexOf(hwnd) >= 0))
        {
            return false;
        }

        if (!repeated)
        {
            NativeMethods.SendMessageW(hwnd, NativeMethods.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
        }

        return true;
    }

    private bool TryFocusAdjacentPane(IntPtr focusedHwnd, bool moveBackward, bool fromToolbar = false)
    {
        SearchBranchState? branch = FindShortcutBranch(focusedHwnd);
        if (branch is null)
        {
            return false;
        }

        int activeLevelCount = Math.Min(branch.ActiveLevelCount, branch.Levels.Count);
        int levelIndex = focusedHwnd == IntPtr.Zero
            ? -1
            : branch.Levels.FindIndex(level => level.RowControls.IndexOf(focusedHwnd) >= 0);
        if (levelIndex >= 0)
        {
            int startIndex = moveBackward ? Math.Min(levelIndex, activeLevelCount) - 1 : levelIndex;
            int step = moveBackward ? -1 : 1;
            for (int i = startIndex; i >= 0 && i < activeLevelCount; i += step)
            {
                if (TryGetFocusablePane(branch.Levels[i].ResultsPane, out IntPtr resultHwnd))
                {
                    FocusKeyboardTabTarget(branch.Window?.Hwnd ?? _hwnd, resultHwnd);
                    return true;
                }
            }

            if (moveBackward && branch.IsRoot && TryGetFocusablePane(_mainPane, out IntPtr logHwnd))
            {
                FocusKeyboardTabTarget(_hwnd, logHwnd);
                return true;
            }
        }

        List<IntPtr> visiblePanes = EnumerateFocusablePanes(branch).ToList();
        int focusedIndex = levelIndex >= 0 ? -1 : visiblePanes.FindIndex(pane =>
            pane == focusedHwnd || NativeMethods.IsChild(pane, focusedHwnd));
        bool atWindowBoundary = levelIndex >= 0 ||
            (fromToolbar && (moveBackward || visiblePanes.Count == 0)) ||
            (focusedIndex >= 0 && (moveBackward ? focusedIndex == 0 : focusedIndex == visiblePanes.Count - 1));
        if (atWindowBoundary && focusedHwnd == NativeMethods.GetFocus() &&
            TryFocusPaneInAdjacentWindow(branch, moveBackward))
        {
            return true;
        }

        int nextIndex = GetNextPaneFocusIndex(visiblePanes.Count, focusedIndex, moveBackward);
        if (nextIndex < 0)
        {
            return levelIndex >= 0 || fromToolbar;
        }

        if (nextIndex != focusedIndex)
        {
            FocusKeyboardTabTarget(branch.Window?.Hwnd ?? _hwnd, visiblePanes[nextIndex]);
        }

        return true;
    }

    private bool TryFocusPaneInAdjacentWindow(SearchBranchState currentBranch, bool moveBackward)
    {
        if (_detachedSearchBranches.Count == 0)
        {
            return false;
        }

        SearchBranchState[] branches = _detachedSearchBranches.OrderBy(branch => branch.Number).Prepend(_rootSearchBranch).ToArray();
        int currentIndex = Array.IndexOf(branches, currentBranch);
        int step = moveBackward ? -1 : 1;
        for (int distance = 1; distance < branches.Length; distance++)
        {
            SearchBranchState branch = branches[(currentIndex + step * distance + branches.Length) % branches.Length];
            IntPtr host = branch.IsRoot ? _hwnd : branch.Window?.Hwnd ?? IntPtr.Zero;
            if (host == IntPtr.Zero || !NativeMethods.IsWindowVisible(host) ||
                !NativeMethods.IsWindowEnabled(host) || NativeMethods.IsIconic(host))
            {
                continue;
            }

            IEnumerable<IntPtr> panes = EnumerateFocusablePanes(branch);
            IntPtr target = moveBackward ? panes.LastOrDefault() : panes.FirstOrDefault();
            if (target == IntPtr.Zero)
            {
                continue;
            }

            NativeMethods.SetActiveWindow(host);
            if (NativeMethods.GetActiveWindow() != host)
            {
                continue;
            }

            FocusKeyboardTabTarget(host, target);
            if (NativeMethods.GetFocus() == target)
            {
                return true;
            }
        }

        return false;
    }

    private IEnumerable<IntPtr> EnumerateFocusablePanes(SearchBranchState branch)
    {
        if (branch.IsRoot && TryGetFocusablePane(_mainPane, out IntPtr log))
        {
            yield return log;
        }

        int activeLevelCount = Math.Min(branch.ActiveLevelCount, branch.Levels.Count);
        for (int i = 0; i < activeLevelCount; i++)
        {
            if (TryGetFocusablePane(branch.Levels[i].ResultsPane, out IntPtr result))
            {
                yield return result;
            }
        }
    }

    private static bool TryGetFocusablePane(ViewportPaneWindow? pane, out IntPtr hwnd)
    {
        hwnd = pane?.Hwnd ?? IntPtr.Zero;
        return hwnd != IntPtr.Zero && NativeMethods.IsWindowVisible(hwnd) && NativeMethods.IsWindowEnabled(hwnd);
    }

    internal static int GetNextPaneFocusIndex(int paneCount, int focusedIndex, bool moveBackward)
    {
        if (paneCount == 0)
        {
            return -1;
        }

        if (focusedIndex < 0)
        {
            return moveBackward ? paneCount - 1 : 0;
        }

        return moveBackward
            ? (focusedIndex == 0 ? paneCount - 1 : focusedIndex - 1)
            : (focusedIndex == paneCount - 1 ? 0 : focusedIndex + 1);
    }

    private bool IsViewerShortcutTarget(IntPtr hwnd)
    {
        if (hwnd == _hwnd || (_hwnd != IntPtr.Zero && NativeMethods.IsChild(_hwnd, hwnd)))
        {
            return true;
        }

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            if (branch.Window?.Contains(hwnd) == true)
            {
                return true;
            }
        }

        return false;
    }

    private bool TryHandleTabNavigation(NativeMethods.MSG message)
    {
        if (message.message != NativeMethods.WM_KEYDOWN ||
            message.wParam.ToInt32() != NativeMethods.VK_TAB ||
            IsControlKeyDown() ||
            !TryGetMainWindowTabChild(message.hwnd, out IntPtr currentControl))
        {
            return false;
        }

        bool moveBackward = IsShiftKeyDown();
        IntPtr nextControl = NativeMethods.GetNextDlgTabItem(_hwnd, currentControl, moveBackward);
        if (nextControl != IntPtr.Zero && nextControl != currentControl)
        {
            FocusKeyboardTabTarget(_hwnd, nextControl);
        }

        return true;
    }

    internal void FocusKeyboardTabTarget(IntPtr host, IntPtr target)
    {
        AppTheme.ShowKeyboardFocusCues(host);
        NativeMethods.SetFocus(target);
        if (NativeMethods.GetFocus() != target)
        {
            return;
        }

        FindShortcutPane(target)?.SelectFirstVisibleRowIfUnselected();
    }

    private ViewportPaneWindow? FindShortcutPane(IntPtr target) => _mainPane?.Hwnd == target
        ? _mainPane
        : FindShortcutBranch(target)?.Levels.Find(level => level.ResultsPane?.Hwnd == target)?.ResultsPane;

    private bool TryGetMainWindowTabChild(IntPtr hwnd, out IntPtr child)
    {
        child = IntPtr.Zero;
        if (hwnd == _hwnd)
        {
            return true;
        }

        if (!NativeMethods.IsChild(_hwnd, hwnd))
        {
            return false;
        }

        IntPtr current = hwnd;
        while (current != IntPtr.Zero)
        {
            IntPtr parent = NativeMethods.GetParent(current);
            if (parent == _hwnd)
            {
                child = current;
                return true;
            }

            current = parent;
        }

        return false;
    }

    private void ExportCurrentOutput(IntPtr shortcutHwnd)
    {
        if (_exportWindow is not null)
        {
            return;
        }

        SearchBranchState? focusedDetachedBranch = FindDetachedFilterBranchForControl(shortcutHwnd);
        IntPtr requestedExportOwner = focusedDetachedBranch?.Window?.Hwnd ?? _hwnd;

        if (_detectedEncoding is null || _mainPane?.Reader is not ProjectedViewport mainViewport)
        {
            ShowSaveError(
                "Wait for the file to finish loading before exporting.",
                ResolveDialogOwner(requestedExportOwner));
            return;
        }

        var sources = new List<LogExportSource>();
        try
        {
            sources.Add(new LogExportSource(
                "Main viewer",
                "parsed",
                mainViewport.Source.CloneForWorker(),
                supportsLineNumber: false,
                supportsHeaders: false,
                supportsTextExclusion: false));

            int stableSearchResultCount = GetStableSearchResultCountForExport();
            int lastMainSourceIndex = 0;
            for (int i = 0; i < stableSearchResultCount; i++)
            {
                SearchLevelState level = _searchLevels[i];
                if (level.ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource source })
                {
                    continue;
                }

                int displayNumber = level.IsParserFilter
                    ? i + 1
                    : i - _parserFilterLevelCount + 1;
                bool commonLevel = GetDirectChildBranches(_rootSearchBranch)
                    .Any(child => BranchUsesLocalLevel(child.ParentPrefixCount, i));
                bool mainBranchLevel = _detachedSearchBranches.Count > 0 && !commonLevel;
                string sourceKind = level.IsParserFilter
                    ? "Parser Filter"
                    : mainBranchLevel ? "Main Filter" : commonLevel ? "Common Filter" : "Session Filter";
                string fileNameKind = level.IsParserFilter
                    ? "parser-filter"
                    : mainBranchLevel ? "main-filter" : commonLevel ? "common-filter" : "session-filter";
                sources.Add(new LogExportSource(
                    CreateExportSourceLabel(sourceKind, displayNumber, level.Query),
                    fileNameKind + "-" + displayNumber,
                    source.CloneForWorker(),
                    supportsLineNumber: true,
                    supportsHeaders: true,
                    supportsTextExclusion: source.ColumnHeaders.Count > 2));
                lastMainSourceIndex = sources.Count - 1;
            }

            int focusedDetachedSourceIndex = -1;
            foreach (SearchBranchState branch in _detachedSearchBranches)
            {
                int stableDetachedCount = GetStableDetachedSearchResultCountForExport(branch);
                for (int i = 0; i < stableDetachedCount; i++)
                {
                    SearchLevelState level = branch.Levels[i];
                    if (level.ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource source })
                    {
                        continue;
                    }

                    int displayNumber = i + 1;
                    sources.Add(new LogExportSource(
                        CreateExportSourceLabel(
                            $"Detached {branch.Number} Filter",
                            displayNumber,
                            level.Query),
                        $"detached-{branch.Number}-filter-{displayNumber}",
                        source.CloneForWorker(),
                        supportsLineNumber: true,
                        supportsHeaders: true,
                        supportsTextExclusion: source.ColumnHeaders.Count > 2));
                    if (ReferenceEquals(branch, focusedDetachedBranch))
                    {
                        focusedDetachedSourceIndex = sources.Count - 1;
                    }
                }
            }

            int defaultSourceIndex = focusedDetachedSourceIndex >= 0
                ? focusedDetachedSourceIndex
                : lastMainSourceIndex;
            LogExportFormat defaultFormat = defaultSourceIndex > 0
                ? LogExportFormat.Tsv
                : LogExportFormat.Text;
            var window = new ExportOptionsWindow(sources, defaultSourceIndex, defaultFormat,
                request => OnExportWindowClosed(sources, request, requestedExportOwner));
            window.Show(ResolveDialogOwner(requestedExportOwner));
            _exportWindow = window;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException)
        {
            DisposeExportSources(sources);
            ShowSaveError(
                "Failed to export output: " + ex.Message,
                ResolveDialogOwner(requestedExportOwner));
        }
    }

    private void OnExportWindowClosed(List<LogExportSource> sources, LogExportRequest? request, IntPtr requestedOwner)
    {
        _exportWindow = null;
        try
        {
            if (request is not { } selectedRequest || _closing)
            {
                return;
            }

            LogExportSource selectedSource = sources[selectedRequest.SourceIndex];
            GetExportDialogSettings(
                selectedRequest.Options.Format,
                out string extension,
                out string filter);
            string defaultName = GetOutputBaseName() + "-" + selectedSource.FileNameSuffix + "." + extension;
            if (!TryShowSaveOutputDialog(
                    ResolveDialogOwner(requestedOwner),
                    filter,
                    "Export output",
                    extension,
                    defaultName,
                    out string? outputPath) ||
                outputPath is null)
            {
                return;
            }

            LogOutputExporter.Save(selectedSource.Source, outputPath, selectedRequest.Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException)
        {
            ShowSaveError(
                "Failed to export output: " + ex.Message,
                ResolveDialogOwner(requestedOwner));
        }
        finally
        {
            DisposeExportSources(sources);
        }
    }

    private static void DisposeExportSources(List<LogExportSource> sources)
    {
        foreach (LogExportSource source in sources)
        {
            source.Dispose();
        }
    }

    private int GetStableSearchResultCountForExport()
        => GetStableSearchResultCountForExport(
            _mainSearchRuntime,
            GetActiveSearchResultCount(),
            effectiveLevelOffset: 0);

    private int GetStableDetachedSearchResultCountForExport(SearchBranchState branch)
    {
        return GetStableSearchResultCountForExport(
            branch.Runtime,
            Math.Min(branch.ActiveLevelCount, branch.Levels.Count),
            GetEffectivePrefixCount(branch));
    }

    private static int GetStableSearchResultCountForExport(
        SearchBranchRuntime runtime,
        int activeResultCount,
        int effectiveLevelOffset)
    {
        if (activeResultCount == 0 ||
            runtime.Stale ||
            string.Equals(runtime.ErrorText, "Filter stale", StringComparison.Ordinal) ||
            runtime.AppendPending ||
            runtime.AppendInProgress ||
            runtime.WaitingForPausedRequestId != 0)
        {
            return 0;
        }

        if (!runtime.InProgress)
        {
            return activeResultCount;
        }

        int searchStartLevel;
        lock (runtime.CancellationSync)
        {
            searchStartLevel = runtime.ActiveCancellation is null
                ? runtime.PendingStartLevel
                : runtime.ActiveWorkerStartLevel;
        }

        return Math.Clamp(searchStartLevel - effectiveLevelOffset, 0, activeResultCount);
    }

    private static string CreateExportSourceLabel(string sourceKind, int number, string query)
    {
        string normalizedQuery = query
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Replace('\t', ' ')
            .Trim();
        const int maxQueryLength = 64;
        normalizedQuery = TextTruncation.WithEllipsis(normalizedQuery, maxQueryLength);

        return normalizedQuery.Length == 0
            ? sourceKind + " " + number
            : sourceKind + " " + number + ": " + normalizedQuery;
    }

    private static void GetExportDialogSettings(
        LogExportFormat format,
        out string extension,
        out string filter)
    {
        switch (format)
        {
            case LogExportFormat.Text:
                extension = "log";
                filter = "Log files (*.log)\0*.log\0All files\0*.*\0\0";
                break;
            case LogExportFormat.Tsv:
                extension = "tsv";
                filter = "Tab-separated values (*.tsv)\0*.tsv\0All files\0*.*\0\0";
                break;
            case LogExportFormat.Csv:
                extension = "csv";
                filter = "Comma-separated values (*.csv)\0*.csv\0All files\0*.*\0\0";
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private void SaveCurrentOutput(IntPtr shortcutHwnd)
    {
        SearchBranchState? detachedBranch = FindDetachedFilterBranchForControl(shortcutHwnd);
        IntPtr dialogOwner = detachedBranch?.Window?.Hwnd ?? _hwnd;
        if (_detectedEncoding is null || _mainPane?.Reader is not ProjectedViewport mainViewport)
        {
            ShowSaveError("Wait for the file to finish loading before saving.", dialogOwner);
            return;
        }

        bool detachedFocused = detachedBranch is not null;
        SearchBranchRuntime runtime = detachedBranch?.Runtime ?? _mainSearchRuntime;
        IReadOnlyList<SearchLevelState> levels = detachedBranch?.Levels ?? _searchLevels;
        int activeResultCount = detachedFocused
            ? Math.Min(detachedBranch!.ActiveLevelCount, levels.Count)
            : GetActiveSearchResultCount();
        bool saveSearch = activeResultCount > 0;
        ILogRecordSource source;
        string defaultExtension;
        string defaultName;
        string dialogTitle;
        string filter;
        if (saveSearch)
        {
            if (IsSearchSaveBlocked(runtime))
            {
                ShowSaveError("Wait for the Filter to finish before saving its results.", dialogOwner);
                return;
            }

            int resultIndex = activeResultCount - 1;
            if (resultIndex < 0 ||
                levels[resultIndex].ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource filteredSource })
            {
                ShowSaveError("Filter results are not ready to be saved.", dialogOwner);
                return;
            }

            source = filteredSource;
            defaultExtension = "tsv";
            defaultName = GetOutputBaseName() +
                (detachedFocused
                    ? $"-detached-{detachedBranch!.Number}-filter-results.tsv"
                    : "-filter-results.tsv");
            dialogTitle = "Save Filter results";
            filter = "Tab-separated values (*.tsv)\0*.tsv\0All files\0*.*\0\0";
        }
        else
        {
            source = mainViewport.Source;
            defaultExtension = "log";
            defaultName = GetOutputBaseName() + "-parsed.log";
            dialogTitle = "Save parsed log";
            filter = "Log files (*.log)\0*.log\0All files\0*.*\0\0";
        }

        try
        {
            using ILogRecordSource snapshot = source.CloneForWorker();
            if (!TryShowSaveOutputDialog(
                    dialogOwner,
                    filter,
                    dialogTitle,
                    defaultExtension,
                    defaultName,
                    out string? outputPath) ||
                outputPath is null)
            {
                return;
            }

            if (saveSearch)
            {
                LogOutputExporter.SaveSearchResults(snapshot, outputPath);
            }
            else
            {
                LogOutputExporter.SaveParsedLog(snapshot, outputPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or InvalidOperationException)
        {
            ShowSaveError("Failed to save output: " + ex.Message, dialogOwner);
        }
    }

    private static bool IsSearchSaveBlocked(SearchBranchRuntime runtime) =>
        runtime.InProgress ||
        runtime.AppendPending ||
        runtime.AppendInProgress ||
        runtime.WaitingForPausedRequestId != 0 ||
        runtime.Stale ||
        string.Equals(runtime.ErrorText, "Filter stale", StringComparison.Ordinal);

    private SearchBranchState? FindDetachedFilterBranchForControl(IntPtr hwnd)
    {
        IntPtr focused = NativeMethods.GetFocus();
        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            DetachedFilterWindow? window = branch.Window;
            if (window is not null && (window.Contains(hwnd) || window.Contains(focused)))
            {
                return branch;
            }
        }

        return null;
    }

    private string GetOutputBaseName()
    {
        string value = _contentSource.FilePath is string path
            ? Path.GetFileNameWithoutExtension(path)
            : _contentSource.DisplayName;
        char[] invalid = Path.GetInvalidFileNameChars();
        var sanitized = new StringBuilder(value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            sanitized.Append(Array.IndexOf(invalid, value[i]) >= 0 ? '_' : value[i]);
        }

        string result = sanitized.ToString().Trim().TrimEnd('.');
        return result.Length > 0 ? result : "logblade";
    }

    private bool TryShowSaveOutputDialog(
        IntPtr ownerHwnd,
        string filter,
        string title,
        string defaultExtension,
        string defaultName,
        out string? selectedPath)
    {
        selectedPath = null;
        const int fileBufferChars = 32768;
        IntPtr filterBuffer = IntPtr.Zero;
        IntPtr fileBuffer = IntPtr.Zero;
        IntPtr titleBuffer = IntPtr.Zero;
        IntPtr defaultExtensionBuffer = IntPtr.Zero;
        try
        {
            filterBuffer = Marshal.StringToHGlobalUni(filter);
            titleBuffer = Marshal.StringToHGlobalUni(title);
            defaultExtensionBuffer = Marshal.StringToHGlobalUni(defaultExtension);
            fileBuffer = Marshal.AllocHGlobal(fileBufferChars * sizeof(char));
            Marshal.Copy(new byte[fileBufferChars * sizeof(char)], 0, fileBuffer, fileBufferChars * sizeof(char));
            char[] defaultNameChars = defaultName.ToCharArray();
            Marshal.Copy(defaultNameChars, 0, fileBuffer, defaultNameChars.Length);

            NativeMethods.OPENFILENAMEW ofn = new()
            {
                lStructSize = Marshal.SizeOf<NativeMethods.OPENFILENAMEW>(),
                hwndOwner = ownerHwnd,
                lpstrFilter = filterBuffer,
                lpstrFile = fileBuffer,
                nMaxFile = fileBufferChars,
                lpstrTitle = titleBuffer,
                lpstrDefExt = defaultExtensionBuffer,
                Flags = NativeMethods.OFN_EXPLORER | NativeMethods.OFN_PATHMUSTEXIST |
                    NativeMethods.OFN_NOCHANGEDIR | NativeMethods.OFN_OVERWRITEPROMPT
            };

            if (!ShowDialog(() => NativeMethods.GetSaveFileNameW(ref ofn)))
            {
                int dialogError = NativeMethods.CommDlgExtendedError();
                if (dialogError != 0)
                {
                    ShowSaveError(
                        "Failed to open save dialog. Error: 0x" + dialogError.ToString("X"),
                        ownerHwnd);
                }

                return false;
            }

            selectedPath = Marshal.PtrToStringUni(fileBuffer);
            return !string.IsNullOrEmpty(selectedPath);
        }
        finally
        {
            if (filterBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(filterBuffer);
            }

            if (fileBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(fileBuffer);
            }

            if (titleBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(titleBuffer);
            }

            if (defaultExtensionBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(defaultExtensionBuffer);
            }
        }
    }

    // Every message of this window is shown here. MessageBoxW alone would not block the other windows.
    private int ShowMessageBox(IntPtr owner, string message, int type = NativeMethods.MB_OK | NativeMethods.MB_ICONERROR) =>
        ShowDialog(() => NativeMethods.MessageBoxW(owner, message, Program.AppTitle, type));

    // The dialog runs its own message loop. Meanwhile the keys of these windows would not work, and what they save would wait for it.
    private T ShowDialog<T>(Func<T> show)
    {
        IntPtr[] windows = [.. AuxiliaryWindowRegistry.GetOpenWindowsSnapshot().Where(window => NativeMethods.IsWindowEnabled(window) &&
            (window == _exportWindow?.Hwnd || IsConfigurationControl(window)))];
        foreach (IntPtr window in windows)
        {
            NativeMethods.EnableWindow(window, false);
        }

        try
        {
            return show();
        }
        finally
        {
            foreach (IntPtr window in windows)
            {
                NativeMethods.EnableWindow(window, true);
            }
        }
    }

    private void ShowSaveError(string message, IntPtr ownerHwnd = default) =>
        ShowMessageBox(ResolveDialogOwner(ownerHwnd != IntPtr.Zero ? ownerHwnd : _hwnd), message);

    private IntPtr ResolveDialogOwner(IntPtr preferredOwner) =>
        SelectAvailableDialogOwner(preferredOwner, _hwnd, NativeMethods.IsWindow);

    internal static IntPtr SelectAvailableDialogOwner(
        IntPtr preferredOwner,
        IntPtr fallbackOwner,
        Func<IntPtr, bool> isWindow)
    {
        if (preferredOwner != IntPtr.Zero && isWindow(preferredOwner))
        {
            return preferredOwner;
        }

        return fallbackOwner != IntPtr.Zero && isWindow(fallbackOwner)
            ? fallbackOwner
            : IntPtr.Zero;
    }

    private void OpenFileInCurrentWindow()
    {
        PauseDocumentRestore();
        try
        {
            if (TryShowOpenFileDialog(out string? selectedPath) && selectedPath is not null)
            {
                string? error = TryOpenFileInCurrentWindow(selectedPath);
                if (error is not null)
                {
                    ShowMessageBox(_hwnd, "Failed to open file: " + error);
                }
            }
        }
        finally
        {
            EndRestorePause(closing: false);
        }
    }

    private string? TryOpenFileInCurrentWindow(string path)
    {
        try
        {
            LoadContentSource(LogContentSource.FromFile(path));
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ex.Message;
        }
    }

    private void OnFilesDropped(IntPtr dropHandle)
    {
        List<string> paths;
        try
        {
            paths = ReadDroppedFilePaths(dropHandle);
        }
        finally
        {
            NativeMethods.DragFinish(dropHandle);
        }

        IReadOnlyList<DroppedFileOpenFailure> failures = DroppedFileOpening.Open(
            paths,
            TryOpenFileInCurrentWindow,
            OpenFileInNewWindow);
        if (failures.Count == 0)
        {
            return;
        }

        var message = new StringBuilder("Some dropped files could not be opened:");
        for (int i = 0; i < failures.Count; i++)
        {
            DroppedFileOpenFailure failure = failures[i];
            message.AppendLine();
            message.AppendLine();
            message.Append(string.IsNullOrEmpty(failure.Path) ? "(empty path)" : failure.Path);
            message.AppendLine();
            message.Append("  ");
            message.Append(failure.Message);
        }

        ShowMessageBox(_hwnd, message.ToString());
    }

    private static List<string> ReadDroppedFilePaths(IntPtr dropHandle)
    {
        uint count = NativeMethods.DragQueryFileW(dropHandle, uint.MaxValue, null, 0);
        var paths = new List<string>(checked((int)count));
        for (uint i = 0; i < count; i++)
        {
            uint length = NativeMethods.DragQueryFileW(dropHandle, i, null, 0);
            var buffer = new StringBuilder(checked((int)length + 1));
            if (NativeMethods.DragQueryFileW(dropHandle, i, buffer, length + 1) > 0)
            {
                paths.Add(buffer.ToString());
            }
        }

        return paths;
    }

    private static string? OpenFileInNewWindow(string path)
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            return "Current executable path is not available.";
        }

        FileWindowLaunchResult result = FileWindowLauncher.Launch(executable, path);
        if (result.Success)
        {
            AppLog.Instance.Info(
                "file.drop.open_window",
                "opened",
                new LogField("path", path),
                new LogField("pid", result.ProcessId.ToString()));
            return null;
        }

        AppLog.Instance.Error(
            "file.drop.open_window.failed",
            "failed",
            new LogField("path", path),
            new LogField("type", result.ErrorType ?? "unknown"),
            new LogField("message", result.ErrorMessage ?? "unknown error"));
        return result.ErrorMessage ?? "Could not start a new LogBlade window.";
    }

    private bool TryShowOpenFileDialog(out string? selectedPath)
    {
        selectedPath = null;
        const int fileBufferChars = 32768;
        IntPtr filterBuffer = IntPtr.Zero;
        IntPtr fileBuffer = IntPtr.Zero;
        IntPtr titleBuffer = IntPtr.Zero;
        try
        {
            filterBuffer = Marshal.StringToHGlobalUni("Log files\0*.log;*.txt;*.*\0All files\0*.*\0\0");
            titleBuffer = Marshal.StringToHGlobalUni("Open log file");
            fileBuffer = Marshal.AllocHGlobal(fileBufferChars * sizeof(char));
            Marshal.Copy(new byte[fileBufferChars * sizeof(char)], 0, fileBuffer, fileBufferChars * sizeof(char));

            NativeMethods.OPENFILENAMEW ofn = new()
            {
                lStructSize = Marshal.SizeOf<NativeMethods.OPENFILENAMEW>(),
                hwndOwner = _hwnd,
                lpstrFilter = filterBuffer,
                lpstrFile = fileBuffer,
                nMaxFile = fileBufferChars,
                lpstrTitle = titleBuffer,
                Flags = NativeMethods.OFN_EXPLORER | NativeMethods.OFN_FILEMUSTEXIST | NativeMethods.OFN_PATHMUSTEXIST | NativeMethods.OFN_NOCHANGEDIR
            };

            if (!ShowDialog(() => NativeMethods.GetOpenFileNameW(ref ofn)))
            {
                int dialogError = NativeMethods.CommDlgExtendedError();
                if (dialogError != 0)
                {
                    AppLog.Instance.Error(
                        "file.dialog.failed",
                        "failed",
                        new LogField("error", "0x" + dialogError.ToString("X")));
                    ShowMessageBox(_hwnd, "Failed to open file dialog. Error: 0x" + dialogError.ToString("X"));
                }

                return false;
            }

            selectedPath = Marshal.PtrToStringUni(fileBuffer);
            return !string.IsNullOrEmpty(selectedPath);
        }
        finally
        {
            if (filterBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(filterBuffer);
            }

            if (fileBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(fileBuffer);
            }

            if (titleBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(titleBuffer);
            }
        }
    }

    private void OpenClipboardText()
    {
        if (_documentStartup is not null)
        {
            return;
        }

        if (!TryGetClipboardText(out string text) || text.Length == 0)
        {
            ShowMessageBox(_hwnd, "Clipboard does not contain text.");
            return;
        }

        PasteClipboardText(text, OpenClipboardTextInNewWindow);
    }

    internal void PasteClipboardText(string text, Action<string> openInNewWindow)
    {
        if (ShouldLoadPastedTextInCurrentWindow())
        {
            LoadContentSource(LogContentSource.FromMemory("Pasted text", CreatePastedTextBuffer(text)));
            return;
        }

        openInNewWindow(text);
    }

    private void AppendClipboardTextToMemory(IntPtr shortcutHwnd)
    {
        if (_closing || _contentSource.IsFile)
        {
            return;
        }

        ViewportPaneWindow? pane = FindShortcutPane(shortcutHwnd);
        ViewportCopyRequest? copy = pane?.GetPendingCopy();
        string? text = null;
        if (copy is null && (!TryGetClipboardText(out text) || text.Length == 0))
        {
            ShowMessageBox(ResolveViewerShortcutOwner(shortcutHwnd), "Clipboard does not contain text.");
            return;
        }

        if (_memoryEdits.Reserve(MemoryEditKind.Append, shortcutHwnd, text, copy) is not MemoryDocumentEdits.Request edit)
        {
            return;
        }

        if (pane is not null)
        {
            pane.QueueMemoryAppend(edit);
        }
        else
        {
            edit.Ready();
        }
    }

    private MemoryDocumentEdits.Request? ReservePaneMemoryEdit(MemoryEditKind kind, IntPtr origin) =>
        _closing ? null : _memoryEdits.Reserve(kind, origin);

    private void ScheduleMemoryEditDrain()
    {
        if (!_memoryEditDrainPosted && !_closing && _hwnd != IntPtr.Zero)
        {
            _memoryEditDrainPosted = NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_APP_MEMORY_EDITS, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void OnMemoryEdited(MemoryEditKind kind, OpenNavigation navigation)
    {
        AppLog.Instance.Info(
            GetMemoryEditEvent(kind),
            "completed",
            new LogField("source", _contentSource.DisplayName),
            new LogField("byteCount", _contentSource.Length.ToString()));
        RefreshContentSource(navigation);
    }

    private void ReportMemoryEditFailure(MemoryEditKind kind, IntPtr origin, Exception ex)
    {
        string action = kind switch
        {
            MemoryEditKind.Delete => "delete selected lines",
            MemoryEditKind.Append => "append clipboard text",
            _ => "undo the edit"
        };
        AppLog.Instance.Error(
            GetMemoryEditEvent(kind) + ".failed",
            "failed",
            new LogField("source", _contentSource.DisplayName),
            new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
            new LogField("reason", ex.Message));
        ShowErrorNotice("Failed to " + action + ": " + ex.Message, () => ResolveViewerShortcutOwner(origin));
    }

    private static string GetMemoryEditEvent(MemoryEditKind kind) => kind switch
    {
        MemoryEditKind.Delete => "memory.delete_rows",
        MemoryEditKind.Append => "memory.append",
        _ => "memory.undo"
    };

    private long? GetMemoryEditViewportOffset() =>
        _mainPane is not null && _mainPane.TryGetFirstVisibleSourceOffset(out long offset) ? offset : null;

    private IntPtr ResolveViewerShortcutOwner(IntPtr shortcutHwnd)
    {
        SearchBranchState? branch = FindDetachedFilterBranchForControl(shortcutHwnd);
        return ResolveDialogOwner(branch?.Window?.Hwnd ?? _hwnd);
    }

    private bool ShouldLoadPastedTextInCurrentWindow()
        => !_contentSource.IsFile &&
            string.Equals(_contentSource.DisplayName, "Untitled", StringComparison.Ordinal) &&
            _contentSource.Length == 0;

    private static byte[] CreatePastedTextBuffer(string text)
    {
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] body = Encoding.UTF8.GetBytes(text);
        byte[] content = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, content, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, content, preamble.Length, body.Length);
        return content;
    }

    private void OpenClipboardTextInNewWindow(string text)
    {
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrEmpty(executable))
        {
            ShowMessageBox(_hwnd, "Current executable path is not available.");
            return;
        }

        IntPtr hwnd = _hwnd;
        CancellationToken cancellationToken = _pasteTransferCancellation.Token;
        _ = Task.Run(async () =>
        {
            PastedTextLaunchResult result = await PastedTextWindowLauncher.LaunchAsync(
                executable,
                Program.PastedStdinArgument,
                text,
                cancellationToken).ConfigureAwait(false);
            if (result.Success)
            {
                AppLog.Instance.Info(
                    "paste.open_window",
                    "opened",
                    new LogField("storage", "memory"),
                    new LogField("characterCount", text.Length.ToString()),
                    new LogField("pid", result.ProcessId.ToString()));
                return;
            }

            if (result.Cancelled)
            {
                AppLog.Instance.Info(
                    "paste.open_window",
                    "cancelled",
                    new LogField("characterCount", text.Length.ToString()),
                    new LogField("pid", result.ProcessId.ToString()));
                return;
            }

            AppLog.Instance.Error(
                "paste.open_window.failed",
                "failed",
                new LogField("type", result.ErrorType ?? "unknown"),
                new LogField("message", result.ErrorMessage ?? "unknown error"));
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            GCHandle handle = GCHandle.Alloc(result);
            if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_PASTE_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
            {
                handle.Free();
            }
        });
    }

    private bool TryGetClipboardText(out string text)
    {
        return ClipboardText.TryGetText(_hwnd, out text);
    }

    private void OnPastedTextLaunchComplete(IntPtr lParam)
    {
        GCHandle handle = GCHandle.FromIntPtr(lParam);
        object? target = handle.Target;
        handle.Free();
        if (_closing || target is not PastedTextLaunchResult failure || failure.Success || failure.Cancelled)
        {
            return;
        }

        ShowErrorNotice("Failed to open pasted text: " + (failure.ErrorMessage ?? "unknown error"), () => _hwnd);
    }

    private string CreateDefaultParserRuleSample()
    {
        if (_detectedEncoding is not DetectedEncodingInfo detected)
        {
            return string.Empty;
        }

        try
        {
            using Stream fs = _contentSource.OpenRead();
            if (detected.DataOffset > 0)
            {
                fs.Seek(Math.Min(detected.DataOffset, fs.Length), SeekOrigin.Begin);
            }

            return ReadBoundedParserRuleSample(
                fs,
                detected.Encoding,
                DefaultParserRuleSampleCharacterLimit,
                DefaultParserRuleSampleLineLimit);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or DecoderFallbackException)
        {
            return string.Empty;
        }
    }

    internal static string ReadBoundedParserRuleSample(
        Stream stream,
        Encoding encoding,
        int maxCharacters,
        int maxLines)
    {
        if (maxCharacters <= 0 || maxLines <= 0)
        {
            return string.Empty;
        }

        using var reader = new StreamReader(
            stream,
            encoding,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1 << 12,
            leaveOpen: true);
        List<string> lines = new(Math.Min(maxLines, DefaultParserRuleSampleLineLimit));
        StringBuilder currentLine = new(Math.Min(maxCharacters, 4096));
        int consumedCharacters = 0;
        bool endedWithLineTerminator = false;

        while (lines.Count < maxLines && consumedCharacters < maxCharacters)
        {
            int value = reader.Read();
            if (value < 0)
            {
                break;
            }

            consumedCharacters++;
            char current = (char)value;
            if (current is '\r' or '\n')
            {
                if (current == '\r' &&
                    consumedCharacters < maxCharacters &&
                    reader.Peek() == '\n')
                {
                    _ = reader.Read();
                    consumedCharacters++;
                }

                lines.Add(currentLine.ToString());
                currentLine.Clear();
                endedWithLineTerminator = true;
                continue;
            }

            currentLine.Append(current);
            endedWithLineTerminator = false;
        }

        if (currentLine.Length > 0 || (lines.Count == 0 && !endedWithLineTerminator))
        {
            lines.Add(currentLine.ToString());
        }

        if (lines.Count == 0)
        {
            return string.Empty;
        }

        var sample = new StringBuilder(Math.Min(maxCharacters, 4096));
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0)
            {
                if (sample.Length + Environment.NewLine.Length > maxCharacters)
                {
                    break;
                }

                sample.Append(Environment.NewLine);
            }

            int remaining = maxCharacters - sample.Length;
            if (remaining <= 0)
            {
                break;
            }

            string line = lines[i];
            int appendLength = Math.Min(line.Length, remaining);
            sample.Append(line, 0, appendLength);
            if (appendLength < line.Length)
            {
                break;
            }
        }

        if (sample.Length > 0 && char.IsHighSurrogate(sample[^1]))
        {
            sample.Length--;
        }

        return sample.ToString();
    }

    private void ApplyParserRuleChange()
    {
        DisplayParserRule? parserRule = GetEffectiveParserRule();
        if (parserRule is not null)
        {
            try
            {
                DisplayParserEvaluator.ValidateRule(parserRule);
            }
            catch (ArgumentException)
            {
                parserRule = null;
            }
        }

        if (!ReloadMainReaderWithSelectedParser())
        {
            return;
        }

        DiscardPendingSessionViews(_rootSearchBranch);
        ForEachDetachedSearchBranch(
            branch =>
            {
                NativeMethods.KillTimer(_hwnd, branch.DebounceTimerId);
                branch.Runtime.LatestRequestId = ++_nextSearchRequestId;
                CancelSearch(branch.Runtime);
                branch.Runtime.RestartAfterPrefixCompletes = true;
            });

        ApplyParserFilterSearchLevels(parserRule);
        RestartSearchAfterInputChange(dispatchImmediately: true);
        QueueDependentChildBranches(_rootSearchBranch);
    }

    private bool ReloadMainReaderWithSelectedParser()
    {
        if (_mainPane is null || _mainPane.Reader is null || _detectedEncoding is not DetectedEncodingInfo detected)
        {
            return true;
        }

        double scrollPercentage = _mainPane.Reader.ScrollPercentage;
        try
        {
            DisplayParserRule? parserRule = GetEffectiveMainParserRule();
            if (parserRule is not null)
            {
                DisplayParserEvaluator.ValidateRule(parserRule);
            }

            LogRecordSource source = new(_contentSource, detected.Encoding, detected.DataOffset, parserRule);
            ProjectedViewport reader = CreateMainViewport(source, DisplayParserTable.Create(parserRule));
            int visibleLines = _mainPane.GetVisibleDataLineCount(reader);
            reader.ReadFromPercentage(scrollPercentage, visibleLines);
            _mainPane.SetReader(reader, visibleLines, preserveSelection: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowMessageBox(_hwnd, "Failed to apply parser: " + ex.Message);
            return false;
        }
    }

    private static ProjectedViewport CreateMainViewport(LogRecordSource source, DisplayParserTable? table) =>
        table is null
            ? new ProjectedViewport(source, wrapLongLines: true)
            : new TableProjectedViewport(source, table);

    private SearchLevelState CreateSearchLevel(
        IntPtr hInstance,
        List<SearchLevelState>? destination = null)
    {
        var level = new SearchLevelState();
        level.InputVisibilityButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            SearchInputVisibilityGlyph,
            NativeMethods.WS_CHILD | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX | NativeMethods.BS_PUSHLIKE,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (level.InputVisibilityButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for parser input visibility button.");
        }

        NativeMethods.SendMessageW(
            level.InputVisibilityButton,
            NativeMethods.WM_SETFONT,
            _searchInputVisibilityFont,
            new IntPtr(1));
        AddSearchInputTooltip(level);

        level.DetachButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            SearchDetachGlyph,
            NativeMethods.WS_CHILD | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);
        if (level.DetachButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for detach filter button.");
        }

        NativeMethods.SendMessageW(
            level.DetachButton,
            NativeMethods.WM_SETFONT,
            _searchInputVisibilityFont,
            new IntPtr(1));
        level.DetachTooltipText = AddButtonTooltip(level.DetachButton, "Detach filter branch");

        level.SearchEdit = NativeMethods.CreateWindowExW(
            0,
            "EDIT",
            string.Empty,
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.WS_BORDER | NativeMethods.ES_AUTOHSCROLL,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (level.SearchEdit == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for search edit.");
        }

        NativeMethods.SendMessageW(level.SearchEdit, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        level.OriginalSearchEditProc = NativeMethods.SetWindowLongPtrW(
            level.SearchEdit,
            NativeMethods.GWLP_WNDPROC,
            Marshal.GetFunctionPointerForDelegate(s_searchEditProc));

        level.MoveUpButton = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            SearchMoveUpGlyph,
            NativeMethods.WS_CHILD | NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (level.MoveUpButton == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for search move-up button.");
        }

        NativeMethods.SendMessageW(level.MoveUpButton, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        level.MoveUpTooltipText = AddButtonTooltip(level.MoveUpButton, "Move search up");

        level.RegexCheckbox = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Regex",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (level.RegexCheckbox == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for regex checkbox.");
        }

        level.IgnoreCaseCheckbox = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Ignore case",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (level.IgnoreCaseCheckbox == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for ignore-case checkbox.");
        }

        level.InvertMatchCheckbox = NativeMethods.CreateWindowExW(
            0,
            "BUTTON",
            "Invert match",
            NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_TABSTOP | NativeMethods.BS_AUTOCHECKBOX,
            0,
            0,
            1,
            1,
            _hwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (level.InvertMatchCheckbox == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for invert-match checkbox.");
        }

        NativeMethods.SendMessageW(level.RegexCheckbox, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(level.IgnoreCaseCheckbox, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(level.InvertMatchCheckbox, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        NativeMethods.SendMessageW(level.RegexCheckbox, NativeMethods.BM_SETCHECK, new IntPtr(NativeMethods.BST_CHECKED), IntPtr.Zero);
        NativeMethods.SendMessageW(level.IgnoreCaseCheckbox, NativeMethods.BM_SETCHECK, new IntPtr(NativeMethods.BST_UNCHECKED), IntPtr.Zero);
        NativeMethods.SendMessageW(level.InvertMatchCheckbox, NativeMethods.BM_SETCHECK, new IntPtr(NativeMethods.BST_UNCHECKED), IntPtr.Zero);
        level.ResultsPane = new ViewportPaneWindow(
            _font,
            _lineHeight,
            _charWidth,
            boldFont: _boldFont,
            italicFont: _italicFont,
            boldItalicFont: _boldItalicFont,
            onStale: OnFilteredPaneStale,
            onRowActivated: OnFilteredRowActivated,
            onPasteRequested: OpenClipboardText,
            reserveMemoryEdit: ReservePaneMemoryEdit,
            onHostVerticalResizeHit: OnResultsPaneResizeHit,
            onHostVerticalResizeBegin: OnResultsPaneResizeBegin);
        level.ResultsPane.Create(_hwnd, hInstance);
        level.ResultsPane.SetHighlightRules(_compiledHighlightRules);
        level.ResultsPane.SetStatus(string.Empty);
        (destination ?? _searchLevels).Add(level);
        AppTheme.ApplyChildren(_hwnd);
        return level;
    }

    private void LoadContentSource(
        LogContentSource contentSource,
        OpenNavigation navigation = default)
    {
        CaptureCurrentSuccessfulFileState();
        _memoryEdits.ReplaceSource(contentSource);
        RefreshContentSource(navigation);
    }

    private void RefreshContentSource(OpenNavigation navigation)
    {
        EndDocumentRestore();
        DiscardPendingSessionViews(_rootSearchBranch);
        _currentContentLoadedSuccessfully = false;
        _contentFileSize = _contentSource.IsFile
            ? default
            : ContentFileSizeState.Known(_contentSource.Length);
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowTextW(_hwnd, ComposeWindowTitle());
        }

        if (_contentSource.FilePath is string path)
        {
            SelectParserForFile(path, reloadRules: true);
        }

        BeginBackgroundOpen(navigation);
    }

    private void BeginBackgroundOpen(OpenNavigation navigation = default)
    {
        if (_closing || _hwnd == IntPtr.Zero || _mainPane is null)
        {
            return;
        }

        LastOpenedFileState? savedFileStateToConsume = _savedFileStateToConsumeOnInitialOpen;
        _savedFileStateToConsumeOnInitialOpen = null;
        SavedFileSession? startupSession = _startupFileSession;
        _startupFileSession = null;
        long openRequestId = ++_nextOpenRequestId;
        _latestOpenRequestId = openRequestId;
        NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
        _latestSearchRequestId = ++_nextSearchRequestId;
        CancelActiveSearch();
        ForEachDetachedSearchBranch(
            branch =>
            {
                NativeMethods.KillTimer(_hwnd, branch.DebounceTimerId);
                branch.Runtime.LatestRequestId = ++_nextSearchRequestId;
                CancelSearch(branch.Runtime);
                ResetSearchRuntimeDisplay(branch.Runtime);
                SetDetachedSearchResultStatusFromLevel(0, string.Empty);
                branch.Window?.InvalidateFooter();
            });
        StopFileWatcher();
        _detectedEncoding = null;
        _firstRenderLogged = false;
        _searchInProgress = false;
        _searchDisplayActive = false;
        _searchProgressPercentage = 0d;
        _searchMatchedLineCount = 0;
        _searchErrorText = string.Empty;
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        _searchStale = false;
        ClearPausedSearchCheckpoint();
        ClearPendingLowerSearchChange();
        _mainPane.SetStatus("Loading file...");
        SetActiveSearchResultStatus(string.Empty);
        InvalidateHost();

        // Session documents can reside on slow drives. Leave access checks to the reader.
        if (_documentSessionStore is null && !_contentSource.Exists)
        {
            AppLog.Instance.Info("file.open.begin", "begin", new LogField("source", _contentSource.DisplayName));
            AppLog.Instance.Error(
                "file.open.failed",
                "failed",
                new LogField("source", _contentSource.DisplayName),
                new LogField("stage", "missing_file"),
                new LogField("reason", "Source not found"));

            _mainPane.SetStatus("File not found.");
            ShowMessageBox(_hwnd, "Source not found: " + _contentSource.DisplayName);
            return;
        }

        QueueOpenWorker(new OpenWorkerResult
        {
            RequestId = openRequestId,
            SavedFileStateToConsume = savedFileStateToConsume,
            ReaderParser = GetEffectiveMainParserRule(),
            StartupSession = startupSession
        }, navigation);
    }

    private void QueueOpenWorker(OpenWorkerResult result, OpenNavigation navigation)
    {
        LogContentSource workerSource = _contentSource;
        bool restoring = NeedsFileCheck(result);
        IntPtr hwnd = _hwnd;
        int visibleLines = _mainPane!.VisibleLineCount;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                if (!restoring || !CanReuseRestoreReader(result, workerSource.FilePath!))
                {
                    ReadOpeningPage(result, workerSource, navigation, visibleLines);
                }

                result.Success = true;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = ex.Message;
            }

            GCHandle handle = GCHandle.Alloc(result);
            if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_OPEN_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
            {
                result.Discard();
                handle.Free();
            }
        });
    }

    private static void ReadOpeningPage(OpenWorkerResult result, LogContentSource source, OpenNavigation navigation, int visibleLines)
    {
        AppLog.Instance.Info("file.open.begin", "begin", new LogField("source", source.DisplayName));
        result.Reader?.Dispose();
        result.Reader = null;
        result.ReaderTable = DisplayParserTable.CreateIfValid(result.ReaderParser);
        result.DetectedEncoding = LogEncodingDetector.DetectEncoding(source);
        result.Reader = new LogRecordSource(source, result.DetectedEncoding.Value.Encoding, result.DetectedEncoding.Value.DataOffset, result.ReaderParser);
        result.StartupViewportOffset = result.StartupSession?.MainView?.GetMainOffset(result.Reader.ConfirmedFileSize);
        OpenNavigation initialNavigation = result.StartupViewportOffset is long startupOffset
            ? new OpenNavigation(InitialViewportPosition.Offset, startupOffset)
            : navigation;

        switch (initialNavigation.Position)
        {
            case InitialViewportPosition.End:
                result.Reader.ReadFromPercentage(100d, visibleLines + 1);
                break;
            case InitialViewportPosition.Offset:
                result.Reader.ReadFromOffset(initialNavigation.Offset, visibleLines + 1);
                break;
            default:
                result.Reader.ReadFromPercentage(0d, visibleLines + 1);
                break;
        }

        result.PreloadedVisibleLines = visibleLines;
        result.InitialPosition = initialNavigation.Position;
        result.SelectRowAfterLoad = initialNavigation.SelectRow;
        result.SelectedOffset = initialNavigation.SelectionOffset ?? initialNavigation.Offset;
    }

    private void OnOpenComplete(IntPtr lParam)
    {
        GCHandle handle = GCHandle.FromIntPtr(lParam);
        var result = (OpenWorkerResult?)handle.Target;
        handle.Free();
        if (result is not null)
        {
            ApplyOpenResult(result);
        }
    }

    private void ApplyOpenResult(OpenWorkerResult result)
    {
        if (result.RequestId != _latestOpenRequestId || _closing)
        {
            result.Discard();
            return;
        }

        if (ShouldDeferOpen)
        {
            result.DeferredByReservation |= _windowReservation is not null || _closeAllPending;
            _deferredRestoreResult = result;
            return;
        }

        // Explicit opens in batch windows still allow changing the parser during the read.
        if (_documentSessionStore is not null && _documentStartup is null &&
            !DisplayParserRuleProcessingComparer.AreEquivalent(result.ReaderParser, GetEffectiveMainParserRule()))
        {
            result.Discard();
            BeginBackgroundOpen();
            return;
        }

        if (result.Success && result.Reader is not null && _mainPane is not null)
        {
            if (NeedsFileCheck(result) && !result.RestoreChecked)
            {
                QueueOpenWorker(result, default);
                return;
            }

            if (_contentSource.FilePath is string openedFilePath)
            {
                _lastSuccessfullyOpenedFileState = ResolveLastOpenedFileStateToSave(
                    null, openedFilePath, true, ActiveParserSelection);
                _currentContentLoadedSuccessfully = true;
            }

            _detectedEncoding = result.DetectedEncoding;
            RememberObservedContentFileSize(result.Reader.ConfirmedFileSize);
            if (_documentStartup is not null)
            {
                ApplyParserFilterSearchLevels(GetValidEffectiveParserRule());
                if (result.StartupSession is null)
                {
                    UpdateLayout();
                }
            }

            if (result.StartupSession is SavedFileSession session)
            {
                RestoreFileSessionLayout(session);
            }

            ProjectedViewport projected = CreateMainViewport(result.Reader, result.ReaderTable);
            int preloadedLines = Math.Max(1, result.PreloadedVisibleLines - ViewportPaneWindow.GetHeaderLineCount(projected));
            if (result.InitialPosition == InitialViewportPosition.End)
            {
                projected.ReadFromPercentage(100d, preloadedLines);
            }
            else
            {
                projected.UseCurrentSourceRecords(preloadedLines);
            }

            _mainPane.SetReader(projected, preloadedLines, resizeSourceOffset: result.StartupViewportOffset);
            if (result.StartupSession?.MainView is SavedViewportState mainView)
            {
                _mainPane.RestoreSessionPresentation(mainView);
            }

            if (result.SelectRowAfterLoad)
            {
                _mainPane.SelectRowByOffset(result.SelectedOffset);
            }

            if (result.SavedFileStateToConsume is LastOpenedFileState savedFileState)
            {
                ConsumeSavedFileState(savedFileState);
            }

            _fileWatcher = result.RestoreWatcher;
            if (!result.RestoreChecked && _contentSource.FilePath is string path)
            {
                _fileWatcher = CreateFileWatcher(path, result.RequestId);
            }

            EndDocumentRestore();
            if (_fileChangedDuringRestore)
            {
                _fileChangedDuringRestore = false;
                QueueFileChange(result.RequestId);
            }

            if (result.DetectedEncoding is DetectedEncodingInfo detected)
            {
                AppLog.Instance.Info(
                    "encoding.detected",
                    "detected",
                    new LogField("source", result.Reader.SourceName),
                    new LogField("encoding", result.Reader.EncodingName),
                    new LogField("dataOffset", detected.DataOffset.ToString()));
            }

            if (HasActiveSearch)
            {
                ScheduleSearch();
            }

            QueueDependentChildBranches(_rootSearchBranch);

            if (!HasActiveSearch && _detachedSearchBranches.All(branch => branch.ActiveLevelCount == 0))
            {
                IntPtr focused = NativeMethods.GetFocus();
                if (!result.DeferredByReservation || focused == _hwnd)
                {
                    _mainPane.Focus();
                }
                else if (!NativeMethods.IsChild(_hwnd, focused))
                {
                    // Do not take focus from another window. Use the pane when the user returns.
                    _focusRestore.RememberIfEmpty(_hwnd, _mainPane.Hwnd);
                }
            }

            return;
        }

        result.Discard();
        EndDocumentRestore();
        _mainPane?.SetStatus("Failed to open file.");
        ShowMessageBox(_hwnd, "Failed to open file: " + (result.Message ?? "unknown error"));
    }

    private static void ConsumeSavedFileState(LastOpenedFileState savedFileState)
    {
        try
        {
            bool cleared = WindowStateStore.ClearLastOpenedFileStateIfMatches(savedFileState);
            AppLog.Instance.Info(
                "window.state.file_consumed",
                cleared ? "consumed" : "superseded",
                new LogField("file", savedFileState.FilePath),
                new LogField("parser", savedFileState.ParserRuleName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            AppLog.Instance.Error(
                "window.state.file_consume_failed",
                "failed",
                new LogField("path", WindowStateStore.StorePath),
                new LogField("file", savedFileState.FilePath),
                new LogField("parser", savedFileState.ParserRuleName),
                new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
                new LogField("reason", ex.Message));
        }
    }

    private void CaptureCurrentSuccessfulFileState(SavedWindowPlacement? placement = null)
    {
        SavedFileSession? session = _currentContentLoadedSuccessfully && _contentSource.IsFile
            ? CaptureFileSession(placement ?? WindowStateStore.CapturePlacement(_hwnd))
            : null;
        _lastSuccessfullyOpenedFileState = ResolveLastOpenedFileStateToSave(
            _lastSuccessfullyOpenedFileState,
            _contentSource.FilePath,
            _currentContentLoadedSuccessfully,
            ActiveParserSelection,
            session);
    }

    internal static LastOpenedFileState? ResolveLastOpenedFileStateToSave(
        LastOpenedFileState? previousState,
        string? currentFilePath,
        bool currentContentLoadedSuccessfully,
        ParserSelection selectedParser,
        SavedFileSession? session = null) =>
        currentContentLoadedSuccessfully && currentFilePath is not null
            ? new LastOpenedFileState(
                currentFilePath,
                selectedParser.Name,
                session is null ? null : Guid.NewGuid().ToString("N"),
                session?.ToJson(),
                selectedParser.Id)
            : previousState;

    private FileSystemWatcher? CreateFileWatcher(string path, long requestId)
    {
        void Changed(object sender, FileSystemEventArgs args) => QueueFileChange(requestId);

        string? directory = Path.GetDirectoryName(path);
        string fileName = Path.GetFileName(path);
        if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName))
        {
            return null;
        }

        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(directory, fileName)
            {
                NotifyFilter = NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.FileName
            };
            watcher.Changed += Changed;
            watcher.Created += Changed;
            watcher.Deleted += Changed;
            watcher.Renamed += Changed;
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch (Exception ex)
        {
            watcher?.Dispose();
            AppLog.Instance.Error(
                "file.watch.failed",
                "failed",
                new LogField("path", path),
                new LogField("reason", ex.Message));
            return null;
        }
    }

    private void StopFileWatcher()
    {
        FileSystemWatcher? watcher = _fileWatcher;
        _fileWatcher = null;
        _fileChangedDuringRestore = false;
        Interlocked.Exchange(ref _pendingFileChangeRequestId, 0);
        if (watcher is null)
        {
            return;
        }

        try
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        catch
        {
        }
    }

    private void QueueFileChange(long requestId)
    {
        if (_closing || _hwnd == IntPtr.Zero || requestId != Volatile.Read(ref _latestOpenRequestId))
        {
            return;
        }

        if (Interlocked.Exchange(ref _pendingFileChangeRequestId, requestId) != requestId &&
            !NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_APP_FILE_CHANGED, new IntPtr(requestId), IntPtr.Zero))
        {
            Interlocked.CompareExchange(ref _pendingFileChangeRequestId, 0, requestId);
        }
    }

    private void OnFileChanged(long requestId)
    {
        if (_closing || requestId != _latestOpenRequestId)
        {
            return;
        }

        Interlocked.CompareExchange(ref _pendingFileChangeRequestId, 0, requestId);
        if (_fileWatcher is null)
        {
            _fileChangedDuringRestore = true;
            return;
        }

        TryGetCurrentFileSize(out _);
        _mainPane?.QueueTailRefreshIfAtEnd();
        QueueAppendSearchIfNeeded();
        QueueSearchReloadAfterSameSizeChange();
        QueueDependentChildBranches(_rootSearchBranch, isFileUpdate: true);
    }

    private void OnSize(int sizeType)
    {
        if (sizeType == NativeMethods.SIZE_MINIMIZED)
        {
            AuxiliaryWindowRegistry.SetMainWindowMinimized(minimized: true);
            return;
        }

        if (sizeType == NativeMethods.SIZE_RESTORED || sizeType == NativeMethods.SIZE_MAXIMIZED)
        {
            AuxiliaryWindowRegistry.SetMainWindowMinimized(minimized: false);
        }

        UpdateLayout();
    }

    private void SaveWindowState()
    {
        if (_windowStateSaved || _hwnd == IntPtr.Zero || _documentSessionStore is not null || _documentStartup is not null)
        {
            return;
        }

        _windowStateSaved = true;
        WindowStateSettings settings = WindowStateStore.CapturePlacement(_hwnd)
            ?? WindowStateStore.Load(_windowStatePath)
            ?? new WindowStateSettings();
        try
        {
            CaptureCurrentSuccessfulFileState(settings);
            WithRestoreStateLock(() =>
            {
                WindowStateStore.SavePreservingLastOpenedFileState(
                    _windowStatePath,
                    settings,
                    _lastSuccessfullyOpenedFileState);
                if (_lastSuccessfullyOpenedFileState is not null)
                {
                    DiscardPendingSession();
                }

                return true;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Instance.Error(
                "window.state.save_failed",
                "failed",
                new LogField("path", _windowStatePath),
                new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
                new LogField("reason", ex.Message));
        }
    }

    // Each step changes a different file. Without one lock over both, two windows
    // closing together can each clear what the other has just saved.
    private bool WithRestoreStateLock(Func<bool> replace) =>
        WindowStateStore.WithWriteLock(_windowStatePath, replace, "Global\\LogBlade.RestoreState.");

    // The next start uses the session first and then the individual candidate. Each close
    // replaces both, but only after its own state is saved.
    private void ClearIndividualCandidate()
    {
        try
        {
            if (WindowStateStore.LoadLastOpenedFileState(_windowStatePath) is { } candidate)
            {
                WindowStateStore.ClearLastOpenedFileStateIfMatches(_windowStatePath, candidate);
            }
        }
        catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
        {
            AppLog.Instance.Error("window.state.file_clear_failed", "failed", new LogField("reason", ex.Message));
        }
    }

    private void DiscardPendingSession()
    {
        try
        {
            new DocumentSessionStore(_documentSessionPath).DiscardPending();
        }
        catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
        {
            AppLog.Instance.Error("document_session.discard", "failed", new LogField("reason", ex.Message));
        }
    }

    private bool OnSetCursor()
    {
        if (_searchPanelResize is not null)
        {
            NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZENS));
            return true;
        }

        return false;
    }

    private void BeginSearchResultsResize(int index, int y, IntPtr captureHwnd)
    {
        BeginSearchPanelResize(index, y, captureHwnd);
    }

    private void BeginSearchPanelResize(
        int searchResultIndex,
        int y,
        IntPtr captureHwnd,
        bool detachedHost = false)
    {
        int activeSearchCount = detachedHost
            ? _detachedActiveSearchLevelCount
            : _activeSearchLevelCount;
        if (activeSearchCount == 0 ||
            !TryGetSearchPanelDividerIndex(searchResultIndex, detachedHost, out int dividerIndex))
        {
            return;
        }

        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices(detachedHost);
        bool includesMainPanel = !detachedHost && IsMainPanelVisibleForResize();
        double[] startRatios = GetVisiblePanelRatios(
            includesMainPanel,
            visibleSearchIndices,
            out int availableHeight,
            detachedHost);
        int[] minimumPanelHeights = GetVisiblePanelMinimumHeights(
            includesMainPanel,
            visibleSearchIndices,
            detachedHost);
        if (!HasPanelResizeCapacity(availableHeight, minimumPanelHeights) ||
            dividerIndex >= startRatios.Length - 1)
        {
            return;
        }

        double startDividerPosition = 0d;
        for (int i = 0; i <= dividerIndex; i++)
        {
            startDividerPosition += startRatios[i];
        }

        _searchPanelResize = new SearchPanelResizeState
        {
            StartY = y,
            AvailableHeight = availableHeight,
            DividerIndex = dividerIndex,
            IncludesMainPanel = includesMainPanel,
            VisibleSearchIndices = visibleSearchIndices,
            StartRatios = startRatios,
            StartDividerPosition = Math.Clamp(startDividerPosition, 0d, 1d),
            MinimumPanelRatios = GetVisiblePanelMinimumRatios(
                includesMainPanel,
                visibleSearchIndices,
                availableHeight,
                detachedHost),
            DetachedHost = detachedHost
        };
        NativeMethods.SetCapture(captureHwnd);
        NativeMethods.SetCursor(NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_SIZENS));
    }

    private void OnMouseMove(IntPtr lParam)
    {
        if (_searchPanelResize is null)
        {
            return;
        }

        ResizeSearchPanels(NativeMethods.HighWord(lParam));
    }

    internal bool IsSearchPanelResizeActive => _searchPanelResize is not null;

    internal void OnDetachedFilterMouseMove(long branchId, IntPtr lParam)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        if (branch is not null)
        {
            WithDetachedSearchBranch(branch, () => OnMouseMove(lParam));
        }
    }

    internal void OnDetachedFilterMouseUp(long branchId)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        if (branch is not null)
        {
            WithDetachedSearchBranch(branch, OnLButtonUp);
        }
    }

    private void ResizeSearchPanels(int y)
    {
        SearchPanelResizeState? resize = _searchPanelResize;
        if (resize is null || resize.AvailableHeight <= 0)
        {
            return;
        }

        double requestedDividerPosition = resize.StartDividerPosition +
            ((y - resize.StartY) / (double)resize.AvailableHeight);
        double[] resizedRatios = ResizePanelRatiosAtDivider(
            resize.StartRatios,
            resize.DividerIndex,
            requestedDividerPosition,
            resize.MinimumPanelRatios);
        ApplyVisiblePanelRatios(
            resizedRatios,
            resize.IncludesMainPanel,
            resize.VisibleSearchIndices,
            resize.DetachedHost);
        UpdateLayout(LayoutRedrawMode.Immediate);
    }

    private void OnLButtonUp()
    {
        EndSearchResultsResize();
    }

    private void EndSearchResultsResize()
    {
        if (_searchPanelResize is null)
        {
            return;
        }

        _searchPanelResize = null;
        NativeMethods.ReleaseCapture();
    }

    private bool HasActiveSearch => _activeSearchLevelCount > 0;

    private int GetActiveSearchResultCount() =>
        Math.Min(_activeSearchLevelCount, _searchLevels.Count);

    internal static int GetInputControllerIndexForSearchResult(int resultIndex, int activeSearchLevelCount) =>
        resultIndex >= 0 && resultIndex < activeSearchLevelCount - 1
            ? resultIndex + 1
            : -1;

    internal static bool ShouldShowMainPaneForSearchInputs(
        int activeSearchLevelCount,
        bool firstSearchInputVisible) =>
        activeSearchLevelCount <= 0 || firstSearchInputVisible;

    internal static bool GetDefaultSearchInputVisibility(bool isParserFilter) => !isParserFilter;

    internal static int GetManualSearchMoveUpTargetIndex(
        int searchIndex,
        int parserFilterCount,
        int activeSearchCount)
    {
        int activeCount = Math.Max(0, activeSearchCount);
        int firstManualIndex = Math.Clamp(parserFilterCount, 0, activeCount);
        return searchIndex > firstManualIndex && searchIndex < activeCount
            ? searchIndex - 1
            : -1;
    }

    internal static int GetManualSearchMoveUpTargetIndex(
        int searchIndex,
        int parserFilterCount,
        int activeSearchCount,
        IReadOnlyList<int> childPrefixCounts)
    {
        int targetIndex = GetManualSearchMoveUpTargetIndex(
            searchIndex,
            parserFilterCount,
            activeSearchCount);
        return targetIndex >= 0 && !childPrefixCounts.Contains(searchIndex)
            ? targetIndex
            : -1;
    }

    internal static bool CanDetachManualSearch(
        int searchIndex,
        int parserFilterCount,
        int activeSearchCount,
        bool isParserFilter)
    {
        return !isParserFilter &&
            searchIndex >= Math.Max(0, parserFilterCount) &&
            searchIndex >= 0 &&
            searchIndex < Math.Max(0, activeSearchCount);
    }

    internal static bool UsesParentBranchAction(bool isRootBranch, int searchIndex) =>
        !isRootBranch && searchIndex == 0;

    internal static string GetBranchActionText(bool hasParentContinuation, bool parentIsRoot) =>
        hasParentContinuation
            ? parentIsRoot ? "Swap with main" : "Swap with parent"
            : "Reattach";

    internal static bool BranchUsesLocalLevel(int parentPrefixCount, int localLevelIndex) =>
        localLevelIndex >= 0 && parentPrefixCount > localLevelIndex;

    internal static int RebaseChildPrefixAfterDetach(int oldPrefixCount, int detachIndex) =>
        Math.Max(0, oldPrefixCount - Math.Max(0, detachIndex));

    internal static int RebaseChildPrefixAfterReattach(int childPrefixCount, int attachIndex) =>
        Math.Max(0, childPrefixCount) + Math.Max(0, attachIndex);

    internal static void DetachBranchSuffix<T>(
        List<T> mainLevels,
        List<T> detachedLevels,
        int startIndex)
    {
        ArgumentNullException.ThrowIfNull(mainLevels);
        ArgumentNullException.ThrowIfNull(detachedLevels);
        if (detachedLevels.Count != 0)
        {
            throw new InvalidOperationException("Detached branch must be empty before detaching.");
        }

        startIndex = Math.Clamp(startIndex, 0, mainLevels.Count);
        detachedLevels.AddRange(mainLevels.GetRange(startIndex, mainLevels.Count - startIndex));
        mainLevels.RemoveRange(startIndex, mainLevels.Count - startIndex);
    }

    internal static void ReattachBranchSuffix<T>(
        List<T> mainLevels,
        List<T> detachedLevels)
    {
        ArgumentNullException.ThrowIfNull(mainLevels);
        ArgumentNullException.ThrowIfNull(detachedLevels);
        mainLevels.AddRange(detachedLevels);
        detachedLevels.Clear();
    }

    internal static void SwapBranchSuffix<T>(
        List<T> mainLevels,
        List<T> detachedLevels,
        int commonPrefixCount)
    {
        ArgumentNullException.ThrowIfNull(mainLevels);
        ArgumentNullException.ThrowIfNull(detachedLevels);
        commonPrefixCount = Math.Clamp(commonPrefixCount, 0, mainLevels.Count);
        List<T> mainSuffix = mainLevels.GetRange(
            commonPrefixCount,
            mainLevels.Count - commonPrefixCount);
        mainLevels.RemoveRange(commonPrefixCount, mainLevels.Count - commonPrefixCount);
        mainLevels.AddRange(detachedLevels);
        detachedLevels.Clear();
        detachedLevels.AddRange(mainSuffix);
    }

    internal static int CalculateSearchMoveUpButtonWidth(
        int searchIndex,
        int parserFilterCount,
        int activeSearchCount,
        int availableWidth)
    {
        bool canMoveUp = GetManualSearchMoveUpTargetIndex(
            searchIndex,
            parserFilterCount,
            activeSearchCount) >= 0;
        return canMoveUp && availableWidth > SearchMoveUpButtonWidth + SearchControlGap
            ? SearchMoveUpButtonWidth
            : 0;
    }

    internal static bool TryMoveManualSearchUp(
        IList<ManualSearchMoveState> states,
        int searchIndex,
        int parserFilterCount)
    {
        int targetIndex = GetManualSearchMoveUpTargetIndex(
            searchIndex,
            parserFilterCount,
            states.Count);
        if (targetIndex < 0)
        {
            return false;
        }

        (states[targetIndex], states[searchIndex]) = (states[searchIndex], states[targetIndex]);
        return true;
    }

    private int GetBranchMoveUpTargetIndex(SearchBranchState branch, int searchIndex)
    {
        int parserFilterCount = branch.IsRoot ? _parserFilterLevelCount : 0;
        return GetManualSearchMoveUpTargetIndex(
            searchIndex,
            parserFilterCount,
            branch.ActiveLevelCount,
            GetDirectChildBranches(branch)
                .Select(child => child.ParentPrefixCount)
                .ToArray());
    }

    private void AdjustDirectChildPrefixesAfterCompaction(
        SearchBranchState parent,
        IReadOnlyList<int> survivingSourceIndices)
    {
        foreach (SearchBranchState child in GetDirectChildBranchSnapshot(parent))
        {
            int oldPrefixCount = child.ParentPrefixCount;
            int survivingPrefixCount = 0;
            foreach (int sourceIndex in survivingSourceIndices)
            {
                if (sourceIndex >= 0 && sourceIndex < oldPrefixCount)
                {
                    survivingPrefixCount++;
                }
            }

            child.ParentPrefixCount = survivingPrefixCount;
        }
    }

    private bool IsSearchInputVisible(int inputIndex) =>
        IsSearchInputVisible(inputIndex, detachedHost: false);

    private bool IsSearchInputVisible(int inputIndex, bool detachedHost)
    {
        IReadOnlyList<SearchLevelState> levels = detachedHost ? _detachedSearchLevels : _searchLevels;
        int activeCount = detachedHost ? _detachedActiveSearchLevelCount : _activeSearchLevelCount;
        return inputIndex >= 0 &&
            inputIndex < activeCount &&
            inputIndex < levels.Count &&
            levels[inputIndex].ShowInputPane;
    }

    internal static bool ShouldShowDetachedInputVisibilityButton(
        int searchIndex,
        int activeSearchCount) =>
        searchIndex > 0 && searchIndex < Math.Max(0, activeSearchCount);

    private bool IsSearchResultVisible(int resultIndex)
        => IsSearchResultVisible(resultIndex, detachedHost: false);

    private bool IsSearchResultVisible(int resultIndex, bool detachedHost)
    {
        int activeCount = detachedHost ? _detachedActiveSearchLevelCount : _activeSearchLevelCount;
        int inputIndex = GetInputControllerIndexForSearchResult(resultIndex, activeCount);
        return inputIndex < 0 || IsSearchInputVisible(inputIndex, detachedHost);
    }

    private int GetMainSearchLevelCount() => _searchLevels.Count;

    private int[] GetVisibleActiveSearchResultIndices()
        => GetVisibleActiveSearchResultIndices(detachedHost: false);

    private int[] GetVisibleActiveSearchResultIndices(bool detachedHost)
    {
        int activeCount = detachedHost
            ? Math.Min(_detachedActiveSearchLevelCount, _detachedSearchLevels.Count)
            : GetActiveSearchResultCount();
        List<int> indices = new(activeCount);
        for (int i = 0; i < activeCount; i++)
        {
            if (IsSearchResultVisible(i, detachedHost))
            {
                indices.Add(i);
            }
        }

        return indices.ToArray();
    }

    private bool IsMainPanelVisibleForResize() =>
        _mainPane is not null &&
        ShouldShowMainPaneForSearchInputs(_activeSearchLevelCount, IsSearchInputVisible(0));

    private bool TryGetSearchPanelDividerIndex(
        int searchResultIndex,
        out int dividerIndex)
        => TryGetSearchPanelDividerIndex(searchResultIndex, detachedHost: false, out dividerIndex);

    private bool TryGetSearchPanelDividerIndex(
        int searchResultIndex,
        bool detachedHost,
        out int dividerIndex)
    {
        dividerIndex = -1;
        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices(detachedHost);
        bool includesMainPanel = !detachedHost && IsMainPanelVisibleForResize();
        int panelCount = visibleSearchIndices.Length + (includesMainPanel ? 1 : 0);
        if (panelCount <= 1)
        {
            return false;
        }

        dividerIndex = GetSearchPanelDividerIndex(
            visibleSearchIndices,
            includesMainPanel,
            searchResultIndex);
        if (dividerIndex < 0)
        {
            return false;
        }

        return dividerIndex >= 0 && dividerIndex < panelCount - 1;
    }

    internal static int GetSearchPanelDividerIndex(
        IReadOnlyList<int> visibleSearchIndices,
        bool includesMainPanel,
        int searchResultIndex)
    {
        int visibleOrdinal = -1;
        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            if (visibleSearchIndices[i] == searchResultIndex)
            {
                visibleOrdinal = i;
                break;
            }
        }

        return visibleOrdinal < 0
            ? -1
            : includesMainPanel ? visibleOrdinal : visibleOrdinal - 1;
    }

    private SearchLevelState? FindSearchLevelByEdit(IntPtr hwnd)
    {
        foreach (SearchLevelState level in EnumerateAllSearchLevels())
        {
            if (level.SearchEdit == hwnd)
            {
                return level;
            }
        }

        return null;
    }

    private SearchLevelState? FindSearchLevelByOptionControl(IntPtr hwnd)
    {
        foreach (SearchLevelState level in EnumerateAllSearchLevels())
        {
            if (level.RegexCheckbox == hwnd ||
                level.IgnoreCaseCheckbox == hwnd ||
                level.InvertMatchCheckbox == hwnd)
            {
                return level;
            }
        }

        return null;
    }

    private SearchLevelState? FindSearchLevelByInputVisibilityButton(IntPtr hwnd)
    {
        foreach (SearchLevelState level in EnumerateAllSearchLevels())
        {
            if (level.InputVisibilityButton == hwnd)
            {
                return level;
            }
        }

        return null;
    }

    private SearchLevelState? FindSearchLevelByMoveUpButton(IntPtr hwnd)
    {
        foreach (SearchLevelState level in EnumerateAllSearchLevels())
        {
            if (level.MoveUpButton == hwnd)
            {
                return level;
            }
        }

        return null;
    }

    private SearchLevelState? FindSearchLevelByDetachButton(IntPtr hwnd)
    {
        foreach (SearchLevelState level in EnumerateAllSearchLevels())
        {
            if (level.DetachButton == hwnd)
            {
                return level;
            }
        }

        return null;
    }

    private IEnumerable<SearchLevelState> EnumerateAllSearchLevels()
    {
        foreach (SearchLevelState level in _searchLevels)
        {
            yield return level;
        }

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            foreach (SearchLevelState level in branch.Levels)
            {
                yield return level;
            }
        }
    }

    private bool TryLocateSearchLevel(
        SearchLevelState level,
        out SearchBranchState? detachedBranch,
        out int index)
    {
        index = _searchLevels.IndexOf(level);
        if (index >= 0)
        {
            detachedBranch = null;
            return true;
        }

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            index = branch.Levels.IndexOf(level);
            if (index >= 0)
            {
                detachedBranch = branch;
                return true;
            }
        }

        detachedBranch = null;
        index = -1;
        return false;
    }

    private bool TryFocusAdjacentSearchControl(
        IntPtr focusedHwnd,
        bool moveBackward,
        bool horizontally = false,
        bool repeated = false)
    {
        SearchBranchState? branch = FindShortcutBranch(focusedHwnd);
        if (branch is null)
        {
            return false;
        }

        bool leavingEdit = horizontally && branch.Levels.Exists(level => level.SearchEdit == focusedHwnd);
        if (leavingEdit)
        {
            NativeMethods.SendMessageW(focusedHwnd, NativeMethods.EM_GETSEL, out int start, out int end);
            if (!CanLeaveSearchEdit(start, end, NativeMethods.GetWindowTextLengthW(focusedHwnd), moveBackward, repeated))
            {
                return false;
            }
        }

        if (!TryGetSearchRowNavigationTarget(
                focusedHwnd,
                branch.Levels.Count,
                moveBackward,
                horizontally,
                row => branch.Levels[row].RowControls,
                static control => NativeMethods.IsWindowVisible(control) && NativeMethods.IsWindowEnabled(control),
                out IntPtr target))
        {
            return false;
        }

        if (target == IntPtr.Zero)
        {
            return !leavingEdit;
        }

        AppTheme.ShowKeyboardFocusCues(branch.Window?.Hwnd ?? _hwnd);
        NativeMethods.SetFocus(target);
        return true;
    }

    internal static bool CanLeaveSearchEdit(int start, int end, int textLength, bool moveBackward, bool repeated) =>
        !repeated && start == end && start == (moveBackward ? 0 : textLength);

    internal static bool TryGetSearchRowNavigationTarget(
        IntPtr focusedHwnd,
        int rowCount,
        bool moveBackward,
        bool horizontally,
        Func<int, SearchRowControls> getRow,
        Func<IntPtr, bool> canFocus,
        out IntPtr target)
    {
        target = IntPtr.Zero;
        if (focusedHwnd == IntPtr.Zero)
        {
            return false;
        }

        for (int row = 0; row < rowCount; row++)
        {
            SearchRowControls controls = getRow(row);
            int column = controls.IndexOf(focusedHwnd);
            if (column < 0)
            {
                continue;
            }

            int step = moveBackward ? -1 : 1;
            int origin = horizontally ? column : row;
            int count = horizontally ? SearchRowControls.ColumnCount : rowCount;
            for (int next = origin + step; next >= 0 && next < count; next += step)
            {
                IntPtr candidate = horizontally ? controls[next] : getRow(next)[column];
                if (candidate != IntPtr.Zero && canFocus(candidate))
                {
                    target = candidate;
                    break;
                }
            }

            return true;
        }

        return false;
    }

    private SearchLevelState? FindSearchLevelByResultsPane(ViewportPaneWindow pane)
    {
        if (TryFindSearchLevelByResultsPane(pane, out SearchBranchState? detachedBranch, out int index))
        {
            return detachedBranch is not null ? detachedBranch.Levels[index] : _searchLevels[index];
        }

        return null;
    }

    private bool TryFindSearchLevelByResultsPane(
        ViewportPaneWindow pane,
        out SearchBranchState? detachedBranch,
        out int index)
    {
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            if (ReferenceEquals(_searchLevels[i].ResultsPane, pane))
            {
                detachedBranch = null;
                index = i;
                return true;
            }
        }

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            for (int i = 0; i < branch.Levels.Count; i++)
            {
                if (ReferenceEquals(branch.Levels[i].ResultsPane, pane))
                {
                    detachedBranch = branch;
                    index = i;
                    return true;
                }
            }
        }

        detachedBranch = null;
        index = -1;
        return false;
    }

    private bool OnResultsPaneResizeHit(ViewportPaneWindow pane, int paneY)
        => TryGetResultsPaneResizeHit(pane, paneY, out _, out _, out _);

    private bool OnResultsPaneResizeBegin(ViewportPaneWindow pane, int paneY)
    {
        if (!TryGetResultsPaneResizeHit(
                pane,
                paneY,
                out int index,
                out int hostY,
                out SearchBranchState? detachedBranch))
        {
            return false;
        }

        bool detachedHost = detachedBranch is not null;
        IntPtr captureHwnd = detachedBranch is not null
            ? detachedBranch.Window?.Hwnd ?? _hwnd
            : _hwnd;
        if (detachedBranch is null)
        {
            BeginSearchPanelResize(index, hostY, captureHwnd, detachedHost: false);
        }
        else
        {
            WithDetachedSearchBranch(
                detachedBranch,
                () => BeginSearchPanelResize(index, hostY, captureHwnd, detachedHost: true));
        }

        return true;
    }

    private bool TryGetResultsPaneResizeHit(
        ViewportPaneWindow pane,
        int paneY,
        out int index,
        out int hostY,
        out SearchBranchState? detachedBranch)
    {
        bool found = TryFindSearchLevelByResultsPane(pane, out detachedBranch, out index);
        hostY = int.MinValue;
        SearchLevelLayout[] hostLayouts = detachedBranch is not null
            ? detachedBranch.Layouts
            : _layout.SearchLevelLayouts;
        int activeCount = detachedBranch?.ActiveLevelCount ?? _activeSearchLevelCount;
        if (!found ||
            index < 0 ||
            index >= activeCount ||
            index >= hostLayouts.Length)
        {
            return false;
        }

        SearchLevelLayout layout = hostLayouts[index];
        if (IsZeroRect(layout.SearchResultsRect) || layout.SearchResultsDividerY < 0)
        {
            return false;
        }

        hostY = layout.SearchResultsDividerY + paneY;
        if (Math.Abs(hostY - layout.SearchResultsDividerY) > SearchResizeHitSlopPx)
        {
            return false;
        }

        if (detachedBranch is null)
        {
            return TryGetSearchPanelDividerIndex(index, detachedHost: false, out _) &&
                CanResizeVisibleSearchPanels(detachedHost: false);
        }

        int detachedResultIndex = index;
        return WithDetachedSearchBranch(
            detachedBranch,
            () => TryGetSearchPanelDividerIndex(detachedResultIndex, detachedHost: true, out _) &&
                CanResizeVisibleSearchPanels(detachedHost: true));
    }

    private bool CanResizeVisibleSearchPanels(bool detachedHost = false)
    {
        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices(detachedHost);
        bool includesMainPanel = !detachedHost && IsMainPanelVisibleForResize();
        _ = GetVisiblePanelRatios(
            includesMainPanel,
            visibleSearchIndices,
            out int availableHeight,
            detachedHost);
        int[] minimumPanelHeights = GetVisiblePanelMinimumHeights(
            includesMainPanel,
            visibleSearchIndices,
            detachedHost);
        return HasPanelResizeCapacity(availableHeight, minimumPanelHeights);
    }

    internal static bool HasPanelResizeCapacity(
        int availableHeight,
        IReadOnlyList<int> minimumPanelHeights)
    {
        if (minimumPanelHeights.Count <= 1 || availableHeight <= 0)
        {
            return false;
        }

        long requiredHeight = 0;
        for (int i = 0; i < minimumPanelHeights.Count; i++)
        {
            requiredHeight += Math.Max(0, minimumPanelHeights[i]);
        }

        return availableHeight > requiredHeight;
    }

    private void ReadSearchLevelFromControls(SearchLevelState level)
    {
        if (level.IsParserFilter)
        {
            return;
        }

        level.Query = ReadWindowText(level.SearchEdit);
        level.UseRegex = IsButtonChecked(level.RegexCheckbox);
        level.IgnoreCase = IsButtonChecked(level.IgnoreCaseCheckbox);
        level.InvertMatch = IsButtonChecked(level.InvertMatchCheckbox);
    }

    private void ReadAllSearchLevelsFromControls()
    {
        ReadBranchLevelsFromControls(_rootSearchBranch);
    }

    private void ReadBranchLevelsFromControls(SearchBranchState branch)
    {
        foreach (SearchLevelState level in branch.Levels)
        {
            ReadSearchLevelFromControls(level);
        }
    }

    private void DetachFilterBranch(SearchBranchState sourceBranch, int searchIndex)
    {
        int parserFilterCount = sourceBranch.IsRoot ? _parserFilterLevelCount : 0;
        bool isParserFilter = searchIndex >= 0 &&
            searchIndex < sourceBranch.Levels.Count &&
            sourceBranch.Levels[searchIndex].IsParserFilter;
        if (searchIndex >= sourceBranch.Levels.Count ||
            !CanDetachManualSearch(
                searchIndex,
                parserFilterCount,
                sourceBranch.ActiveLevelCount,
                isParserFilter))
        {
            return;
        }

        if (!IsSearchRuntimeDetachable(sourceBranch.Runtime))
        {
            ShowMessageBox(
                sourceBranch.Window?.Hwnd ?? _hwnd,
                "The Filter branch must finish successfully before it can be detached.",
                NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION);
            return;
        }

        ReadBranchLevelsFromControls(sourceBranch);
        EndSearchResultsResize();
        int previousActiveCount = sourceBranch.ActiveLevelCount;
        SearchBranchRuntime previousRuntime = sourceBranch.Runtime;

        int branchNumber = ++_nextDetachedBranchNumber;
        var branch = new SearchBranchState(
            branchNumber,
            _nextDetachedSearchDebounceTimerId++,
            previousRuntime)
        {
            ActiveLevelCount = Math.Max(0, previousActiveCount - searchIndex),
            Parent = sourceBranch,
            ParentPrefixCount = searchIndex
        };
        var window = new DetachedFilterWindow(
            this,
            _hwnd,
            branch.Id,
            branch.Number);
        branch.Window = window;
        sourceBranch.Runtime = CreateStableRuntimeFromPrefix(sourceBranch.Levels, searchIndex, previousRuntime);
        DetachBranchSuffix(sourceBranch.Levels, branch.Levels, searchIndex);
        sourceBranch.ActiveLevelCount = searchIndex;
        CreateSearchLevel(NativeMethods.GetModuleHandleW(null), sourceBranch.Levels);

        SearchBranchState[] reparentedBranches = GetDirectChildBranchSnapshot(sourceBranch)
            .Where(child => BranchUsesLocalLevel(child.ParentPrefixCount, searchIndex))
            .ToArray();
        foreach (SearchBranchState child in reparentedBranches)
        {
            child.Parent = branch;
            child.ParentPrefixCount = RebaseChildPrefixAfterDetach(
                child.ParentPrefixCount,
                searchIndex);
        }

        _detachedSearchBranches.Add(branch);
        try
        {
            window.Show();
            ReparentSearchLevelsForCurrentHost();
            UpdateLayout();
            UpdateDetachedBranchActions();
            NativeMethods.SetFocus(branch.Levels[0].SearchEdit);
        }
        catch
        {
            foreach (SearchBranchState child in reparentedBranches)
            {
                child.ParentPrefixCount = RebaseChildPrefixAfterReattach(
                    child.ParentPrefixCount,
                    searchIndex);
                child.Parent = sourceBranch;
            }

            DestroySearchLevel(sourceBranch.Levels[^1]);
            sourceBranch.Levels.RemoveAt(sourceBranch.Levels.Count - 1);
            ReattachBranchSuffix(sourceBranch.Levels, branch.Levels);
            sourceBranch.ActiveLevelCount = previousActiveCount;
            sourceBranch.Runtime = previousRuntime;
            _detachedSearchBranches.Remove(branch);
            ReparentSearchLevelsForCurrentHost();
            window.CloseWithoutRemoving();
            UpdateLayout();
            throw;
        }
    }

    internal void ReattachDetachedFilterBranch(long branchId)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        DetachedFilterWindow? window = branch?.Window;
        if (branch is null || window is null)
        {
            return;
        }

        EndSearchResultsResize();
        SearchBranchState? parent = branch.Parent;
        if (parent is null)
        {
            return;
        }

        int splitIndex = Math.Clamp(branch.ParentPrefixCount, 0, parent.ActiveLevelCount);
        int parentSuffixCount = Math.Max(0, parent.ActiveLevelCount - splitIndex);
        bool parentRuntimeBusy = IsSearchRuntimeBusy(parent.Runtime);
        bool detachedRuntimeBusy = IsSearchRuntimeBusy(branch.Runtime);
        if (parentRuntimeBusy || detachedRuntimeBusy)
        {
            ShowMessageBox(
                window.Hwnd,
                "Wait for the active filters to finish before moving the branches.",
                NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION);
            return;
        }

        SearchBranchState[] branchChildren = GetDirectChildBranchSnapshot(branch);
        if (parentSuffixCount == 0)
        {
            while (parent.Levels.Count > splitIndex)
            {
                SearchLevelState level = parent.Levels[^1];
                parent.Levels.RemoveAt(parent.Levels.Count - 1);
                DestroySearchLevel(level);
            }

            ReattachBranchSuffix(parent.Levels, branch.Levels);
            parent.ActiveLevelCount = splitIndex + branch.ActiveLevelCount;
            CancelSearch(parent.Runtime);
            parent.Runtime = branch.Runtime;
            foreach (SearchBranchState child in branchChildren)
            {
                child.Parent = parent;
                child.ParentPrefixCount = RebaseChildPrefixAfterReattach(
                    child.ParentPrefixCount,
                    splitIndex);
            }

            NativeMethods.KillTimer(_hwnd, branch.DebounceTimerId);
            _detachedSearchBranches.Remove(branch);
            branch.Window = null;
            branch.Layouts = Array.Empty<SearchLevelLayout>();
            ReparentSearchLevelsForCurrentHost();
            window.CloseWithoutRemoving();
        }
        else
        {
            SearchBranchState[] parentDependents = GetDirectChildBranchSnapshot(parent)
                .Where(child => !ReferenceEquals(child, branch) &&
                    BranchUsesLocalLevel(child.ParentPrefixCount, splitIndex))
                .ToArray();

            SwapBranchSuffix(parent.Levels, branch.Levels, splitIndex);

            int oldParentSuffixActiveCount = parentSuffixCount;
            parent.ActiveLevelCount = splitIndex + branch.ActiveLevelCount;
            branch.ActiveLevelCount = oldParentSuffixActiveCount;
            SearchBranchRuntime oldParentRuntime = parent.Runtime;
            parent.Runtime = branch.Runtime;
            branch.Runtime = oldParentRuntime;

            foreach (SearchBranchState child in parentDependents)
            {
                child.Parent = branch;
                child.ParentPrefixCount = RebaseChildPrefixAfterDetach(
                    child.ParentPrefixCount,
                    splitIndex);
            }

            foreach (SearchBranchState child in branchChildren)
            {
                child.Parent = parent;
                child.ParentPrefixCount = RebaseChildPrefixAfterReattach(
                    child.ParentPrefixCount,
                    splitIndex);
            }

            ReparentSearchLevelsForCurrentHost();
            UpdateDetachedBranchActions();
        }

        AppTheme.ApplyChildren(_hwnd);
        UpdateDetachedBranchActions();
        if (!_closing)
        {
            UpdateLayout();
        }
    }

    private static bool IsSearchRuntimeBusy(SearchBranchRuntime runtime)
    {
        lock (runtime.CancellationSync)
        {
            return IsSearchRuntimeBusyState(
                runtime.InProgress,
                runtime.AppendPending,
                runtime.AppendInProgress,
                runtime.WaitingForPausedRequestId,
                runtime.ActiveCancellation is not null);
        }
    }

    private static bool IsSearchRuntimeDetachable(SearchBranchRuntime runtime)
    {
        lock (runtime.CancellationSync)
        {
            return IsSearchRuntimeDetachableState(
                runtime.InProgress,
                runtime.AppendPending,
                runtime.AppendInProgress,
                runtime.WaitingForPausedRequestId,
                runtime.ActiveCancellation is not null,
                runtime.Stale,
                runtime.ErrorText);
        }
    }

    internal static bool IsSearchRuntimeBusyState(
        bool inProgress,
        bool appendPending,
        bool appendInProgress,
        long waitingForPausedRequestId,
        bool hasActiveCancellation) =>
        inProgress ||
        appendPending ||
        appendInProgress ||
        waitingForPausedRequestId != 0 ||
        hasActiveCancellation;

    internal static bool IsSearchRuntimeDetachableState(
        bool inProgress,
        bool appendPending,
        bool appendInProgress,
        long waitingForPausedRequestId,
        bool hasActiveCancellation,
        bool stale,
        string? errorText) =>
        !IsSearchRuntimeBusyState(
            inProgress,
            appendPending,
            appendInProgress,
            waitingForPausedRequestId,
            hasActiveCancellation) &&
        !stale &&
        string.IsNullOrEmpty(errorText);

    private void UpdateDetachedBranchActions()
    {
        UpdateBranchActionButtons(_rootSearchBranch);
        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            UpdateBranchActionButtons(branch);
            branch.Window?.InvalidateFooter();
        }
    }

    private void UpdateBranchActionButtons(SearchBranchState branch)
    {
        SearchBranchState? parent = branch.Parent;
        bool hasParentContinuation = parent is not null &&
            parent.ActiveLevelCount > branch.ParentPrefixCount;
        for (int i = 0; i < branch.Levels.Count; i++)
        {
            SearchBranchButtonAction action = UsesParentBranchAction(branch.IsRoot, i)
                ? hasParentContinuation
                    ? parent?.IsRoot == true
                        ? SearchBranchButtonAction.SwapWithMain
                        : SearchBranchButtonAction.SwapWithParent
                    : SearchBranchButtonAction.Reattach
                : SearchBranchButtonAction.Detach;
            SetBranchButtonAction(branch.Levels[i], action);
        }
    }

    private void SetBranchButtonAction(SearchLevelState level, SearchBranchButtonAction action)
    {
        if (level.DetachButton == IntPtr.Zero || level.BranchButtonAction == action)
        {
            return;
        }

        level.BranchButtonAction = action;
        string text = action switch
        {
            SearchBranchButtonAction.Reattach => GetBranchActionText(
                hasParentContinuation: false,
                parentIsRoot: false),
            SearchBranchButtonAction.SwapWithMain => GetBranchActionText(
                hasParentContinuation: true,
                parentIsRoot: true),
            SearchBranchButtonAction.SwapWithParent => GetBranchActionText(
                hasParentContinuation: true,
                parentIsRoot: false),
            _ => "Detach filter branch"
        };
        string glyph = action switch
        {
            SearchBranchButtonAction.Reattach => SearchReattachGlyph,
            SearchBranchButtonAction.SwapWithMain or SearchBranchButtonAction.SwapWithParent => SearchSwapGlyph,
            _ => SearchDetachGlyph
        };
        NativeMethods.SetWindowTextW(level.DetachButton, glyph);
        RemoveButtonTooltip(level.DetachButton, ref level.DetachTooltipText);
        level.DetachTooltipText = AddButtonTooltip(level.DetachButton, text);
        NativeMethods.InvalidateRect(level.DetachButton, IntPtr.Zero, false);
    }

    internal bool ConfirmRemoveDetachedFilterBranch(long branchId, IntPtr dialogOwner)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        if (_closing || branch is null)
        {
            return true;
        }

        SearchBranchState[] subtree = GetBranchSubtree(branch);
        int descendantCount = Math.Max(0, subtree.Length - 1);
        string message = descendantCount == 0
            ? "Remove this filter and every filter below it?"
            : $"Remove this filter branch and its {descendantCount} descendant window(s)?";
        int answer = ShowMessageBox(
            dialogOwner,
            message,
            NativeMethods.MB_YESNO | NativeMethods.MB_ICONWARNING);
        if (answer != NativeMethods.IDYES)
        {
            return false;
        }

        RemoveDetachedFilterBranch(branch, dialogOwner);
        return true;
    }

    private void RemoveDetachedFilterBranch(SearchBranchState branch, IntPtr closingWindow)
    {
        if (!_detachedSearchBranches.Contains(branch))
        {
            return;
        }

        EndSearchResultsResize();
        SearchBranchState[] subtree = GetBranchSubtree(branch);
        foreach (SearchBranchState node in subtree)
        {
            NativeMethods.KillTimer(_hwnd, node.DebounceTimerId);
            CancelSearch(node.Runtime);
            foreach (SearchLevelState level in node.Levels)
            {
                DestroySearchLevel(level);
            }

            node.Levels.Clear();
            node.ActiveLevelCount = 0;
            node.Layouts = Array.Empty<SearchLevelLayout>();
            DetachedFilterWindow? nodeWindow = node.Window;
            node.Window = null;
            _detachedSearchBranches.Remove(node);
            if (nodeWindow is not null && nodeWindow.Hwnd != closingWindow)
            {
                nodeWindow.CloseWithoutRemoving();
            }
        }

        ReparentSearchLevelsForCurrentHost();
        UpdateDetachedBranchActions();
        UpdateLayout();
    }

    internal void OnDetachedFilterWindowDestroyed(DetachedFilterWindow window)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(window.BranchId);
        if (branch is null || !ReferenceEquals(branch.Window, window))
        {
            return;
        }

        if (_closing)
        {
            branch.Window = null;
            return;
        }

        ReattachDetachedFilterBranch(branch.Id);
    }

    private void ReparentSearchLevelsForCurrentHost()
    {
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            ReparentSearchLevel(_searchLevels[i], _hwnd);
        }

        ApplySearchLevelsTabOrder(
            _hwnd,
            _searchLevels,
            _mainPane?.Hwnd ?? NativeMethods.HWND_TOP);

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            ReparentDetachedSearchLevels(branch);
        }

        AppTheme.ApplyChildren(_hwnd);
    }

    private static void ReparentDetachedSearchLevels(SearchBranchState branch)
    {
        IntPtr detachedHost = branch.Window?.Hwnd ?? IntPtr.Zero;
        if (detachedHost == IntPtr.Zero)
        {
            return;
        }

        foreach (SearchLevelState level in branch.Levels)
        {
            ReparentSearchLevel(level, detachedHost);
        }

        ApplySearchLevelsTabOrder(detachedHost, branch.Levels, NativeMethods.HWND_TOP);
        AppTheme.ApplyChildren(detachedHost);
    }

    private static SearchBranchRuntime CreateStableRuntimeFromPrefix(
        IReadOnlyList<SearchLevelState> levels,
        int activeCount,
        SearchBranchRuntime sourceRuntime)
    {
        var runtime = new SearchBranchRuntime();
        int lastIndex = Math.Min(activeCount, levels.Count) - 1;
        if (lastIndex >= 0 &&
            levels[lastIndex].ResultsPane?.Reader is ProjectedViewport { Source: FilteredLogRecordSource reader })
        {
            runtime.DisplayActive = true;
            runtime.ProgressPercentage = 100d;
            runtime.MatchedLineCount = reader.MatchedLineCount;
        }

        if (sourceRuntime.Stale)
        {
            runtime.Stale = true;
            runtime.DisplayActive = activeCount > 0;
            runtime.ProgressPercentage = 0d;
            runtime.ErrorText = sourceRuntime.ErrorText;
        }

        return runtime;
    }

    private static void ReparentSearchLevel(SearchLevelState level, IntPtr parent)
    {
        ReparentControl(level.InputVisibilityButton, parent);
        ReparentControl(level.DetachButton, parent);
        ReparentControl(level.SearchEdit, parent);
        ReparentControl(level.MoveUpButton, parent);
        ReparentControl(level.RegexCheckbox, parent);
        ReparentControl(level.IgnoreCaseCheckbox, parent);
        ReparentControl(level.InvertMatchCheckbox, parent);
        level.ResultsPane?.Reparent(parent);
    }

    private static void ApplySearchLevelsTabOrder(
        IntPtr parent,
        IReadOnlyList<SearchLevelState> levels,
        IntPtr insertAfter)
    {
        foreach (SearchLevelState level in levels)
        {
            IntPtr[] controls = CreateSearchLevelTabOrder(
                level.InputVisibilityButton,
                level.DetachButton,
                level.SearchEdit,
                level.MoveUpButton,
                level.RegexCheckbox,
                level.IgnoreCaseCheckbox,
                level.InvertMatchCheckbox,
                level.ResultsPane?.Hwnd ?? IntPtr.Zero);
            foreach (IntPtr control in controls)
            {
                if (control == IntPtr.Zero || NativeMethods.GetParent(control) != parent)
                {
                    continue;
                }

                NativeMethods.SetWindowPos(
                    control,
                    insertAfter,
                    0,
                    0,
                    0,
                    0,
                    NativeMethods.SWP_NOMOVE |
                        NativeMethods.SWP_NOSIZE |
                        NativeMethods.SWP_NOREDRAW |
                        NativeMethods.SWP_NOACTIVATE);
                insertAfter = control;
            }
        }
    }

    internal static IntPtr[] CreateSearchLevelTabOrder(
        IntPtr inputVisibilityButton,
        IntPtr detachButton,
        IntPtr searchEdit,
        IntPtr moveUpButton,
        IntPtr regexCheckbox,
        IntPtr ignoreCaseCheckbox,
        IntPtr invertMatchCheckbox,
        IntPtr resultsPane) =>
        new[]
        {
            inputVisibilityButton,
            detachButton,
            searchEdit,
            moveUpButton,
            regexCheckbox,
            ignoreCaseCheckbox,
            invertMatchCheckbox,
            resultsPane
        };

    private static void ReparentControl(IntPtr control, IntPtr parent)
    {
        if (control != IntPtr.Zero && NativeMethods.GetParent(control) != parent)
        {
            NativeMethods.SetParent(control, parent);
        }
    }

    private void MoveManualSearchUp(int searchIndex)
    {
        int targetIndex = GetBranchMoveUpTargetIndex(_rootSearchBranch, searchIndex);
        if (targetIndex < 0)
        {
            return;
        }

        ReadAllSearchLevelsFromControls();
        SearchOptions[] previousOptions = GetActiveSearchOptions();
        ManualSearchMoveState[] states = new ManualSearchMoveState[_activeSearchLevelCount];
        for (int i = 0; i < states.Length; i++)
        {
            SearchLevelState level = _searchLevels[i];
            states[i] = new ManualSearchMoveState(
                new SearchOptions(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch),
                level.ShowInputPane,
                level.CustomResultRatio);
        }

        NativeMethods.SendMessageW(
            _searchLevels[searchIndex].SearchEdit,
            NativeMethods.EM_GETSEL,
            out int selectionStart,
            out int selectionEnd);
        if (!TryMoveManualSearchUp(states, searchIndex, _parserFilterLevelCount))
        {
            return;
        }

        _updatingSearchControls = true;
        try
        {
            ApplyManualSearchMoveState(_searchLevels[targetIndex], states[targetIndex]);
            ApplyManualSearchMoveState(_searchLevels[searchIndex], states[searchIndex]);
        }
        finally
        {
            _updatingSearchControls = false;
        }

        EndSearchResultsResize();
        RestartSearchAfterInputChange(targetIndex, previousOptions);
        QueueDependentChildBranches(_rootSearchBranch, targetIndex);

        NativeMethods.SetFocus(_searchLevels[targetIndex].SearchEdit);
        NativeMethods.SendMessageW(
            _searchLevels[targetIndex].SearchEdit,
            NativeMethods.EM_SETSEL,
            new IntPtr(selectionStart),
            new IntPtr(selectionEnd));
    }

    private void MoveDetachedSearchUp(int searchIndex)
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        int targetIndex = GetBranchMoveUpTargetIndex(branch, searchIndex);
        if (_detachedFilterWindow is null || targetIndex < 0)
        {
            return;
        }

        ReadDetachedSearchLevelsFromControls();
        SearchOptions[] previousOptions = GetDetachedActiveSearchOptions();
        SearchLevelState current = _detachedSearchLevels[searchIndex];
        SearchLevelState previous = _detachedSearchLevels[targetIndex];
        var currentState = new ManualSearchMoveState(
            new SearchOptions(current.Query, current.UseRegex, current.IgnoreCase, current.InvertMatch),
            current.ShowInputPane,
            current.CustomResultRatio);
        var previousState = new ManualSearchMoveState(
            new SearchOptions(previous.Query, previous.UseRegex, previous.IgnoreCase, previous.InvertMatch),
            previous.ShowInputPane,
            previous.CustomResultRatio);
        NativeMethods.SendMessageW(
            current.SearchEdit,
            NativeMethods.EM_GETSEL,
            out int selectionStart,
            out int selectionEnd);

        _updatingSearchControls = true;
        try
        {
            ApplyManualSearchMoveState(previous, currentState);
            ApplyManualSearchMoveState(current, previousState);
        }
        finally
        {
            _updatingSearchControls = false;
        }

        EndSearchResultsResize();
        RestartDetachedSearchAfterInputChange(targetIndex, previousOptions);
        QueueDependentChildBranches(branch, targetIndex);
        NativeMethods.SetFocus(previous.SearchEdit);
        NativeMethods.SendMessageW(
            previous.SearchEdit,
            NativeMethods.EM_SETSEL,
            new IntPtr(selectionStart),
            new IntPtr(selectionEnd));
    }

    private void ApplyManualSearchMoveState(SearchLevelState level, ManualSearchMoveState state)
    {
        SetSearchLevelControls(
            level,
            new SearchLevelSnapshot(
                state.Options.Query,
                state.Options.UseRegex,
                state.Options.IgnoreCase,
                state.Options.InvertMatch));
        SetSearchLevelInputVisibility(level, state.ShowInputPane);
        level.CustomResultRatio = state.CustomResultRatio;
    }

    private void NormalizeSearchLevelsFromControls()
    {
        ReadAllSearchLevelsFromControls();
        int previousActiveCount = _activeSearchLevelCount;
        double[] previousPanelRatios = GetNormalizedPanelRatios(previousActiveCount);
        List<ActiveSearchLevelSnapshot> activeLevels = new();
        for (int i = 0; i < _parserFilterLevelCount && i < _searchLevels.Count; i++)
        {
            SearchLevelState level = _searchLevels[i];
            activeLevels.Add(new ActiveSearchLevelSnapshot(
                i,
                new SearchLevelSnapshot(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch),
                level.ShowInputPane));
        }

        for (int i = _parserFilterLevelCount; i < _searchLevels.Count; i++)
        {
            SearchLevelState level = _searchLevels[i];
            if (!level.IsParserFilter && !string.IsNullOrEmpty(level.Query))
            {
                activeLevels.Add(new ActiveSearchLevelSnapshot(
                    i,
                    new SearchLevelSnapshot(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch),
                    level.ShowInputPane));
            }
        }

        AdjustDirectChildPrefixesAfterCompaction(
            _rootSearchBranch,
            activeLevels.Select(level => level.SourceIndex).ToArray());

        bool structureChanged = activeLevels.Count != previousActiveCount || _searchLevels.Count != activeLevels.Count + 1;
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        while (_searchLevels.Count < activeLevels.Count + 1)
        {
            CreateSearchLevel(hInstance);
            structureChanged = true;
        }

        for (int i = _searchLevels.Count - 1; i >= activeLevels.Count + 1; i--)
        {
            DestroySearchLevel(_searchLevels[i]);
            _searchLevels.RemoveAt(i);
            structureChanged = true;
        }

        _updatingSearchControls = true;
        try
        {
            for (int i = 0; i < activeLevels.Count; i++)
            {
                SetSearchLevelControls(_searchLevels[i], activeLevels[i].Snapshot);
                SetSearchLevelInputVisibility(_searchLevels[i], activeLevels[i].ShowInputPane);
                SetSearchLevelParserFilterState(_searchLevels[i], i < _parserFilterLevelCount);
            }

            SearchLevelState emptyLevel = _searchLevels[activeLevels.Count];
            SetSearchLevelInputVisibility(
                emptyLevel,
                GetDefaultSearchInputVisibility(isParserFilter: false));
            SetSearchLevelParserFilterState(emptyLevel, isParserFilter: false);
            SetSearchLevelControls(
                emptyLevel,
                new SearchLevelSnapshot(string.Empty, emptyLevel.UseRegex, emptyLevel.IgnoreCase, emptyLevel.InvertMatch));
        }
        finally
        {
            _updatingSearchControls = false;
        }

        _activeSearchLevelCount = activeLevels.Count;
        if (structureChanged)
        {
            ApplyPanelRatiosAfterStructureChange(previousPanelRatios, activeLevels, previousActiveCount);
        }

        ReparentSearchLevelsForCurrentHost();
        UpdateDetachedBranchActions();
    }

    private void ReadDetachedSearchLevelsFromControls()
    {
        foreach (SearchLevelState level in _detachedSearchLevels)
        {
            ReadSearchLevelFromControls(level);
        }
    }

    private SearchOptions[] GetDetachedActiveSearchOptions()
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        List<SearchLevelState> prefixLevels = GetEffectivePrefixLevels(branch);
        SearchOptions[] options = new SearchOptions[prefixLevels.Count + _detachedActiveSearchLevelCount];
        for (int i = 0; i < prefixLevels.Count; i++)
        {
            SearchLevelState level = prefixLevels[i];
            options[i] = new SearchOptions(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch);
        }

        for (int i = 0; i < _detachedActiveSearchLevelCount; i++)
        {
            SearchLevelState level = _detachedSearchLevels[i];
            options[prefixLevels.Count + i] = new SearchOptions(
                level.Query,
                level.UseRegex,
                level.IgnoreCase,
                level.InvertMatch);
        }

        return options;
    }

    private void NormalizeDetachedSearchLevelsFromControls()
    {
        if (_detachedFilterWindow is null)
        {
            return;
        }

        ReadDetachedSearchLevelsFromControls();
        SearchBranchState branch = RequireDetachedSearchBranch();
        List<(int SourceIndex, ManualSearchMoveState State)> activeLevels = new();
        for (int i = 0; i < _detachedSearchLevels.Count; i++)
        {
            SearchLevelState level = _detachedSearchLevels[i];
            if (!string.IsNullOrEmpty(level.Query))
            {
                activeLevels.Add((
                    i,
                    new ManualSearchMoveState(
                        new SearchOptions(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch),
                        level.ShowInputPane,
                        level.CustomResultRatio)));
            }
        }

        AdjustDirectChildPrefixesAfterCompaction(
            branch,
            activeLevels.Select(level => level.SourceIndex).ToArray());

        int requiredCount = activeLevels.Count + 1;
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        while (_detachedSearchLevels.Count < requiredCount)
        {
            CreateSearchLevel(hInstance, _detachedSearchLevels);
        }

        for (int i = _detachedSearchLevels.Count - 1; i >= requiredCount; i--)
        {
            DestroySearchLevel(_detachedSearchLevels[i]);
            _detachedSearchLevels.RemoveAt(i);
        }

        _updatingSearchControls = true;
        try
        {
            for (int i = 0; i < activeLevels.Count; i++)
            {
                ApplyManualSearchMoveState(_detachedSearchLevels[i], activeLevels[i].State);
                SetSearchLevelParserFilterState(_detachedSearchLevels[i], isParserFilter: false);
            }

            SearchLevelState emptyLevel = _detachedSearchLevels[activeLevels.Count];
            SetSearchLevelParserFilterState(emptyLevel, isParserFilter: false);
            SetSearchLevelInputVisibility(emptyLevel, GetDefaultSearchInputVisibility(isParserFilter: false));
            SetSearchLevelControls(
                emptyLevel,
                new SearchLevelSnapshot(
                    string.Empty,
                    emptyLevel.UseRegex,
                    emptyLevel.IgnoreCase,
                    emptyLevel.InvertMatch));
        }
        finally
        {
            _updatingSearchControls = false;
        }

        _detachedActiveSearchLevelCount = activeLevels.Count;
        ReparentSearchLevelsForCurrentHost();
        UpdateDetachedBranchActions();
        UpdateLayout();
    }

    private void ApplyParserFilterSearchLevels(DisplayParserRule? parserRule)
    {
        SearchOptions[] filterOptions = DisplayParserEvaluator.GetFilterOptions(parserRule);
        if (_resetParserFilterInputVisibilityOnNextApply)
        {
            ResetParserFilterInputVisibility();
            _resetParserFilterInputVisibilityOnNextApply = false;
        }

        SynchronizeParserFilterInputVisibility(
            filterOptions.Length,
            preserveWhenEmpty: parserRule is null && _parserPreviewActive);

        int previousActiveCount = _activeSearchLevelCount;
        int previousParserFilterCount = _parserFilterLevelCount;
        Dictionary<SearchBranchState, int> previousChildPrefixCounts =
            GetDirectChildBranches(_rootSearchBranch)
                .ToDictionary(branch => branch, branch => branch.ParentPrefixCount);
        double? preservedSearchAreaRatio = _customSearchAreaRatio;
        double[] previousPanelRatios = GetNormalizedPanelRatios(previousActiveCount);
        List<ActiveSearchLevelSnapshot> manualLevels = new();
        SearchLevelSnapshot emptyManualLevel = new(string.Empty, UseRegex: true, IgnoreCase: false, InvertMatch: false);
        bool emptyManualInputVisible = GetDefaultSearchInputVisibility(isParserFilter: false);
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            SearchLevelState level = _searchLevels[i];
            if (!level.IsParserFilter)
            {
                ReadSearchLevelFromControls(level);
                if (!string.IsNullOrEmpty(level.Query))
                {
                    manualLevels.Add(new ActiveSearchLevelSnapshot(
                        i,
                        new SearchLevelSnapshot(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch),
                        level.ShowInputPane));
                }
                else
                {
                    emptyManualLevel = new SearchLevelSnapshot(
                        string.Empty,
                        level.UseRegex,
                        level.IgnoreCase,
                        level.InvertMatch);
                    emptyManualInputVisible = level.ShowInputPane;
                }
            }
        }

        int activeCount = filterOptions.Length + manualLevels.Count;
        int requiredCount = activeCount + 1;
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        while (_searchLevels.Count < requiredCount)
        {
            CreateSearchLevel(hInstance);
        }

        for (int i = _searchLevels.Count - 1; i >= requiredCount; i--)
        {
            DestroySearchLevel(_searchLevels[i]);
            _searchLevels.RemoveAt(i);
        }

        List<ActiveSearchLevelSnapshot> resultingLevels = new(activeCount);
        _updatingSearchControls = true;
        try
        {
            for (int i = 0; i < filterOptions.Length; i++)
            {
                SearchOptions option = filterOptions[i];
                SearchLevelState level = _searchLevels[i];
                SetSearchLevelControls(
                    level,
                    new SearchLevelSnapshot(option.Query, option.UseRegex, option.IgnoreCase, option.InvertMatch));
                SetSearchLevelInputVisibility(level, _parserFilterInputVisibility[i]);
                SetSearchLevelParserFilterState(level, isParserFilter: true);
                int sourceIndex = i < _parserFilterLevelCount && i < previousActiveCount ? i : -1;
                resultingLevels.Add(new ActiveSearchLevelSnapshot(
                    sourceIndex,
                    new SearchLevelSnapshot(option.Query, option.UseRegex, option.IgnoreCase, option.InvertMatch),
                    level.ShowInputPane));
            }

            for (int i = 0; i < manualLevels.Count; i++)
            {
                SearchLevelState level = _searchLevels[filterOptions.Length + i];
                SetSearchLevelControls(level, manualLevels[i].Snapshot);
                SetSearchLevelInputVisibility(level, manualLevels[i].ShowInputPane);
                SetSearchLevelParserFilterState(level, isParserFilter: false);
                resultingLevels.Add(manualLevels[i]);
            }

            SearchLevelState emptyLevel = _searchLevels[activeCount];
            SetSearchLevelInputVisibility(emptyLevel, emptyManualInputVisible);
            SetSearchLevelParserFilterState(emptyLevel, isParserFilter: false);
            SetSearchLevelControls(emptyLevel, emptyManualLevel);
        }
        finally
        {
            _updatingSearchControls = false;
        }

        bool structureChanged =
            previousActiveCount != activeCount ||
            previousParserFilterCount != filterOptions.Length;
        _parserFilterLevelCount = filterOptions.Length;
        _activeSearchLevelCount = activeCount;
        foreach ((SearchBranchState child, int previousPrefixCount) in previousChildPrefixCounts)
        {
            int commonManualCount = 0;
            foreach (ActiveSearchLevelSnapshot level in manualLevels)
            {
                if (level.SourceIndex >= previousParserFilterCount &&
                    level.SourceIndex < previousPrefixCount)
                {
                    commonManualCount++;
                }
            }

            child.ParentPrefixCount = filterOptions.Length + commonManualCount;
        }
        if (structureChanged)
        {
            ApplyPanelRatiosAfterStructureChange(
                previousPanelRatios,
                resultingLevels,
                previousActiveCount);
            if (previousParserFilterCount > 0 || filterOptions.Length > 0)
            {
                _customSearchAreaRatio = preservedSearchAreaRatio;
            }
        }

        ReparentSearchLevelsForCurrentHost();
    }

    private void SetSearchLevelControls(SearchLevelState level, SearchLevelSnapshot snapshot)
    {
        if (level.Query != snapshot.Query)
        {
            NativeMethods.SetWindowTextW(level.SearchEdit, snapshot.Query);
        }

        level.Query = snapshot.Query;
        level.UseRegex = snapshot.UseRegex;
        level.IgnoreCase = snapshot.IgnoreCase;
        level.InvertMatch = snapshot.InvertMatch;
        SetButtonChecked(level.RegexCheckbox, snapshot.UseRegex);
        SetButtonChecked(level.IgnoreCaseCheckbox, snapshot.IgnoreCase);
        SetButtonChecked(level.InvertMatchCheckbox, snapshot.InvertMatch);
    }

    private void SetSearchLevelParserFilterState(SearchLevelState level, bool isParserFilter)
    {
        level.IsParserFilter = isParserFilter;
        SetSearchLevelEditingEnabled(level, !isParserFilter);
    }

    private static void SetSearchLevelEditingEnabled(SearchLevelState level, bool enabled)
    {
        NativeMethods.EnableWindow(level.SearchEdit, enabled);
        NativeMethods.EnableWindow(level.RegexCheckbox, enabled);
        NativeMethods.EnableWindow(level.IgnoreCaseCheckbox, enabled);
        NativeMethods.EnableWindow(level.InvertMatchCheckbox, enabled);
    }

    private void SetSearchLevelInputVisibility(SearchLevelState level, bool visible)
    {
        level.ShowInputPane = visible;
        SetButtonChecked(level.InputVisibilityButton, visible);
        UpdateSearchInputTooltip(level);
    }

    private void ResetParserFilterInputVisibility()
    {
        _parserFilterInputVisibility.Clear();
        foreach (SearchLevelState level in _searchLevels)
        {
            if (level.IsParserFilter)
            {
                SetSearchLevelInputVisibility(
                    level,
                    GetDefaultSearchInputVisibility(isParserFilter: true));
            }
        }
    }

    private void SynchronizeParserFilterInputVisibility(int filterCount, bool preserveWhenEmpty)
    {
        filterCount = Math.Max(0, filterCount);
        if (filterCount == 0 && preserveWhenEmpty)
        {
            return;
        }

        if (_parserFilterInputVisibility.Count > filterCount)
        {
            _parserFilterInputVisibility.RemoveRange(
                filterCount,
                _parserFilterInputVisibility.Count - filterCount);
        }

        while (_parserFilterInputVisibility.Count < filterCount)
        {
            _parserFilterInputVisibility.Add(
                GetDefaultSearchInputVisibility(isParserFilter: true));
        }
    }

    private double[] GetNormalizedPanelRatios(int activeSearchCount)
    {
        int activeCount = Math.Clamp(activeSearchCount, 0, _searchLevels.Count);
        if (activeCount == 0)
        {
            return new[] { 1d };
        }

        double searchAreaRatio = GetSearchAreaRatio(activeCount);
        double[] searchRatios = GetNormalizedSearchResultRatios(activeCount);
        double[] panelRatios = new double[activeCount + 1];
        panelRatios[0] = Math.Max(0d, 1d - searchAreaRatio);
        for (int i = 0; i < activeCount; i++)
        {
            panelRatios[i + 1] = searchAreaRatio * (i < searchRatios.Length ? searchRatios[i] : 0d);
        }

        return NormalizeRatios(panelRatios, panelRatios.Length);
    }

    private void ApplyPanelRatiosAfterStructureChange(
        IReadOnlyList<double> previousPanelRatios,
        IReadOnlyList<ActiveSearchLevelSnapshot> activeLevels,
        int previousActiveCount)
    {
        int activeCount = activeLevels.Count;
        if (activeCount == 0)
        {
            _customSearchAreaRatio = null;
            ClearSearchResultRatios();
            return;
        }

        double[] previousRatios = NormalizeRatios(previousPanelRatios, Math.Max(1, previousActiveCount + 1));
        double[] existingRatios = new double[activeCount + 1];
        bool[] newSearchPanels = new bool[activeCount];

        existingRatios[0] = previousRatios[0];
        double existingTotal = existingRatios[0];
        int existingPanelCount = 1;
        int newPanelCount = 0;
        for (int i = 0; i < activeCount; i++)
        {
            ActiveSearchLevelSnapshot activeLevel = activeLevels[i];
            if (activeLevel.SourceIndex >= 0 && activeLevel.SourceIndex < previousActiveCount)
            {
                double ratio = GetRatioOrZero(previousRatios, activeLevel.SourceIndex + 1);
                existingRatios[i + 1] = ratio;
                existingTotal += ratio;
                existingPanelCount++;
                continue;
            }

            newSearchPanels[i] = true;
            newPanelCount++;
        }

        double newPanelRatio = newPanelCount > 0 ? 1d / (activeCount + 1) : 0d;
        double remainingRatio = Math.Clamp(1d - (newPanelRatio * newPanelCount), 0d, 1d);
        double fallbackExistingRatio = existingPanelCount > 0 ? remainingRatio / existingPanelCount : 0d;
        double existingScale = existingTotal > 0d ? remainingRatio / existingTotal : 0d;

        double[] panelRatios = new double[activeCount + 1];
        panelRatios[0] = existingTotal > 0d ? existingRatios[0] * existingScale : fallbackExistingRatio;
        for (int i = 0; i < activeCount; i++)
        {
            panelRatios[i + 1] = newSearchPanels[i]
                ? newPanelRatio
                : existingTotal > 0d
                    ? existingRatios[i + 1] * existingScale
                    : fallbackExistingRatio;
        }

        ApplyPanelRatios(panelRatios, activeCount);
    }

    private void ApplyPanelRatios(IReadOnlyList<double> panelRatios, int activeSearchCount)
    {
        int activeCount = Math.Clamp(activeSearchCount, 0, _searchLevels.Count);
        if (activeCount == 0)
        {
            _customSearchAreaRatio = null;
            ClearSearchResultRatios();
            return;
        }

        double[] normalizedRatios = NormalizeRatios(panelRatios, activeCount + 1);
        double searchAreaRatio = 0d;
        for (int i = 0; i < activeCount; i++)
        {
            searchAreaRatio += normalizedRatios[i + 1];
        }

        _customSearchAreaRatio = Math.Clamp(searchAreaRatio, 0d, 1d);
        if (searchAreaRatio <= 0d)
        {
            double defaultRatio = 1d / activeCount;
            for (int i = 0; i < activeCount; i++)
            {
                _searchLevels[i].CustomResultRatio = defaultRatio;
            }
        }
        else
        {
            for (int i = 0; i < activeCount; i++)
            {
                _searchLevels[i].CustomResultRatio = Math.Clamp(normalizedRatios[i + 1] / searchAreaRatio, 0d, 1d);
            }
        }

        for (int i = activeCount; i < _searchLevels.Count; i++)
        {
            _searchLevels[i].CustomResultRatio = null;
        }
    }

    private void ClearSearchResultRatios()
    {
        foreach (SearchLevelState level in _searchLevels)
        {
            level.CustomResultRatio = null;
        }
    }

    private static double[] NormalizeRatios(IReadOnlyList<double> ratios, int expectedCount)
    {
        expectedCount = Math.Max(1, expectedCount);
        double[] normalizedRatios = new double[expectedCount];
        double total = 0d;
        for (int i = 0; i < expectedCount; i++)
        {
            double ratio = GetRatioOrZero(ratios, i);
            normalizedRatios[i] = ratio;
            total += ratio;
        }

        if (total <= 0d)
        {
            Array.Fill(normalizedRatios, 1d / expectedCount);
            return normalizedRatios;
        }

        for (int i = 0; i < normalizedRatios.Length; i++)
        {
            normalizedRatios[i] /= total;
        }

        return normalizedRatios;
    }

    private static double GetRatioOrZero(IReadOnlyList<double> ratios, int index)
    {
        if (index < 0 || index >= ratios.Count)
        {
            return 0d;
        }

        double ratio = ratios[index];
        return double.IsFinite(ratio) ? Math.Clamp(ratio, 0d, 1d) : 0d;
    }

    private SearchOptions[] GetActiveSearchOptions()
    {
        SearchOptions[] options = new SearchOptions[_activeSearchLevelCount];
        for (int i = 0; i < options.Length; i++)
        {
            SearchLevelState level = _searchLevels[i];
            options[i] = new SearchOptions(level.Query, level.UseRegex, level.IgnoreCase, level.InvertMatch);
        }

        return options;
    }

    private static SearchOptions[] GetManualSearchOptions(
        IReadOnlyList<SearchOptions> effectiveOptions,
        DisplayParserRule? parserRule)
    {
        int filterCount = Math.Min(
            DisplayParserEvaluator.GetFilterCount(parserRule),
            effectiveOptions.Count);
        SearchOptions[] manualOptions = new SearchOptions[effectiveOptions.Count - filterCount];
        for (int i = 0; i < manualOptions.Length; i++)
        {
            manualOptions[i] = effectiveOptions[filterCount + i];
        }

        return manualOptions;
    }

    private int[] GetActiveSearchVisibleLineCounts()
    {
        int[] visibleLines = new int[_activeSearchLevelCount];
        for (int i = 0; i < visibleLines.Length; i++)
        {
            visibleLines[i] = _searchLevels[i].ResultsPane?.VisibleDataLineCount ?? 1;
        }

        return visibleLines;
    }

    private FilteredLogRecordSource[]? GetActiveFilteredReaders()
    {
        if (_activeSearchLevelCount == 0)
        {
            return Array.Empty<FilteredLogRecordSource>();
        }

        FilteredLogRecordSource[] readers = new FilteredLogRecordSource[_activeSearchLevelCount];
        for (int i = 0; i < readers.Length; i++)
        {
            if (_searchLevels[i].ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource reader })
            {
                return null;
            }

            readers[i] = reader;
        }

        return readers;
    }

    private FilteredLogRecordSource[]? GetFilteredReaderPrefix(int count)
    {
        if (count < 0 || count > _activeSearchLevelCount)
        {
            return null;
        }

        FilteredLogRecordSource[] readers = new FilteredLogRecordSource[count];
        for (int i = 0; i < count; i++)
        {
            if (_searchLevels[i].ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource reader })
            {
                return null;
            }

            readers[i] = reader;
        }

        return readers;
    }

    private void SetActiveSearchResultStatus(string status, bool disposeReader = true, bool preserveColumnWidths = false)
    {
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            if (i < _activeSearchLevelCount)
            {
                _searchLevels[i].ResultsPane?.SetStatus(status, disposeReader, preserveColumnWidths);
            }
            else
            {
                _searchLevels[i].ResultsPane?.SetStatus(string.Empty);
            }
        }
    }

    private void SetSearchResultStatusFromLevel(int startLevel, string status, bool disposeReader = true, bool preserveColumnWidths = false)
    {
        startLevel = Math.Clamp(startLevel, 0, _searchLevels.Count);
        for (int i = startLevel; i < _searchLevels.Count; i++)
        {
            if (i < _activeSearchLevelCount)
            {
                _searchLevels[i].ResultsPane?.SetStatus(status, disposeReader, preserveColumnWidths);
            }
            else
            {
                _searchLevels[i].ResultsPane?.SetStatus(string.Empty);
            }
        }
    }

    private void ShowActiveSearchEmptyReaders(IReadOnlyList<SearchOptions> options)
    {
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            if (i < _activeSearchLevelCount)
            {
                ShowSearchEmptyReader(_searchLevels[i].ResultsPane, options, i);
            }
            else
            {
                _searchLevels[i].ResultsPane?.SetStatus(string.Empty);
            }
        }
    }

    private void ShowSearchEmptyReadersFromLevel(int startLevel, IReadOnlyList<SearchOptions> options)
    {
        startLevel = Math.Clamp(startLevel, 0, _searchLevels.Count);
        for (int i = startLevel; i < _searchLevels.Count; i++)
        {
            if (i < _activeSearchLevelCount)
            {
                ShowSearchEmptyReader(_searchLevels[i].ResultsPane, options, i);
            }
            else
            {
                _searchLevels[i].ResultsPane?.SetStatus(string.Empty);
            }
        }
    }

    private void ShowSearchEmptyReader(ViewportPaneWindow? pane, IReadOnlyList<SearchOptions> options, int stageIndex)
    {
        if (pane is null || _detectedEncoding is not DetectedEncodingInfo detected)
        {
            return;
        }

        DisplayParserRule? parserRule = GetEffectiveSearchParserRule();
        SearchOptions[] manualOptions = GetManualSearchOptions(options, parserRule);
        FilteredLogRecordSource source = LogSearchBuilder.CreateEmptyReader(
            _contentSource,
            detected.Encoding,
            detected.DataOffset,
            GetKnownContentFileSize(detected.DataOffset),
            manualOptions,
            stageIndex,
            parserRule);
        var reader = new FilteredProjectedViewport(source);
        reader.ReadFromPercentage(0d, pane.VisibleDataLineCount);
        pane.SetReader(reader, pane.VisibleDataLineCount, preserveColumnWidths: true);
    }

    private void MarkActiveSearchReadersObservedZero()
    {
        for (int i = 0; i < _activeSearchLevelCount && i < _searchLevels.Count; i++)
        {
            _searchLevels[i].ResultsPane?.MarkReaderObservedZero();
        }

        for (int i = _activeSearchLevelCount; i < _searchLevels.Count; i++)
        {
            _searchLevels[i].ResultsPane?.SetStatus(string.Empty, disposeReader: false, preserveColumnWidths: true);
        }
    }

    private long ClearActiveSearchReadersObservedZero()
    {
        long matchedLineCount = _searchMatchedLineCount;
        for (int i = 0; i < _activeSearchLevelCount && i < _searchLevels.Count; i++)
        {
            if (_searchLevels[i].ResultsPane?.Reader is ProjectedViewport { Source: FilteredLogRecordSource reader })
            {
                _searchLevels[i].ResultsPane!.ClearReaderObservedZero();
                matchedLineCount = reader.MatchedLineCount;
            }
        }

        return matchedLineCount;
    }

    private void ClearPausedSearchCheckpoint()
    {
        _pausedSearchCheckpoint = null;
        _waitingForPausedSearchRequestId = 0;
    }

    private void ClearPendingLowerSearchChange()
    {
        _pendingLowerSearchChange = null;
    }

    private bool HasActiveWorkerBeforeLevel(int startLevel)
    {
        if (startLevel <= 0 || _searchStale || _waitingForPausedSearchRequestId != 0)
        {
            return false;
        }

        lock (_searchCancellationSync)
        {
            return _activeSearchCancellation is not null &&
                _activeSearchWorkerRequestId == _latestSearchRequestId &&
                _activeSearchWorkerStartLevel < startLevel;
        }
    }

    private void StorePendingLowerSearchChange(int startLevel, SearchOptions[] options)
    {
        long sourceRequestId;
        lock (_searchCancellationSync)
        {
            sourceRequestId = _activeSearchWorkerRequestId;
        }

        if (sourceRequestId == 0)
        {
            return;
        }

        if (_pendingLowerSearchChange is null || _pendingLowerSearchChange.SourceRequestId != sourceRequestId)
        {
            _pendingLowerSearchChange = new PendingLowerSearchChange
            {
                SourceRequestId = sourceRequestId,
                StartLevel = startLevel,
                Options = CopySearchOptions(options)
            };
        }
        else
        {
            _pendingLowerSearchChange.StartLevel = Math.Min(_pendingLowerSearchChange.StartLevel, startLevel);
            _pendingLowerSearchChange.Options = CopySearchOptions(options);
        }

        _pendingSearchStartLevel = 0;
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        _searchDisplayActive = true;
        _searchErrorText = string.Empty;
        ShowSearchEmptyReadersFromLevel(_pendingLowerSearchChange.StartLevel, _pendingLowerSearchChange.Options);
        UpdateLayout();
    }

    private PausedSearchCheckpoint CreateSearchCheckpoint(SearchWorkerResult result)
    {
        return new PausedSearchCheckpoint
        {
            ProcessedOffset = result.ProcessedOffset,
            TargetFileSize = result.TargetFileSize,
            Options = result.Options is { Length: > 0 } ? CopySearchOptions(result.Options) : GetActiveSearchOptions(),
            MatchedLineCount = result.MatchedLineCount,
            ProgressPercentage = result.ProgressPercentage
        };
    }

    private void StorePausedSearchCheckpoint(SearchWorkerResult result)
    {
        _waitingForPausedSearchRequestId = 0;
        _pausedSearchCheckpoint = CreateSearchCheckpoint(result);

        _pausedSearchCheckpoint.ProgressPercentage = Math.Max(_searchProgressPercentage, Math.Clamp(result.ProgressPercentage, 0d, 100d));
        _pausedSearchCheckpoint.MatchedLineCount = Math.Max(_searchMatchedLineCount, Math.Max(0, result.MatchedLineCount));
        _searchProgressPercentage = _pausedSearchCheckpoint.ProgressPercentage;
        _searchMatchedLineCount = _pausedSearchCheckpoint.MatchedLineCount;
        _searchInProgress = false;
        _appendSearchInProgress = false;
        _appendSearchPending = false;
        _searchDisplayActive = true;
        _searchErrorText = "Filter stale";
        _mainPane?.MarkReaderObservedZero();
        ApplySearchResultReaders(result, markObservedZero: true);
        UpdateLayout();
    }

    private void HandleObservedZeroFileSize()
    {
        if (!_searchStale)
        {
            ClearPendingLowerSearchChange();
            if (_hwnd != IntPtr.Zero)
            {
                NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
            }

            _mainPane?.MarkReaderObservedZero();
            if ((_searchInProgress || _appendSearchInProgress) && _waitingForPausedSearchRequestId == 0)
            {
                long pausedRequestId = _latestSearchRequestId;
                if (CancelActiveSearch())
                {
                    _waitingForPausedSearchRequestId = pausedRequestId;
                }
            }

            _searchDisplayActive = true;
            _searchErrorText = "Filter stale";
            _searchInProgress = false;
            _appendSearchInProgress = false;
            _appendSearchPending = false;
            MarkActiveSearchReadersObservedZero();
        }

        ForEachDetachedSearchBranch(_ => HandleDetachedObservedZeroFileSize());
        UpdateLayout();
    }

    private void HandleDetachedObservedZeroFileSize()
    {
        if (_detachedSearchRuntime is not SearchBranchRuntime runtime || runtime.Stale)
        {
            return;
        }

        NativeMethods.KillTimer(_hwnd, DetachedSearchDebounceTimerId);
        if ((runtime.InProgress || runtime.AppendInProgress) && runtime.WaitingForPausedRequestId == 0)
        {
            long pausedRequestId = runtime.LatestRequestId;
            if (CancelSearch(runtime))
            {
                runtime.WaitingForPausedRequestId = pausedRequestId;
            }
        }

        runtime.DisplayActive = true;
        runtime.ErrorText = "Filter stale";
        runtime.RestartAfterPrefixCompletes = false;
        runtime.FollowTailOnNextUpdate = false;
        runtime.InProgress = false;
        runtime.AppendInProgress = false;
        runtime.AppendPending = false;
        for (int i = 0; i < _detachedActiveSearchLevelCount && i < _detachedSearchLevels.Count; i++)
        {
            _detachedSearchLevels[i].ResultsPane?.MarkReaderObservedZero();
        }

        _detachedFilterWindow?.InvalidateFooter();
    }

    private bool TryResumePausedSearch(long currentFileSize)
    {
        PausedSearchCheckpoint? checkpoint = _pausedSearchCheckpoint;
        if (checkpoint is null)
        {
            return false;
        }

        if (currentFileSize == 0)
        {
            HandleObservedZeroFileSize();
            return true;
        }

        if (currentFileSize < checkpoint.TargetFileSize)
        {
            ClearPausedSearchCheckpoint();
            MarkSearchStale(includeDetachedBranch: true);
            return true;
        }

        _mainPane?.ClearReaderObservedZero();
        _searchErrorText = string.Empty;
        _searchMatchedLineCount = ClearActiveSearchReadersObservedZero();
        _searchProgressPercentage = Math.Clamp(checkpoint.ProgressPercentage, 0d, 100d);

        FilteredLogRecordSource[]? currentReaders = GetActiveFilteredReaders();
        if (currentReaders is null || currentReaders.Length != checkpoint.Options.Length)
        {
            ClearPausedSearchCheckpoint();
            MarkSearchStale(includeDetachedBranch: true);
            return true;
        }

        if (currentFileSize <= checkpoint.ProcessedOffset)
        {
            _searchProgressPercentage = 100d;
            _searchMatchedLineCount = checkpoint.MatchedLineCount;
            ClearPausedSearchCheckpoint();
            for (int i = 0; i < _activeSearchLevelCount && i < _searchLevels.Count; i++)
            {
                _searchLevels[i].ResultsPane?.QueueReloadAfterFileChange();
            }

            UpdateLayout();
            return true;
        }

        SearchOptions[] options = CopySearchOptions(checkpoint.Options);
        long processedOffset = checkpoint.ProcessedOffset;
        ClearPausedSearchCheckpoint();
        DispatchResumeSearch(currentReaders, currentFileSize, processedOffset, options);
        return true;
    }

    private void DispatchFullSearchAfterObservedZeroRestore()
    {
        SearchOptions[] options = GetActiveSearchOptions();
        if (!AreSearchOptionsValid(options))
        {
            return;
        }

        long requestId = _latestSearchRequestId = ++_nextSearchRequestId;
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        _searchInProgress = true;
        _searchDisplayActive = true;
        _searchProgressPercentage = 0d;
        _searchMatchedLineCount = 0;
        _searchErrorText = string.Empty;
        ShowActiveSearchEmptyReaders(options);
        InvalidateSearchBar();
        DispatchSearch(requestId, options);
    }

    private void ApplySearchResultReaders(SearchWorkerResult result, bool markObservedZero)
    {
        if (result.Readers is null)
        {
            return;
        }

        for (int i = 0; i < result.Readers.Length; i++)
        {
            FilteredLogRecordSource? nextSource = result.Readers[i];
            if (nextSource is null)
            {
                continue;
            }

            if (i >= _activeSearchLevelCount || i >= _searchLevels.Count || _searchLevels[i].ResultsPane is not ViewportPaneWindow pane)
            {
                nextSource.Dispose();
                result.Readers[i] = null;
                continue;
            }

            long desiredTopRow = 0;
            bool shouldKeepAtEnd = false;
            if (!markObservedZero && pane.Reader is ProjectedViewport { Source: FilteredLogRecordSource currentFilteredReader })
            {
                desiredTopRow = currentFilteredReader.TopRecordOrdinal;
                shouldKeepAtEnd = result.IsAppendUpdate && currentFilteredReader.IsAtConfirmedEnd;
            }

            var nextReader = new FilteredProjectedViewport(nextSource);
            SavedViewportState? savedView = markObservedZero ? null : TakePendingSessionView(_searchLevels[i], result);
            if (savedView is not null)
            {
                nextReader.ReadFromRowOrdinal(savedView.GetResultOrdinal(nextReader), pane.VisibleDataLineCount);
            }
            else if (shouldKeepAtEnd)
            {
                nextReader.ReadFromPercentage(100d, pane.VisibleDataLineCount);
            }
            else if (desiredTopRow == nextSource.TopRecordOrdinal &&
                (nextSource.CurrentRecords.Count > 0 || !nextSource.HasContent))
            {
                nextReader.UseCurrentSourceRecords(pane.VisibleDataLineCount);
            }
            else
            {
                nextReader.ReadFromRowOrdinal(desiredTopRow, pane.VisibleDataLineCount);
            }

            if (markObservedZero)
            {
                nextReader.MarkObservedZeroFileSize();
            }

            pane.SetReader(
                nextReader,
                savedView is null && result.PreloadedVisibleLines is not null && i < result.PreloadedVisibleLines.Length
                    ? result.PreloadedVisibleLines[i]
                    : pane.VisibleDataLineCount,
                preserveColumnWidths: true,
                preserveSelection: true);
            if (savedView is not null)
            {
                pane.RestoreSessionPresentation(savedView);
            }

            if (markObservedZero)
            {
                pane.MarkReaderObservedZero();
            }

            result.Readers[i] = null;
        }
    }

    private static long GetFinalMatchedLineCount(IReadOnlyList<long>? counts)
    {
        return counts is null || counts.Count == 0 ? 0 : counts[counts.Count - 1];
    }

    private int GetSearchUpdateEndLevel(SearchWorkerResult result)
    {
        PendingLowerSearchChange? pending = _pendingLowerSearchChange;
        if (pending is not null &&
            pending.SourceRequestId == result.RequestId &&
            result.SearchStartLevel < pending.StartLevel)
        {
            return Math.Clamp(pending.StartLevel, 0, _activeSearchLevelCount);
        }

        return _activeSearchLevelCount;
    }

    private long GetSearchUpdateMatchedLineCount(SearchWorkerResult result)
    {
        PendingLowerSearchChange? pending = _pendingLowerSearchChange;
        if (pending is not null &&
            pending.SourceRequestId == result.RequestId &&
            pending.StartLevel > 0 &&
            result.StageMatchedLineCounts is not null &&
            pending.StartLevel - 1 < result.StageMatchedLineCounts.Length)
        {
            return Math.Max(0, result.StageMatchedLineCounts[pending.StartLevel - 1]);
        }

        return Math.Max(0, result.MatchedLineCount);
    }

    private static void DisposeReadersFromLevel(IList<FilteredLogRecordSource?>? readers, int startLevel)
    {
        if (readers is null)
        {
            return;
        }

        startLevel = Math.Clamp(startLevel, 0, readers.Count);
        for (int i = startLevel; i < readers.Count; i++)
        {
            readers[i]?.Dispose();
            readers[i] = null;
        }
    }

    private bool TryDispatchPendingLowerSearchChange(SearchWorkerResult completedResult)
    {
        PendingLowerSearchChange? pending = _pendingLowerSearchChange;
        if (pending is null || pending.SourceRequestId != completedResult.RequestId || !completedResult.IsFinal || !completedResult.Success)
        {
            return false;
        }

        int startLevel = pending.StartLevel;
        SearchOptions[] options = CopySearchOptions(pending.Options);
        ClearPendingLowerSearchChange();
        if (startLevel <= 0)
        {
            return false;
        }

        if (startLevel >= options.Length)
        {
            return TryCompleteSearchFromExistingPrefix(options.Length);
        }

        FilteredLogRecordSource[]? prefixReaders = GetFilteredReaderPrefix(startLevel);
        if (prefixReaders is null)
        {
            RestartSearchAfterInputChange();
            return true;
        }

        long requestId = _latestSearchRequestId = ++_nextSearchRequestId;
        _pendingSearchStartLevel = 0;
        _searchStale = false;
        _searchInProgress = true;
        _searchDisplayActive = true;
        _searchErrorText = string.Empty;
        ShowSearchEmptyReadersFromLevel(startLevel, options);
        DispatchChangedSearch(requestId, prefixReaders, startLevel, options);
        return true;
    }

    private static void DisposeReaders(IReadOnlyList<FilteredLogRecordSource?>? readers)
    {
        if (readers is null)
        {
            return;
        }

        foreach (FilteredLogRecordSource? reader in readers)
        {
            reader?.Dispose();
        }
    }

    private static void ThrowIfCancelledBeforePostingUpdate(StagedSearchProgressUpdate update, CancellationToken cancellationToken)
    {
        if (update.IsPaused || !cancellationToken.IsCancellationRequested)
        {
            return;
        }

        DisposeReaders(update.Readers);
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static SearchOptions[] CopySearchOptions(IReadOnlyList<SearchOptions> options)
    {
        SearchOptions[] copy = new SearchOptions[options.Count];
        for (int i = 0; i < options.Count; i++)
        {
            copy[i] = options[i];
        }

        return copy;
    }

    private static string FormatSearchQuerySummary(IReadOnlyList<SearchOptions> options)
    {
        if (options.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        for (int i = 0; i < options.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(" -> ");
            }

            builder.Append(options[i].Query);
        }

        return builder.ToString();
    }

    private static bool AnySearchOptionUsesRegex(IReadOnlyList<SearchOptions> options)
    {
        foreach (SearchOptions option in options)
        {
            if (option.UseRegex)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnySearchOptionIgnoresCase(IReadOnlyList<SearchOptions> options)
    {
        foreach (SearchOptions option in options)
        {
            if (option.IgnoreCase)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AnySearchOptionInvertsMatch(IReadOnlyList<SearchOptions> options)
    {
        foreach (SearchOptions option in options)
        {
            if (option.InvertMatch)
            {
                return true;
            }
        }

        return false;
    }

    private void DestroySearchLevel(SearchLevelState level)
    {
        if (level.InputVisibilityButton != IntPtr.Zero)
        {
            RemoveSearchInputTooltip(level);
            NativeMethods.DestroyWindow(level.InputVisibilityButton);
            level.InputVisibilityButton = IntPtr.Zero;
        }

        if (level.SearchEdit != IntPtr.Zero)
        {
            if (level.OriginalSearchEditProc != IntPtr.Zero)
            {
                NativeMethods.SetWindowLongPtrW(level.SearchEdit, NativeMethods.GWLP_WNDPROC, level.OriginalSearchEditProc);
                level.OriginalSearchEditProc = IntPtr.Zero;
            }

            NativeMethods.DestroyWindow(level.SearchEdit);
            level.SearchEdit = IntPtr.Zero;
        }

        if (level.MoveUpButton != IntPtr.Zero)
        {
            RemoveButtonTooltip(level.MoveUpButton, ref level.MoveUpTooltipText);
            NativeMethods.DestroyWindow(level.MoveUpButton);
            level.MoveUpButton = IntPtr.Zero;
        }

        if (level.DetachButton != IntPtr.Zero)
        {
            RemoveButtonTooltip(level.DetachButton, ref level.DetachTooltipText);
            NativeMethods.DestroyWindow(level.DetachButton);
            level.DetachButton = IntPtr.Zero;
        }

        if (level.RegexCheckbox != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(level.RegexCheckbox);
            level.RegexCheckbox = IntPtr.Zero;
        }

        if (level.IgnoreCaseCheckbox != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(level.IgnoreCaseCheckbox);
            level.IgnoreCaseCheckbox = IntPtr.Zero;
        }

        if (level.InvertMatchCheckbox != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(level.InvertMatchCheckbox);
            level.InvertMatchCheckbox = IntPtr.Zero;
        }

        level.ResultsPane?.Dispose();
        level.ResultsPane = null;
    }

    private bool OnDrawItem(IntPtr lParam)
    {
        if (lParam == IntPtr.Zero || _parserCombo == IntPtr.Zero)
        {
            return false;
        }

        NativeMethods.DRAWITEMSTRUCT item = Marshal.PtrToStructure<NativeMethods.DRAWITEMSTRUCT>(lParam);
        if (item.hwndItem != _parserCombo)
        {
            return false;
        }

        int itemIndex = unchecked((int)item.itemID);
        if (itemIndex < 0)
        {
            return true;
        }

        string text = GetParserComboItemText(itemIndex);
        bool selected = (item.itemState & NativeMethods.ODS_SELECTED) != 0;
        bool showKeyboardFocus =
            (item.itemState & NativeMethods.ODS_FOCUS) != 0 &&
            (item.itemState & NativeMethods.ODS_COMBOBOXEDIT) != 0 &&
            AppTheme.IsKeyboardFocusVisible(_parserCombo);
        bool configureItem = itemIndex == _parserRules.Count + 1;
        NativeMethods.RECT rect = item.rcItem;
        IntPtr backgroundBrush = selected
            ? AppTheme.SelectionBrush
            : configureItem
                ? AppTheme.SurfaceBrush
                : AppTheme.DataRowBrush;
        NativeMethods.FillRect(item.hDC, ref rect, backgroundBrush);
        if (configureItem && !selected)
        {
            NativeMethods.RECT separator = rect;
            separator.bottom = Math.Min(separator.bottom, separator.top + 1);
            NativeMethods.FillRect(item.hDC, ref separator, AppTheme.BorderBrush);
        }

        int savedDc = NativeMethods.SaveDC(item.hDC);
        try
        {
            NativeMethods.SetBkMode(item.hDC, NativeMethods.TRANSPARENT);
            int textColor = selected
                ? AppTheme.SelectionTextColor
                    : itemIndex == 0
                        ? AppTheme.MutedTextColor
                    : AppTheme.TextColor;
            NativeMethods.SetTextColor(item.hDC, textColor);

            IntPtr font = configureItem && _boldFont != IntPtr.Zero ? _boldFont : _font;
            IntPtr oldFont = font != IntPtr.Zero
                ? NativeMethods.SelectObject(item.hDC, font)
                : IntPtr.Zero;
            try
            {
                NativeMethods.RECT textRect = rect;
                textRect.left += 4;
                textRect.right = Math.Max(textRect.left, textRect.right - 4);
                NativeMethods.DrawTextW(
                    item.hDC,
                    text,
                    text.Length,
                    ref textRect,
                    NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX);
            }
            finally
            {
                if (oldFont != IntPtr.Zero)
                {
                    NativeMethods.SelectObject(item.hDC, oldFont);
                }
            }

        }
        finally
        {
            NativeMethods.RestoreDC(item.hDC, savedDc);
        }

        if (showKeyboardFocus)
        {
            NativeMethods.RECT focusRect = rect;
            focusRect.left += 2;
            focusRect.top += 2;
            focusRect.right -= 2;
            focusRect.bottom -= 2;
            if (focusRect.right > focusRect.left && focusRect.bottom > focusRect.top)
            {
                NativeMethods.FrameRect(item.hDC, ref focusRect, AppTheme.FocusBrush);
            }
        }

        return true;
    }

    private string GetParserComboItemText(int itemIndex)
    {
        if (itemIndex == 0)
        {
            return NoParserText;
        }

        int ruleIndex = itemIndex - 1;
        if (ruleIndex >= 0 && ruleIndex < _parserRules.Count)
        {
            return _parserRules[ruleIndex].Name;
        }

        return ConfigureParserText;
    }

    internal static uint GetThemeMenuCommand(string? themeName, string[]? customThemeNames = null)
    {
        if (string.Equals(themeName, ThemeSettingsStore.DefaultThemeName, StringComparison.OrdinalIgnoreCase))
        {
            return ThemeMenuDarkCommand;
        }

        if (string.Equals(themeName, ThemeSettingsStore.LightThemeName, StringComparison.OrdinalIgnoreCase))
        {
            return ThemeMenuLightCommand;
        }

        if (string.Equals(themeName, ThemeSettingsStore.HighContrastThemeName, StringComparison.OrdinalIgnoreCase))
        {
            return ThemeMenuHighContrastCommand;
        }

        if (customThemeNames is not null)
        {
            int index = Array.FindIndex(customThemeNames,
                name => string.Equals(name, themeName, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                return ThemeMenuFirstCustomCommand + (uint)index;
            }
        }

        return 0;
    }

    internal static string? GetThemeName(uint command, string[]? customThemeNames = null) => command switch
    {
        ThemeMenuDarkCommand => ThemeSettingsStore.DefaultThemeName,
        ThemeMenuLightCommand => ThemeSettingsStore.LightThemeName,
        ThemeMenuHighContrastCommand => ThemeSettingsStore.HighContrastThemeName,
        >= ThemeMenuFirstCustomCommand when customThemeNames is not null &&
            command - ThemeMenuFirstCustomCommand < (uint)customThemeNames.Length =>
            customThemeNames[(int)(command - ThemeMenuFirstCustomCommand)],
        _ => null
    };

    private void OpenThemeMenu()
    {
        if (_themeEditorWindow is not null)
        {
            _themeEditorWindow.Activate();
            return;
        }

        string[] customThemeNames = [];
        try
        {
            customThemeNames = ThemeSettingsStore.GetCustomThemeNames(AppContext.BaseDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Instance.Error(
                "settings.theme_menu_list.failed", "failed", new LogField("message", ex.Message));
        }

        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            RejectThemeChange(_configuredThemeName, "Could not create the Themes menu.");
            return;
        }

        uint command = 0;
        try
        {
            uint checkedCommand = GetThemeMenuCommand(_configuredThemeName, customThemeNames);
            AppendThemeMenuItem(menu, ThemeMenuDarkCommand, "Dark", checkedCommand);
            AppendThemeMenuItem(menu, ThemeMenuLightCommand, "Light", checkedCommand);
            AppendThemeMenuItem(
                menu,
                ThemeMenuHighContrastCommand,
                "High contrast",
                checkedCommand);
            if (customThemeNames.Length > 0)
            {
                AppendThemeMenuSeparator(menu);
                for (int i = 0; i < customThemeNames.Length; i++)
                {
                    AppendThemeMenuItem(
                        menu, ThemeMenuFirstCustomCommand + (uint)i, customThemeNames[i], checkedCommand);
                }
            }

            AppendThemeMenuSeparator(menu);
            AppendThemeMenuItem(menu, ThemeMenuConfigureCommand, "Configure themes...", checkedCommand);

            if (!NativeMethods.GetWindowRect(_themeButton, out NativeMethods.RECT buttonRect))
            {
                throw new InvalidOperationException("Could not position the Themes menu.");
            }

            command = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TPM_LEFTALIGN |
                NativeMethods.TPM_TOPALIGN |
                NativeMethods.TPM_NONOTIFY |
                NativeMethods.TPM_RETURNCMD,
                buttonRect.left,
                buttonRect.bottom,
                _hwnd,
                IntPtr.Zero);
        }
        catch (InvalidOperationException ex)
        {
            RejectThemeChange(_configuredThemeName, ex.Message);
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }

        if (command == ThemeMenuConfigureCommand)
        {
            OpenThemeEditor();
        }
        else if (GetThemeName(command, customThemeNames) is string themeName)
        {
            ApplyTheme(themeName);
        }
    }

    private static void AppendThemeMenuSeparator(IntPtr menu)
    {
        if (!NativeMethods.AppendMenuW(menu, NativeMethods.MF_SEPARATOR, 0, ""))
        {
            throw new InvalidOperationException("Could not populate the Themes menu.");
        }
    }

    private static void AppendThemeMenuItem(
        IntPtr menu,
        uint command,
        string text,
        uint checkedCommand)
    {
        uint flags = NativeMethods.MF_STRING;
        if (command == checkedCommand)
        {
            flags |= NativeMethods.MF_CHECKED;
        }

        if (!NativeMethods.AppendMenuW(menu, flags, command, text))
        {
            throw new InvalidOperationException("Could not populate the Themes menu.");
        }
    }

    private void ApplyTheme(string themeName)
    {
        ThemeDefinition definition = ThemeSettingsStore.LoadDefinitionOrCreate(
            themeName,
            out string? loadError);
        if (loadError is not null)
        {
            RejectThemeChange(themeName, "Could not load theme: " + loadError);
            return;
        }

        if (CommitThemeSelection(themeName, definition, null, null) is string error)
        {
            RejectThemeChange(themeName, error);
        }
    }

    private void OpenThemeEditor()
    {
        if (_configurationWindowOpen)
        {
            return;
        }

        ThemeDefinition restoreDefinition = AppTheme.CurrentDefinition;
        bool selectionCommitted = false;
        _configurationWindowOpen = true;
        try
        {
            string[] themes = ThemeSettingsStore.GetEditorThemeNames(AppContext.BaseDirectory);
            _themeEditorWindow = new ThemeEditorWindow(
                themes, _configuredThemeName, restoreDefinition, PreviewTheme, CommitThemeSelection, DeleteTheme, RenameTheme);
            selectionCommitted = _themeEditorWindow.ShowModal(_hwnd, TryHandleKeyDuringConfiguration);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            RejectThemeChange(_configuredThemeName, "Could not open theme editor: " + ex.Message);
        }
        finally
        {
            _themeEditorWindow = null;
            _configurationWindowOpen = false;
            if (!selectionCommitted && !_closing && AppTheme.CurrentDefinition != restoreDefinition &&
                PreviewTheme(restoreDefinition) is string restoreError)
            {
                RejectThemeChange(_configuredThemeName, "Could not restore theme: " + restoreError);
            }
        }

        string? DeleteTheme(string name, string replacementName, ThemeDefinition definition)
        {
            string? error = DeleteThemeAndPreviewReplacement(name, replacementName, definition, out bool selectionReplaced);
            if (selectionReplaced)
            {
                restoreDefinition = definition;
            }

            return error;
        }

        string? RenameTheme(
            string oldName, string newName, ThemeDefinition definition, ThemeSettings originalSettings,
            ThemeSettings? editedSettings, bool select)
        {
            if (!ThemeSettingsStore.TryRenameCustomTheme(
                    AppContext.BaseDirectory, oldName, newName, originalSettings, editedSettings, select,
                    out bool selectionChanged, out string? error))
            {
                return error ?? "Could not rename theme.";
            }

            if (selectionChanged)
            {
                _configuredThemeName = newName;
                restoreDefinition = definition;
            }

            return null;
        }
    }

    private string? DeleteThemeAndPreviewReplacement(
        string name, string replacementName, ThemeDefinition definition, out bool selectionReplaced)
    {
        AppTheme.PreparedThemeResources prepared;
        try
        {
            prepared = AppTheme.PrepareDefinition(definition);
        }
        catch (InvalidOperationException ex)
        {
            selectionReplaced = false;
            return "Could not prepare the replacement theme: " + ex.Message;
        }

        using (prepared)
        {
            bool deleted = ThemeSettingsStore.TryDeleteCustomTheme(
                AppContext.BaseDirectory, name, replacementName, out selectionReplaced, out string? error);
            if (selectionReplaced)
            {
                _configuredThemeName = replacementName;
            }

            if (!deleted)
            {
                return error ?? "Could not delete theme.";
            }

            ApplyPreparedTheme(prepared);
        }

        return null;
    }

    private string? PreviewTheme(ThemeDefinition definition)
    {
        try
        {
            using AppTheme.PreparedThemeResources prepared = AppTheme.PrepareDefinition(definition);
            ApplyPreparedTheme(prepared);
            return null;
        }
        catch (InvalidOperationException ex)
        {
            return "Could not preview theme: " + ex.Message;
        }
    }

    private string? CommitThemeSelection(
        string themeName, ThemeDefinition definition, ThemeSettings? draft, ThemeSettings? originalSettings)
    {
        bool selectionChanged = !string.Equals(_configuredThemeName, themeName, StringComparison.OrdinalIgnoreCase);
        if (draft is null && !selectionChanged && definition == AppTheme.CurrentDefinition)
        {
            return null;
        }

        AppTheme.PreparedThemeResources prepared;
        try
        {
            prepared = AppTheme.PrepareDefinition(definition);
        }
        catch (InvalidOperationException ex)
        {
            return "Could not prepare theme: " + ex.Message;
        }

        using (prepared)
        {
            string? error = null;
            bool saved = draft is null
                ? !selectionChanged || ApplicationSettingsStore.TrySetTheme(themeName, out error)
                : selectionChanged
                    ? ThemeSettingsStore.TrySaveCustomThemeAndSelect(AppContext.BaseDirectory, themeName, draft, originalSettings, out error)
                    : ThemeSettingsStore.TrySaveCustomTheme(AppContext.BaseDirectory, themeName, draft, originalSettings, out error);
            if (!saved)
            {
                return "Could not save theme: " + (error ?? "unknown error");
            }

            ApplyPreparedTheme(prepared);
        }

        _configuredThemeName = themeName;
        AppLog.Instance.Info(
            "settings.theme_change.succeeded",
            "applied",
            new LogField("theme", themeName),
            new LogField("path", ApplicationSettingsStore.StorePath));
        return null;
    }

    private void ApplyPreparedTheme(AppTheme.PreparedThemeResources prepared)
    {
        AppTheme.ApplyPreparedPalette(prepared, GetThemeWindows());
        AppTheme.ApplyTooltip(_tooltipWindow);
    }

    private IntPtr[] GetThemeWindows()
    {
        IntPtr[] auxiliaryWindows = AuxiliaryWindowRegistry.GetOpenWindowsSnapshot();
        var windows = new IntPtr[auxiliaryWindows.Length + 1];
        windows[0] = _hwnd;
        Array.Copy(auxiliaryWindows, 0, windows, 1, auxiliaryWindows.Length);
        return windows;
    }

    private void QueueSystemThemeRefresh()
    {
        if (_systemThemeRefreshPending || !AppTheme.RequiresSystemColorRefresh)
        {
            return;
        }

        _systemThemeRefreshPending = true;
        if (!NativeMethods.PostMessageW(
                _hwnd,
                NativeMethods.WM_APP_REFRESH_SYSTEM_THEME,
                IntPtr.Zero,
                IntPtr.Zero))
        {
            _systemThemeRefreshPending = false;
        }
    }

    private void RefreshSystemTheme()
    {
        _systemThemeRefreshPending = false;
        AppTheme.PreparedThemeResources? prepared;
        try
        {
            prepared = AppTheme.PrepareSystemColorRefresh();
        }
        catch (InvalidOperationException ex)
        {
            RejectThemeChange(_configuredThemeName, "Could not refresh system colors: " + ex.Message);
            return;
        }

        if (prepared is null)
        {
            return;
        }

        using (prepared)
        {
            ApplyPreparedTheme(prepared);
        }

        AppLog.Instance.Info(
            "settings.theme_system_colors.succeeded",
            "applied",
            new LogField("theme", _configuredThemeName));
    }

    private void RejectThemeChange(string themeName, string error)
    {
        AppLog.Instance.Error(
            "settings.theme_change.failed",
            "failed",
            new LogField("theme", themeName),
            new LogField("path", ApplicationSettingsStore.StorePath),
            new LogField("message", error));
        ShowErrorNotice(error + Environment.NewLine + Environment.NewLine + "The current theme remains active.", () => _hwnd);
    }

    private void OnCommand(IntPtr wParam, IntPtr lParam)
    {
        int notification = NativeMethods.HighWord(wParam);
        if (lParam == _openButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenFileInCurrentWindow();
            return;
        }

        if (_documentStartup is not null)
        {
            return;
        }

        if (lParam == _pasteButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenClipboardText();
            return;
        }

        if (lParam == _parserCombo && notification == NativeMethods.CBN_SELCHANGE && !_updatingParserCombo)
        {
            OnParserSelectionChanged();
            return;
        }

        if (lParam == _parserCombo && notification == NativeMethods.CBN_DROPDOWN && !_updatingParserCombo)
        {
            ReloadParserRulesForDropdown();
            AppTheme.ApplyComboPopup(_parserCombo);
            return;
        }

        if (lParam == _highlightingButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenHighlightRuleManager();
            return;
        }

        if (lParam == _themeButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenThemeMenu();
            return;
        }

        if (lParam == _regexReferenceButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenRegexReference();
            return;
        }

        if (lParam == _guideButton && notification == NativeMethods.BN_CLICKED)
        {
            OpenGuide();
            return;
        }

        SearchLevelState? inputLevel = FindSearchLevelByInputVisibilityButton(lParam);
        SearchBranchState? inputDetachedBranch = null;
        int inputIndex = -1;
        if (inputLevel is not null)
        {
            TryLocateSearchLevel(inputLevel, out inputDetachedBranch, out inputIndex);
        }

        bool inputDetached = inputDetachedBranch is not null;
        int inputActiveCount = inputDetachedBranch?.ActiveLevelCount ?? _activeSearchLevelCount;
        if (inputLevel is not null &&
            inputIndex >= 0 &&
            inputIndex < inputActiveCount &&
            notification == NativeMethods.BN_CLICKED)
        {
            bool showInputPane = IsButtonChecked(inputLevel.InputVisibilityButton);
            SetSearchLevelInputVisibility(inputLevel, showInputPane);
            if (!inputDetached && inputLevel.IsParserFilter && inputIndex < _parserFilterInputVisibility.Count)
            {
                _parserFilterInputVisibility[inputIndex] = showInputPane;
            }

            if (!inputDetached && inputIndex == 0 &&
                showInputPane &&
                (_customSearchAreaRatio is <= 0d or >= 1d))
            {
                _customSearchAreaRatio = null;
            }

            EndSearchResultsResize();
            UpdateLayout();
            return;
        }

        if (_updatingSearchControls)
        {
            return;
        }

        SearchLevelState? moveUpLevel = FindSearchLevelByMoveUpButton(lParam);
        if (moveUpLevel is not null && notification == NativeMethods.BN_CLICKED)
        {
            if (TryLocateSearchLevel(moveUpLevel, out SearchBranchState? detachedBranch, out int index))
            {
                if (detachedBranch is not null)
                {
                    WithDetachedSearchBranch(detachedBranch, () => MoveDetachedSearchUp(index));
                }
                else
                {
                    MoveManualSearchUp(index);
                }
            }

            return;
        }

        SearchLevelState? detachLevel = FindSearchLevelByDetachButton(lParam);
        if (detachLevel is not null && notification == NativeMethods.BN_CLICKED)
        {
            if (TryLocateSearchLevel(
                    detachLevel,
                    out SearchBranchState? detachedBranch,
                    out int detachIndex))
            {
                if (detachedBranch is not null &&
                    UsesParentBranchAction(detachedBranch.IsRoot, detachIndex))
                {
                    ReattachDetachedFilterBranch(detachedBranch.Id);
                }
                else
                {
                    DetachFilterBranch(detachedBranch ?? _rootSearchBranch, detachIndex);
                }
            }

            return;
        }

        SearchLevelState? editedSearchLevel = FindSearchLevelByEdit(lParam);
        if (editedSearchLevel is not null && notification == NativeMethods.EN_CHANGE)
        {
            if (TryLocateSearchLevel(
                    editedSearchLevel,
                    out SearchBranchState? detachedBranch,
                    out int changedLevelIndex))
            {
                DiscardPendingSessionViews(detachedBranch ?? _rootSearchBranch, changedLevelIndex);
                if (detachedBranch is not null)
                {
                    SearchBranchState[] dependentChildren = GetDirectChildBranchSnapshot(detachedBranch)
                        .Where(child => BranchUsesLocalLevel(child.ParentPrefixCount, changedLevelIndex))
                        .ToArray();
                    WithDetachedSearchBranch(
                        detachedBranch,
                        () =>
                        {
                            SearchOptions[] previousOptions = GetDetachedActiveSearchOptions();
                            NormalizeDetachedSearchLevelsFromControls();
                            RestartDetachedSearchAfterInputChange(changedLevelIndex, previousOptions);
                        });
                    QueueChildBranches(dependentChildren);
                }
                else
                {
                    SearchBranchState[] dependentChildren = GetDirectChildBranchSnapshot(_rootSearchBranch)
                        .Where(child => BranchUsesLocalLevel(child.ParentPrefixCount, changedLevelIndex))
                        .ToArray();
                    SearchOptions[] previousOptions = GetActiveSearchOptions();
                    NormalizeSearchLevelsFromControls();
                    RestartSearchAfterInputChange(changedLevelIndex, previousOptions);
                    QueueChildBranches(dependentChildren);
                }
            }

            return;
        }

        SearchLevelState? optionSearchLevel = FindSearchLevelByOptionControl(lParam);
        if (optionSearchLevel is not null && notification == NativeMethods.BN_CLICKED)
        {
            if (TryLocateSearchLevel(
                    optionSearchLevel,
                    out SearchBranchState? detachedBranch,
                    out int changedLevelIndex))
            {
                DiscardPendingSessionViews(detachedBranch ?? _rootSearchBranch, changedLevelIndex);
                if (detachedBranch is not null)
                {
                    SearchBranchState[] dependentChildren = GetDirectChildBranchSnapshot(detachedBranch)
                        .Where(child => BranchUsesLocalLevel(child.ParentPrefixCount, changedLevelIndex))
                        .ToArray();
                    WithDetachedSearchBranch(
                        detachedBranch,
                        () =>
                        {
                            SearchOptions[] previousOptions = GetDetachedActiveSearchOptions();
                            NormalizeDetachedSearchLevelsFromControls();
                            RestartDetachedSearchAfterInputChange(changedLevelIndex, previousOptions);
                        });
                    QueueChildBranches(dependentChildren);
                }
                else
                {
                    SearchBranchState[] dependentChildren = GetDirectChildBranchSnapshot(_rootSearchBranch)
                        .Where(child => BranchUsesLocalLevel(child.ParentPrefixCount, changedLevelIndex))
                        .ToArray();
                    SearchOptions[] previousOptions = GetActiveSearchOptions();
                    NormalizeSearchLevelsFromControls();
                    RestartSearchAfterInputChange(changedLevelIndex, previousOptions);
                    QueueChildBranches(dependentChildren);
                }
            }
        }
    }

    private void RestartSearchAfterInputChange(
        int changedLevelIndex = 0,
        IReadOnlyList<SearchOptions>? previousOptions = null,
        bool dispatchImmediately = false)
    {
        SearchOptions[] options = GetActiveSearchOptions();
        int searchStartLevel = GetSearchStartLevelForInputChange(changedLevelIndex, previousOptions ?? Array.Empty<SearchOptions>(), options);

        if (options.Length == 0)
        {
            _latestSearchRequestId = ++_nextSearchRequestId;
            _pendingSearchStartLevel = 0;
            NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
            CancelActiveSearch();
            ClearPausedSearchCheckpoint();
            ClearPendingLowerSearchChange();
            _appendSearchPending = false;
            _appendSearchInProgress = false;
            _searchStale = false;
            _searchInProgress = false;
            _searchDisplayActive = false;
            _searchProgressPercentage = 0d;
            _searchMatchedLineCount = 0;
            _searchErrorText = string.Empty;
            SetActiveSearchResultStatus(string.Empty);
            UpdateLayout();
            return;
        }

        if (!TryValidateSearchOptions(options, searchStartLevel))
        {
            ClearPendingLowerSearchChange();
            return;
        }

        if (searchStartLevel > 0 && HasActiveWorkerBeforeLevel(searchStartLevel))
        {
            NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
            StorePendingLowerSearchChange(searchStartLevel, options);
            return;
        }

        _latestSearchRequestId = ++_nextSearchRequestId;
        _pendingSearchStartLevel = searchStartLevel;
        NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
        CancelActiveSearch();
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        ClearPausedSearchCheckpoint();
        ClearPendingLowerSearchChange();

        if (searchStartLevel > 0 && searchStartLevel >= options.Length && TryCompleteSearchFromExistingPrefix(options.Length))
        {
            _pendingSearchStartLevel = 0;
            return;
        }

        _searchStale = false;
        _searchInProgress = true;
        _searchDisplayActive = true;
        _searchProgressPercentage = 0d;
        _searchMatchedLineCount = 0;
        _searchErrorText = string.Empty;
        if (searchStartLevel > 0)
        {
            ShowSearchEmptyReadersFromLevel(searchStartLevel, options);
        }
        else
        {
            ShowActiveSearchEmptyReaders(options);
        }

        UpdateLayout();
        if (dispatchImmediately)
        {
            DispatchPendingSearch();
        }
        else
        {
            NativeMethods.SetTimer(_hwnd, SearchDebounceTimerId, SearchDebounceMs, IntPtr.Zero);
        }
    }

    private int GetSearchStartLevelForInputChange(
        int changedLevelIndex,
        IReadOnlyList<SearchOptions> previousOptions,
        IReadOnlyList<SearchOptions> currentOptions)
    {
        if (changedLevelIndex <= 0 || currentOptions.Count == 0 || _searchStale)
        {
            return 0;
        }

        int requiredPrefixCount = Math.Min(changedLevelIndex, currentOptions.Count);
        if (requiredPrefixCount == 0 || previousOptions.Count < requiredPrefixCount)
        {
            return 0;
        }

        for (int i = 0; i < requiredPrefixCount; i++)
        {
            if (!previousOptions[i].Equals(currentOptions[i]))
            {
                return 0;
            }
        }

        return GetFilteredReaderPrefix(requiredPrefixCount) is null ? 0 : changedLevelIndex;
    }

    private bool TryCompleteSearchFromExistingPrefix(int optionCount)
    {
        if (optionCount <= 0)
        {
            return false;
        }

        FilteredLogRecordSource[]? prefixReaders = GetFilteredReaderPrefix(optionCount);
        if (prefixReaders is null || prefixReaders.Length == 0)
        {
            return false;
        }

        _searchStale = false;
        _searchInProgress = false;
        _searchDisplayActive = true;
        _searchProgressPercentage = 100d;
        _searchMatchedLineCount = prefixReaders[^1].MatchedLineCount;
        _searchErrorText = string.Empty;
        SetSearchResultStatusFromLevel(optionCount, string.Empty);
        UpdateLayout();
        return true;
    }

    private bool TryValidateSearchOptions(IReadOnlyList<SearchOptions> options, int searchStartLevel = 0)
    {
        for (int i = 0; i < options.Count; i++)
        {
            SearchOptions option = options[i];
            try
            {
                LogSearchBuilder.ValidateOptions(option);
            }
            catch (ArgumentException ex) when (option.UseRegex)
            {
                string query = FormatSearchQuerySummary(options);
                NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
                _latestSearchRequestId = ++_nextSearchRequestId;
                CancelActiveSearch();
                _appendSearchPending = false;
                _appendSearchInProgress = false;
                _searchInProgress = false;
                _searchDisplayActive = true;
                _searchErrorText = "Regex error";
                int affectedStartLevel = searchStartLevel > 0 ? Math.Max(searchStartLevel, i) : 0;
                SetSearchResultStatusFromLevel(affectedStartLevel, string.Empty, disposeReader: false, preserveColumnWidths: true);
                FailChildBranchesWaitingForPrefix(_rootSearchBranch, i, _searchErrorText);
                UpdateLayout();
                AppLog.Instance.Error(
                    "search.failed",
                    "failed",
                    new LogField("requestId", _latestSearchRequestId.ToString()),
                    new LogField("query", query),
                    new LogField("queryLength", query.Length.ToString()),
                    new LogField("searchLevelCount", options.Count.ToString()),
                    new LogField("failedSearchLevel", (i + 1).ToString()),
                    new LogField("useRegex", option.UseRegex.ToString()),
                    new LogField("ignoreCase", option.IgnoreCase.ToString()),
                    new LogField("invertMatch", option.InvertMatch.ToString()),
                    new LogField("durationMs", "0"),
                    new LogField("reason", ex.Message));
                return false;
            }
        }

        return true;
    }

    private void OnTimer(nuint timerId)
    {
        SearchBranchState? detachedBranch = FindDetachedSearchBranchByTimer(timerId);
        if (detachedBranch is not null)
        {
            NativeMethods.KillTimer(_hwnd, detachedBranch.DebounceTimerId);
            WithDetachedSearchBranch(detachedBranch, DispatchPendingDetachedSearch);
            return;
        }

        if (timerId != SearchDebounceTimerId)
        {
            return;
        }

        NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
        DispatchPendingSearch();
    }

    private void RestartDetachedSearchAfterInputChange(
        int changedLocalIndex,
        IReadOnlyList<SearchOptions>? previousOptions = null,
        bool dispatchImmediately = false,
        bool preserveFollowTail = false)
    {
        SearchBranchRuntime? runtime = _detachedSearchRuntime;
        if (_detachedFilterWindow is null || runtime is null)
        {
            return;
        }

        SearchOptions[] options = GetDetachedActiveSearchOptions();
        NativeMethods.KillTimer(_hwnd, DetachedSearchDebounceTimerId);
        if (_detachedActiveSearchLevelCount == 0)
        {
            runtime.LatestRequestId = ++_nextSearchRequestId;
            CancelSearch(runtime);
            ResetSearchRuntimeDisplay(runtime);
            UpdateDetachedBranchActions();
            UpdateLayout();
            return;
        }

        SearchBranchState branch = RequireDetachedSearchBranch();
        int prefixCount = GetEffectivePrefixCount(branch);
        int changedEffectiveIndex = Math.Clamp(
            prefixCount + Math.Max(0, changedLocalIndex),
            prefixCount,
            options.Length - 1);
        int startLevel = GetDetachedSearchStartLevelForInputChange(
            changedEffectiveIndex,
            previousOptions ?? Array.Empty<SearchOptions>(),
            options);
        if (!TryValidateDetachedSearchOptions(options, startLevel))
        {
            return;
        }

        runtime.LatestRequestId = ++_nextSearchRequestId;
        runtime.PendingStartLevel = startLevel;
        runtime.RestartAfterPrefixCompletes = false;
        CancelSearch(runtime);
        runtime.AppendPending = false;
        runtime.AppendInProgress = false;
        runtime.PausedCheckpoint = null;
        runtime.WaitingForPausedRequestId = 0;
        runtime.PendingLowerChange = null;
        if (!preserveFollowTail)
        {
            runtime.FollowTailOnNextUpdate = false;
        }
        runtime.Stale = false;
        runtime.InProgress = true;
        runtime.DisplayActive = true;
        runtime.ProgressPercentage = 0d;
        runtime.MatchedLineCount = 0;
        runtime.ErrorText = string.Empty;
        ShowDetachedSearchEmptyReadersFromLevel(startLevel, options);
        UpdateLayout();

        if (IsParentPrefixRefreshInProgress(branch))
        {
            runtime.RestartAfterPrefixCompletes = true;
            _detachedFilterWindow.InvalidateFooter();
            return;
        }

        if (dispatchImmediately)
        {
            DispatchPendingDetachedSearch();
        }
        else
        {
            NativeMethods.SetTimer(_hwnd, DetachedSearchDebounceTimerId, SearchDebounceMs, IntPtr.Zero);
        }
    }

    private static void ResetSearchRuntimeDisplay(SearchBranchRuntime runtime)
    {
        runtime.PendingStartLevel = 0;
        runtime.RestartAfterPrefixCompletes = false;
        runtime.AppendPending = false;
        runtime.AppendInProgress = false;
        runtime.Stale = false;
        runtime.InProgress = false;
        runtime.DisplayActive = false;
        runtime.ProgressPercentage = 0d;
        runtime.MatchedLineCount = 0;
        runtime.ErrorText = string.Empty;
        runtime.PausedCheckpoint = null;
        runtime.WaitingForPausedRequestId = 0;
        runtime.PendingLowerChange = null;
        runtime.FollowTailOnNextUpdate = false;
    }

    private int GetDetachedSearchStartLevelForInputChange(
        int changedEffectiveIndex,
        IReadOnlyList<SearchOptions> previousOptions,
        IReadOnlyList<SearchOptions> currentOptions)
    {
        int prefixCount = GetEffectivePrefixCount(RequireDetachedSearchBranch());
        if (changedEffectiveIndex <= prefixCount || currentOptions.Count == 0 || _detachedSearchRuntime?.Stale == true)
        {
            return prefixCount;
        }

        int requiredCount = Math.Min(changedEffectiveIndex, currentOptions.Count);
        if (previousOptions.Count < requiredCount)
        {
            return prefixCount;
        }

        for (int i = 0; i < requiredCount; i++)
        {
            if (!previousOptions[i].Equals(currentOptions[i]))
            {
                return prefixCount;
            }
        }

        if (_detachedSearchRuntime is SearchBranchRuntime runtime &&
            IsSearchRuntimeUpdatingBeforeLevel(runtime, changedEffectiveIndex))
        {
            return prefixCount;
        }

        int detachedPrefixCount = changedEffectiveIndex - prefixCount;
        return GetDetachedFilteredReaderPrefix(detachedPrefixCount) is null
            ? prefixCount
            : changedEffectiveIndex;
    }

    private bool TryValidateDetachedSearchOptions(
        IReadOnlyList<SearchOptions> options,
        int searchStartLevel)
    {
        SearchBranchRuntime? runtime = _detachedSearchRuntime;
        if (runtime is null)
        {
            return false;
        }

        for (int i = 0; i < options.Count; i++)
        {
            try
            {
                LogSearchBuilder.ValidateOptions(options[i]);
            }
            catch (ArgumentException ex) when (options[i].UseRegex)
            {
                NativeMethods.KillTimer(_hwnd, DetachedSearchDebounceTimerId);
                runtime.LatestRequestId = ++_nextSearchRequestId;
                CancelSearch(runtime);
                runtime.AppendPending = false;
                runtime.AppendInProgress = false;
                runtime.RestartAfterPrefixCompletes = false;
                runtime.FollowTailOnNextUpdate = false;
                runtime.InProgress = false;
                runtime.DisplayActive = true;
                runtime.ErrorText = "Regex error";
                SetDetachedSearchResultStatusFromLevel(
                    Math.Max(searchStartLevel, i),
                    string.Empty,
                    disposeReader: false,
                    preserveColumnWidths: true);
                FailChildBranchesWaitingForPrefix(
                    RequireDetachedSearchBranch(),
                    i,
                    runtime.ErrorText);
                _detachedFilterWindow?.InvalidateFooter();
                AppLog.Instance.Error(
                    "search.failed",
                    "failed",
                    new LogField("requestId", runtime.LatestRequestId.ToString()),
                    new LogField("query", FormatSearchQuerySummary(options)),
                    new LogField("searchLevelCount", options.Count.ToString()),
                    new LogField("failedSearchLevel", (i + 1).ToString()),
                    new LogField("reason", ex.Message));
                return false;
            }
        }

        return true;
    }

    private void QueueDependentChildBranches(
        SearchBranchState parent,
        int changedLocalIndex = -1,
        bool isFileUpdate = false)
    {
        QueueChildBranches(
            GetDirectChildBranchSnapshot(parent)
                .Where(child => changedLocalIndex < 0 ||
                    BranchUsesLocalLevel(child.ParentPrefixCount, changedLocalIndex)),
            isFileUpdate);
    }

    private void QueueChildBranches(
        IEnumerable<SearchBranchState> branches,
        bool isFileUpdate = false)
    {
        foreach (SearchBranchState child in branches.ToArray())
        {
            if (!_detachedSearchBranches.Contains(child))
            {
                continue;
            }

            WithDetachedSearchBranch(
                child,
                () => QueueDetachedRestartAfterParentPrefix(isFileUpdate));
            QueueDependentChildBranches(child, isFileUpdate: isFileUpdate);
        }
    }

    private void QueueDetachedRestartAfterParentPrefix(bool isFileUpdate = false)
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        SearchBranchRuntime? runtime = _detachedSearchRuntime;
        if (_detachedFilterWindow is null || runtime is null)
        {
            return;
        }

        if (_detachedActiveSearchLevelCount == 0)
        {
            ResetSearchRuntimeDisplay(runtime);
            return;
        }

        if (TryGetCurrentFileSize(out long currentFileSize) && currentFileSize == 0)
        {
            HandleDetachedObservedZeroFileSize();
            return;
        }

        SearchOptions[] options = GetDetachedActiveSearchOptions();
        int prefixCount = GetEffectivePrefixCount(branch);
        if (!TryValidateDetachedSearchOptions(options, prefixCount))
        {
            return;
        }

        NativeMethods.KillTimer(_hwnd, DetachedSearchDebounceTimerId);
        CancelSearch(runtime);
        runtime.RestartAfterPrefixCompletes = true;
        runtime.FollowTailOnNextUpdate |= isFileUpdate;
        runtime.InProgress = true;
        runtime.DisplayActive = true;
        runtime.ProgressPercentage = 0d;
        runtime.MatchedLineCount = 0;
        runtime.ErrorText = string.Empty;
        ShowDetachedSearchEmptyReadersFromLevel(prefixCount, options);
        if (!IsParentPrefixRefreshInProgress(branch))
        {
            RestartDetachedSearchAfterInputChange(
                0,
                dispatchImmediately: true,
                preserveFollowTail: true);
        }
        else
        {
            _detachedFilterWindow.InvalidateFooter();
        }
    }

    private bool IsParentPrefixRefreshInProgress(SearchBranchState branch)
    {
        for (SearchBranchState current = branch;
            current.Parent is SearchBranchState parent;
            current = parent)
        {
            int requiredParentLevel = GetEffectivePrefixCount(parent) +
                Math.Min(current.ParentPrefixCount, parent.ActiveLevelCount);
            if (IsSearchRuntimeUpdatingBeforeLevel(parent.Runtime, requiredParentLevel))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSearchRuntimeUpdatingBeforeLevel(
        SearchBranchRuntime runtime,
        int level)
    {
        if (level <= 0)
        {
            return false;
        }

        if (runtime.AppendPending || runtime.AppendInProgress || runtime.WaitingForPausedRequestId != 0)
        {
            return true;
        }

        if (!runtime.InProgress)
        {
            return false;
        }

        lock (runtime.CancellationSync)
        {
            int startLevel = runtime.ActiveCancellation is not null &&
                runtime.ActiveWorkerRequestId == runtime.LatestRequestId
                    ? runtime.ActiveWorkerStartLevel
                    : runtime.PendingStartLevel;
            return startLevel < level;
        }
    }

    private FilteredLogRecordSource[]? GetDetachedFilteredReaderPrefix(int count)
    {
        if (count < 0 || count > _detachedActiveSearchLevelCount)
        {
            return null;
        }

        FilteredLogRecordSource[] readers = new FilteredLogRecordSource[count];
        for (int i = 0; i < count; i++)
        {
            if (_detachedSearchLevels[i].ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource reader })
            {
                return null;
            }

            readers[i] = reader;
        }

        return readers;
    }

    private FilteredLogRecordSource[]? GetDetachedEffectiveFilteredReaderPrefix(int count)
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        List<SearchLevelState> effectiveLevels = GetEffectiveLevels(branch);
        int prefixCount = GetEffectivePrefixCount(branch);
        if (count < prefixCount || count > prefixCount + _detachedActiveSearchLevelCount)
        {
            return null;
        }

        FilteredLogRecordSource[] readers = new FilteredLogRecordSource[count];
        for (int i = 0; i < count; i++)
        {
            if (effectiveLevels[i].ResultsPane?.Reader is not ProjectedViewport { Source: FilteredLogRecordSource reader })
            {
                return null;
            }

            readers[i] = reader;
        }

        return readers;
    }

    private int[] GetDetachedSearchVisibleLineCounts(int effectiveCount)
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        List<SearchLevelState> effectiveLevels = GetEffectiveLevels(branch);
        int[] visibleLines = new int[effectiveCount];
        for (int i = 0; i < effectiveCount && i < effectiveLevels.Count; i++)
        {
            visibleLines[i] = effectiveLevels[i].ResultsPane?.VisibleDataLineCount ?? 1;
        }

        return visibleLines;
    }

    private void ShowDetachedSearchEmptyReadersFromLevel(
        int effectiveStartLevel,
        IReadOnlyList<SearchOptions> options)
    {
        int prefixCount = GetEffectivePrefixCount(RequireDetachedSearchBranch());
        int localStart = Math.Max(0, effectiveStartLevel - prefixCount);
        for (int i = localStart; i < _detachedSearchLevels.Count; i++)
        {
            if (i < _detachedActiveSearchLevelCount)
            {
                ShowSearchEmptyReader(_detachedSearchLevels[i].ResultsPane, options, prefixCount + i);
            }
            else
            {
                _detachedSearchLevels[i].ResultsPane?.SetStatus(string.Empty);
            }
        }
    }

    private void SetDetachedSearchResultStatusFromLevel(
        int effectiveStartLevel,
        string status,
        bool disposeReader = true,
        bool preserveColumnWidths = false)
    {
        int prefixCount = GetEffectivePrefixCount(RequireDetachedSearchBranch());
        int localStart = Math.Max(0, effectiveStartLevel - prefixCount);
        for (int i = localStart; i < _detachedSearchLevels.Count; i++)
        {
            if (i < _detachedActiveSearchLevelCount)
            {
                _detachedSearchLevels[i].ResultsPane?.SetStatus(status, disposeReader, preserveColumnWidths);
            }
        }
    }

    private void DispatchPendingDetachedSearch()
    {
        SearchBranchRuntime? runtime = _detachedSearchRuntime;
        if (_closing || runtime is null || _detachedActiveSearchLevelCount == 0)
        {
            return;
        }

        SearchOptions[] options = GetDetachedActiveSearchOptions();
        int prefixCount = GetEffectivePrefixCount(RequireDetachedSearchBranch());
        int startLevel = Math.Max(prefixCount, runtime.PendingStartLevel);
        runtime.PendingStartLevel = 0;
        FilteredLogRecordSource[]? prefixReaders = startLevel == 0
            ? Array.Empty<FilteredLogRecordSource>()
            : GetDetachedEffectiveFilteredReaderPrefix(startLevel);
        if (startLevel > 0 && prefixReaders is null)
        {
            runtime.RestartAfterPrefixCompletes = true;
            return;
        }

        bool followTail = runtime.FollowTailOnNextUpdate;
        runtime.FollowTailOnNextUpdate = false;
        DispatchDetachedSearch(runtime, options, startLevel, prefixReaders, followTail);
    }

    private void DispatchDetachedSearch(
        SearchBranchRuntime runtime,
        SearchOptions[] options,
        int startLevel,
        IReadOnlyList<FilteredLogRecordSource>? prefixReaders,
        bool followTail)
    {
        if (_closing ||
            options.Length == 0 ||
            _detectedEncoding is not DetectedEncodingInfo detected ||
            !ReferenceEquals(runtime, _detachedSearchRuntime))
        {
            return;
        }

        FilteredLogRecordSource[] readerSnapshots = Array.Empty<FilteredLogRecordSource>();
        if (startLevel > 0)
        {
            if (prefixReaders is null || prefixReaders.Count < startLevel || startLevel >= options.Length)
            {
                runtime.RestartAfterPrefixCompletes = true;
                return;
            }

            readerSnapshots = new FilteredLogRecordSource[startLevel];
            for (int i = 0; i < startLevel; i++)
            {
                readerSnapshots[i] = (FilteredLogRecordSource)prefixReaders[i].CloneForWorker();
            }
        }

        long requestId = runtime.LatestRequestId;
        int[] visibleLines = GetDetachedSearchVisibleLineCounts(options.Length);
        SearchOptions[] workerOptions = CopySearchOptions(options);
        DisplayParserRule? workerParserRule = GetEffectiveSearchParserRule();
        SearchOptions[] workerManualOptions = GetManualSearchOptions(workerOptions, workerParserRule);
        string query = FormatSearchQuerySummary(workerOptions);
        bool useRegex = AnySearchOptionUsesRegex(workerOptions);
        bool ignoreCase = AnySearchOptionIgnoresCase(workerOptions);
        bool invertMatch = AnySearchOptionInvertsMatch(workerOptions);
        LogContentSource workerSource = _contentSource;
        IntPtr hwnd = _hwnd;
        CancellationTokenSource searchCancellation = BeginSearchCancellation(runtime, requestId, startLevel);
        CancellationToken cancellationToken = searchCancellation.Token;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            long lastMatchedLineCount = 0;
            double lastProgressPercentage = 0d;
            try
            {
                void OnProgress(StagedSearchProgressUpdate update)
                {
                    ThrowIfCancelledBeforePostingUpdate(update, cancellationToken);
                    lastMatchedLineCount = GetFinalMatchedLineCount(update.MatchedLineCounts);
                    lastProgressPercentage = update.ProgressPercentage;
                    Post(new SearchWorkerResult
                    {
                        RequestId = requestId,
                        Query = query,
                        SearchLevelCount = workerOptions.Length,
                        UseRegex = useRegex,
                        IgnoreCase = ignoreCase,
                        InvertMatch = invertMatch,
                        Options = CopySearchOptions(workerOptions),
                        Success = true,
                        Readers = update.Readers,
                        PreloadedVisibleLines = visibleLines,
                        ProgressPercentage = update.ProgressPercentage,
                        MatchedLineCount = lastMatchedLineCount,
                        StageMatchedLineCounts = update.MatchedLineCounts,
                        SearchStartLevel = startLevel,
                        ElapsedMilliseconds = update.ElapsedMilliseconds,
                        IsAppendUpdate = followTail,
                        IsFinal = update.IsFinal,
                        IsPaused = update.IsPaused,
                        ProcessedOffset = update.ProcessedOffset,
                        TargetFileSize = update.TargetFileSize
                    });
                }

                if (startLevel == 0)
                {
                    LogSearchBuilder.BuildStagedFilteredReadersIncremental(
                        workerSource,
                        detected.Encoding,
                        detected.DataOffset,
                        workerManualOptions,
                        visibleLines,
                        OnProgress,
                        cancellationToken,
                        workerParserRule);
                }
                else
                {
                    LogSearchBuilder.BuildChangedStagedFilteredReadersIncremental(
                        readerSnapshots,
                        startLevel,
                        workerManualOptions,
                        visibleLines,
                        OnProgress,
                        cancellationToken,
                        workerParserRule);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AppLog.Instance.Info(
                    "search.branch.cancelled",
                    "cancelled",
                    new LogField("requestId", requestId.ToString()),
                    new LogField("runtimeId", runtime.Id.ToString()),
                    new LogField("durationMs", stopwatch.ElapsedMilliseconds.ToString()));
            }
            catch (FilteredLineStaleException ex)
            {
                PostFailure(ex.Message, isStale: true);
            }
            catch (Exception ex)
            {
                PostFailure(ex.Message, isStale: false);
            }
            finally
            {
                foreach (FilteredLogRecordSource snapshot in readerSnapshots)
                {
                    snapshot.Dispose();
                }

                DisposeSearchCancellation(runtime, searchCancellation);
            }

            void PostFailure(string message, bool isStale)
            {
                Post(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    IsStale = isStale,
                    Message = message,
                    ProgressPercentage = lastProgressPercentage,
                    MatchedLineCount = lastMatchedLineCount,
                    SearchStartLevel = startLevel,
                    ElapsedMilliseconds = stopwatch.ElapsedMilliseconds,
                    IsAppendUpdate = followTail,
                    IsFinal = true
                });
            }

            void Post(SearchWorkerResult result)
            {
                result.RuntimeId = runtime.Id;
                GCHandle handle = GCHandle.Alloc(result);
                if (!NativeMethods.PostMessageW(
                    hwnd,
                    NativeMethods.WM_APP_SEARCH_COMPLETE,
                    IntPtr.Zero,
                    GCHandle.ToIntPtr(handle)))
                {
                    DisposeReaders(result.Readers);
                    handle.Free();
                }
            }
        });
    }

    private void DispatchPendingSearch()
    {
        SearchOptions[] options = GetActiveSearchOptions();
        int searchStartLevel = _pendingSearchStartLevel;
        _pendingSearchStartLevel = 0;
        if (searchStartLevel > 0 && searchStartLevel < options.Length)
        {
            FilteredLogRecordSource[]? prefixReaders = GetFilteredReaderPrefix(searchStartLevel);
            if (prefixReaders is not null)
            {
                DispatchChangedSearch(_latestSearchRequestId, prefixReaders, searchStartLevel, options);
                return;
            }
        }

        DispatchSearch(_latestSearchRequestId, options);
    }

    private void DispatchSearch(long requestId, SearchOptions[] options)
    {
        if (_closing || options.Length == 0 || _detectedEncoding is not DetectedEncodingInfo detected)
        {
            return;
        }

        int[] visibleLines = GetActiveSearchVisibleLineCounts();
        LogContentSource workerSource = _contentSource;
        IntPtr hwnd = _hwnd;
        SearchOptions[] workerOptions = CopySearchOptions(options);
        string query = FormatSearchQuerySummary(workerOptions);
        bool useRegex = AnySearchOptionUsesRegex(workerOptions);
        bool ignoreCase = AnySearchOptionIgnoresCase(workerOptions);
        bool invertMatch = AnySearchOptionInvertsMatch(workerOptions);
        DisplayParserRule? workerParserRule = GetEffectiveSearchParserRule();
        SearchOptions[] workerManualOptions = GetManualSearchOptions(workerOptions, workerParserRule);
        SearchBranchRuntime runtime = _mainSearchRuntime;
        CancellationTokenSource searchCancellation = BeginSearchCancellation(runtime, requestId, searchStartLevel: 0);
        CancellationToken cancellationToken = searchCancellation.Token;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stopwatch workerStopwatch = Stopwatch.StartNew();
            long lastMatchedLineCount = 0;
            double lastProgressPercentage = 0d;
            int totalVisibleLines = 0;
            foreach (int visibleLineCount in visibleLines)
            {
                totalVisibleLines += visibleLineCount;
            }

            AppLog.Instance.Info(
                "search.begin",
                "begin",
                new LogField("requestId", requestId.ToString()),
                new LogField("query", query),
                new LogField("queryLength", query.Length.ToString()),
                new LogField("searchLevelCount", workerOptions.Length.ToString()),
                new LogField("useRegex", useRegex.ToString()),
                new LogField("ignoreCase", ignoreCase.ToString()),
                new LogField("invertMatch", invertMatch.ToString()),
                new LogField("visibleLines", totalVisibleLines.ToString()));

            try
            {
                LogSearchBuilder.BuildStagedFilteredReadersIncremental(workerSource, detected.Encoding, detected.DataOffset, workerManualOptions, visibleLines, update =>
                {
                    ThrowIfCancelledBeforePostingUpdate(update, cancellationToken);
                    lastMatchedLineCount = GetFinalMatchedLineCount(update.MatchedLineCounts);
                    lastProgressPercentage = update.ProgressPercentage;
                    PostSearchWorkerResult(new SearchWorkerResult
                    {
                        RequestId = requestId,
                        Query = query,
                        SearchLevelCount = workerOptions.Length,
                        UseRegex = useRegex,
                        IgnoreCase = ignoreCase,
                        InvertMatch = invertMatch,
                        Options = CopySearchOptions(workerOptions),
                        Success = true,
                        Readers = update.Readers,
                        PreloadedVisibleLines = visibleLines,
                        ProgressPercentage = update.ProgressPercentage,
                        MatchedLineCount = lastMatchedLineCount,
                        StageMatchedLineCounts = update.MatchedLineCounts,
                        ElapsedMilliseconds = update.ElapsedMilliseconds,
                        IsFinal = update.IsFinal,
                        IsAppendUpdate = false,
                        IsPaused = update.IsPaused,
                        ProcessedOffset = update.ProcessedOffset,
                        TargetFileSize = update.TargetFileSize
                    });
                }, cancellationToken, workerParserRule);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AppLog.Instance.Info(
                    "search.cancelled",
                    "cancelled",
                    new LogField("requestId", requestId.ToString()),
                    new LogField("query", query),
                    new LogField("queryLength", query.Length.ToString()),
                    new LogField("searchLevelCount", workerOptions.Length.ToString()),
                    new LogField("useRegex", useRegex.ToString()),
                    new LogField("ignoreCase", ignoreCase.ToString()),
                    new LogField("invertMatch", invertMatch.ToString()),
                    new LogField("durationMs", workerStopwatch.ElapsedMilliseconds.ToString()),
                    new LogField("matchedLineCount", lastMatchedLineCount.ToString()),
                    new LogField("progressPercentage", Math.Round(Math.Clamp(lastProgressPercentage, 0d, 100d)).ToString()));
            }
            catch (FilteredLineStaleException ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    IsStale = true,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            catch (Exception ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            finally
            {
                DisposeSearchCancellation(runtime, searchCancellation);
            }

            void PostSearchWorkerResult(SearchWorkerResult result)
            {
                result.RuntimeId = runtime.Id;
                GCHandle handle = GCHandle.Alloc(result);
                if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_SEARCH_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
                {
                    DisposeReaders(result.Readers);
                    handle.Free();
                }
            }
        });
    }

    private void DispatchChangedSearch(long requestId, IReadOnlyList<FilteredLogRecordSource> prefixReaders, int changedLevelIndex, SearchOptions[] options)
    {
        if (_closing || options.Length == 0 || changedLevelIndex <= 0 || changedLevelIndex >= options.Length)
        {
            return;
        }

        FilteredLogRecordSource[] readerSnapshots = new FilteredLogRecordSource[prefixReaders.Count];
        for (int i = 0; i < prefixReaders.Count; i++)
        {
            readerSnapshots[i] = (FilteredLogRecordSource)prefixReaders[i].CloneForWorker();
        }

        int[] visibleLines = GetActiveSearchVisibleLineCounts();
        IntPtr hwnd = _hwnd;
        SearchOptions[] workerOptions = CopySearchOptions(options);
        string query = FormatSearchQuerySummary(workerOptions);
        bool useRegex = AnySearchOptionUsesRegex(workerOptions);
        bool ignoreCase = AnySearchOptionIgnoresCase(workerOptions);
        bool invertMatch = AnySearchOptionInvertsMatch(workerOptions);
        DisplayParserRule? workerParserRule = GetEffectiveSearchParserRule();
        SearchOptions[] workerManualOptions = GetManualSearchOptions(workerOptions, workerParserRule);
        SearchBranchRuntime runtime = _mainSearchRuntime;
        CancellationTokenSource searchCancellation = BeginSearchCancellation(runtime, requestId, changedLevelIndex);
        CancellationToken cancellationToken = searchCancellation.Token;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stopwatch workerStopwatch = Stopwatch.StartNew();
            long lastMatchedLineCount = 0;
            double lastProgressPercentage = 0d;
            int totalVisibleLines = 0;
            foreach (int visibleLineCount in visibleLines)
            {
                totalVisibleLines += visibleLineCount;
            }

            AppLog.Instance.Info(
                "search.changed.begin",
                "begin",
                new LogField("requestId", requestId.ToString()),
                new LogField("query", query),
                new LogField("queryLength", query.Length.ToString()),
                new LogField("searchLevelCount", workerOptions.Length.ToString()),
                new LogField("changedSearchLevel", (changedLevelIndex + 1).ToString()),
                new LogField("useRegex", useRegex.ToString()),
                new LogField("ignoreCase", ignoreCase.ToString()),
                new LogField("visibleLines", totalVisibleLines.ToString()));

            try
            {
                LogSearchBuilder.BuildChangedStagedFilteredReadersIncremental(readerSnapshots, changedLevelIndex, workerManualOptions, visibleLines, update =>
                {
                    ThrowIfCancelledBeforePostingUpdate(update, cancellationToken);
                    lastMatchedLineCount = GetFinalMatchedLineCount(update.MatchedLineCounts);
                    lastProgressPercentage = update.ProgressPercentage;
                    PostSearchWorkerResult(new SearchWorkerResult
                    {
                        RequestId = requestId,
                        Query = query,
                        SearchLevelCount = workerOptions.Length,
                        UseRegex = useRegex,
                        IgnoreCase = ignoreCase,
                        InvertMatch = invertMatch,
                        Options = CopySearchOptions(workerOptions),
                        Success = true,
                        Readers = update.Readers,
                        PreloadedVisibleLines = visibleLines,
                        ProgressPercentage = update.ProgressPercentage,
                        MatchedLineCount = lastMatchedLineCount,
                        StageMatchedLineCounts = update.MatchedLineCounts,
                        SearchStartLevel = changedLevelIndex,
                        ElapsedMilliseconds = update.ElapsedMilliseconds,
                        IsFinal = update.IsFinal,
                        IsAppendUpdate = false,
                        IsPaused = update.IsPaused,
                        ProcessedOffset = update.ProcessedOffset,
                        TargetFileSize = update.TargetFileSize
                    });
                }, cancellationToken, workerParserRule);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AppLog.Instance.Info(
                    "search.changed.cancelled",
                    "cancelled",
                    new LogField("requestId", requestId.ToString()),
                    new LogField("query", query),
                    new LogField("queryLength", query.Length.ToString()),
                    new LogField("searchLevelCount", workerOptions.Length.ToString()),
                    new LogField("changedSearchLevel", (changedLevelIndex + 1).ToString()),
                    new LogField("useRegex", useRegex.ToString()),
                    new LogField("ignoreCase", ignoreCase.ToString()),
                    new LogField("durationMs", workerStopwatch.ElapsedMilliseconds.ToString()),
                    new LogField("matchedLineCount", lastMatchedLineCount.ToString()),
                    new LogField("progressPercentage", Math.Round(Math.Clamp(lastProgressPercentage, 0d, 100d)).ToString()));
            }
            catch (FilteredLineStaleException ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    IsStale = true,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    SearchStartLevel = changedLevelIndex,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            catch (Exception ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    SearchStartLevel = changedLevelIndex,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            finally
            {
                foreach (FilteredLogRecordSource readerSnapshot in readerSnapshots)
                {
                    readerSnapshot.Dispose();
                }

                DisposeSearchCancellation(runtime, searchCancellation);
            }

            void PostSearchWorkerResult(SearchWorkerResult result)
            {
                result.RuntimeId = runtime.Id;
                GCHandle handle = GCHandle.Alloc(result);
                if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_SEARCH_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
                {
                    DisposeReaders(result.Readers);
                    handle.Free();
                }
            }
        });
    }

    private void QueueAppendSearchIfNeeded()
    {
        if (_closing || !HasActiveSearch)
        {
            _appendSearchPending = false;
            return;
        }

        if (!TryGetCurrentFileSize(out long currentFileSize))
        {
            return;
        }

        if (currentFileSize == 0)
        {
            HandleObservedZeroFileSize();
            return;
        }

        if (TryResumePausedSearch(currentFileSize))
        {
            return;
        }

        if (_waitingForPausedSearchRequestId != 0)
        {
            return;
        }

        bool wasObservedZeroSearchStale = !_searchStale && _searchErrorText == "Filter stale";
        if (wasObservedZeroSearchStale)
        {
            _mainPane?.ClearReaderObservedZero();
            _searchErrorText = string.Empty;
            _searchMatchedLineCount = ClearActiveSearchReadersObservedZero();
            InvalidateSearchBar();
        }

        FilteredLogRecordSource[]? currentReaders = GetActiveFilteredReaders();
        long knownSearchFileSize = currentReaders is { Length: > 0 }
            ? currentReaders[0].ConfirmedFileSize
            : ((_mainPane?.Reader as ProjectedViewport)?.ConfirmedFileSize ?? currentFileSize);
        if (currentFileSize < knownSearchFileSize)
        {
            MarkSearchStale(includeDetachedBranch: true);
            return;
        }

        if (_searchStale)
        {
            return;
        }

        if (_searchInProgress || _appendSearchInProgress)
        {
            _appendSearchPending = true;
            return;
        }

        if (currentReaders is null || currentReaders.Length == 0)
        {
            if (wasObservedZeroSearchStale)
            {
                DispatchFullSearchAfterObservedZeroRestore();
            }

            return;
        }

        SearchOptions[] options = GetActiveSearchOptions();
        if (!AreSearchOptionsValid(options))
        {
            return;
        }

        if (currentFileSize <= currentReaders[0].ConfirmedFileSize)
        {
            if (wasObservedZeroSearchStale)
            {
                _searchProgressPercentage = 100d;
                InvalidateSearchBar();
            }

            return;
        }

        DispatchAppendSearch(currentReaders, currentFileSize, options);
    }

    private void QueueSearchReloadAfterSameSizeChange()
    {
        if (_closing || !HasActiveSearch || _searchStale)
        {
            return;
        }

        if (!TryGetCurrentFileSize(out long currentFileSize))
        {
            return;
        }

        if (_waitingForPausedSearchRequestId != 0)
        {
            return;
        }

        FilteredLogRecordSource[]? currentReaders = GetActiveFilteredReaders();
        if (currentReaders is null || currentReaders.Length == 0)
        {
            return;
        }

        if (currentFileSize != currentReaders[0].FileSize)
        {
            return;
        }

        for (int i = 0; i < _activeSearchLevelCount && i < _searchLevels.Count; i++)
        {
            if (_searchLevels[i].ResultsPane?.Reader is ProjectedViewport { Source: FilteredLogRecordSource })
            {
                _searchLevels[i].ResultsPane!.QueueReloadAfterFileChange();
            }
        }
    }

    private bool TryGetCurrentFileSize(out long currentFileSize)
    {
        try
        {
            currentFileSize = _contentSource.Length;
            RememberObservedContentFileSize(currentFileSize);
            return true;
        }
        catch (IOException)
        {
            currentFileSize = 0;
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            currentFileSize = 0;
            return false;
        }
    }

    private void RememberObservedContentFileSize(long fileSize)
    {
        ContentFileSizeState previous = _contentFileSize;
        _contentFileSize = previous.Observe(fileSize);
        if (!previous.IsObservedKnown ||
            previous.ObservedSize != _contentFileSize.ObservedSize)
        {
            InvalidateSearchBar();
            foreach (SearchBranchState branch in _detachedSearchBranches)
            {
                branch.Window?.InvalidateFooter();
            }
        }
    }

    private long GetKnownContentFileSize(long dataOffset)
    {
        long fileSize = _contentFileSize.ConfirmedSize;
        if (_mainPane?.Reader is ProjectedViewport mainReader)
        {
            fileSize = Math.Max(fileSize, mainReader.ConfirmedFileSize);
        }

        FilteredLogRecordSource[]? currentReaders = GetActiveFilteredReaders();
        if (currentReaders is { Length: > 0 })
        {
            fileSize = Math.Max(fileSize, currentReaders[0].ConfirmedFileSize);
        }

        return Math.Max(dataOffset, fileSize);
    }

    private static bool AreSearchOptionsValid(IReadOnlyList<SearchOptions> options)
    {
        foreach (SearchOptions option in options)
        {
            try
            {
                LogSearchBuilder.ValidateOptions(option);
            }
            catch (ArgumentException) when (option.UseRegex)
            {
                return false;
            }
        }

        return true;
    }

    private void DispatchAppendSearch(FilteredLogRecordSource[] currentReaders, long newFileSize, SearchOptions[] options)
    {
        long requestId = _latestSearchRequestId;
        int[] visibleLines = GetActiveSearchVisibleLineCounts();
        FilteredLogRecordSource[] readerSnapshots = new FilteredLogRecordSource[currentReaders.Length];
        for (int i = 0; i < currentReaders.Length; i++)
        {
            readerSnapshots[i] = (FilteredLogRecordSource)currentReaders[i].CloneForWorker();
        }

        long initialMatchedLineCount = readerSnapshots.Length == 0 ? 0 : readerSnapshots[^1].MatchedLineCount;
        IntPtr hwnd = _hwnd;
        SearchOptions[] workerOptions = CopySearchOptions(options);
        string query = FormatSearchQuerySummary(workerOptions);
        bool useRegex = AnySearchOptionUsesRegex(workerOptions);
        bool ignoreCase = AnySearchOptionIgnoresCase(workerOptions);
        bool invertMatch = AnySearchOptionInvertsMatch(workerOptions);
        DisplayParserRule? workerParserRule = GetEffectiveSearchParserRule();
        SearchOptions[] workerManualOptions = GetManualSearchOptions(workerOptions, workerParserRule);
        SearchBranchRuntime runtime = _mainSearchRuntime;
        CancellationTokenSource searchCancellation = BeginSearchCancellation(runtime, requestId, searchStartLevel: 0);
        CancellationToken cancellationToken = searchCancellation.Token;
        _appendSearchPending = false;
        _appendSearchInProgress = true;
        _searchInProgress = true;
        _searchDisplayActive = true;
        _searchErrorText = string.Empty;
        InvalidateSearchBar();

        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stopwatch workerStopwatch = Stopwatch.StartNew();
            long lastMatchedLineCount = initialMatchedLineCount;
            double lastProgressPercentage = 0d;
            AppLog.Instance.Info(
                "search.append.begin",
                "begin",
                new LogField("requestId", requestId.ToString()),
                new LogField("query", query),
                new LogField("queryLength", query.Length.ToString()),
                new LogField("searchLevelCount", workerOptions.Length.ToString()),
                new LogField("useRegex", useRegex.ToString()),
                new LogField("ignoreCase", ignoreCase.ToString()),
                new LogField("invertMatch", invertMatch.ToString()),
                new LogField("oldFileSize", readerSnapshots[0].ConfirmedFileSize.ToString()),
                new LogField("newFileSize", newFileSize.ToString()));

            try
            {
                LogSearchBuilder.BuildAppendedStagedFilteredReadersIncremental(readerSnapshots, workerManualOptions, newFileSize, visibleLines, update =>
                {
                    ThrowIfCancelledBeforePostingUpdate(update, cancellationToken);
                    lastMatchedLineCount = GetFinalMatchedLineCount(update.MatchedLineCounts);
                    lastProgressPercentage = update.ProgressPercentage;
                    PostSearchWorkerResult(new SearchWorkerResult
                    {
                        RequestId = requestId,
                        Query = query,
                        SearchLevelCount = workerOptions.Length,
                        UseRegex = useRegex,
                        IgnoreCase = ignoreCase,
                        InvertMatch = invertMatch,
                        Options = CopySearchOptions(workerOptions),
                        Success = true,
                        Readers = update.Readers,
                        PreloadedVisibleLines = visibleLines,
                        ProgressPercentage = update.ProgressPercentage,
                        MatchedLineCount = lastMatchedLineCount,
                        StageMatchedLineCounts = update.MatchedLineCounts,
                        ElapsedMilliseconds = update.ElapsedMilliseconds,
                        IsFinal = update.IsFinal,
                        IsAppendUpdate = true,
                        IsPaused = update.IsPaused,
                        ProcessedOffset = update.ProcessedOffset,
                        TargetFileSize = update.TargetFileSize
                    });
                }, cancellationToken, workerParserRule);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AppLog.Instance.Info(
                    "search.append.cancelled",
                    "cancelled",
                    new LogField("requestId", requestId.ToString()),
                    new LogField("query", query),
                    new LogField("queryLength", query.Length.ToString()),
                    new LogField("searchLevelCount", workerOptions.Length.ToString()),
                    new LogField("useRegex", useRegex.ToString()),
                    new LogField("ignoreCase", ignoreCase.ToString()),
                    new LogField("invertMatch", invertMatch.ToString()),
                    new LogField("durationMs", workerStopwatch.ElapsedMilliseconds.ToString()),
                    new LogField("matchedLineCount", lastMatchedLineCount.ToString()),
                    new LogField("progressPercentage", Math.Round(Math.Clamp(lastProgressPercentage, 0d, 100d)).ToString()));
            }
            catch (FilteredLineStaleException ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    IsStale = true,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = true
                });
            }
            catch (Exception ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = true
                });
            }
            finally
            {
                foreach (FilteredLogRecordSource readerSnapshot in readerSnapshots)
                {
                    readerSnapshot.Dispose();
                }

                DisposeSearchCancellation(runtime, searchCancellation);
            }

            void PostSearchWorkerResult(SearchWorkerResult result)
            {
                result.RuntimeId = runtime.Id;
                GCHandle handle = GCHandle.Alloc(result);
                if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_SEARCH_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
                {
                    DisposeReaders(result.Readers);
                    handle.Free();
                }
            }
        });
    }

    private void DispatchResumeSearch(FilteredLogRecordSource[] pausedReaders, long newFileSize, long processedOffset, SearchOptions[] options)
    {
        long requestId = _latestSearchRequestId = ++_nextSearchRequestId;
        int[] visibleLines = GetActiveSearchVisibleLineCounts();
        FilteredLogRecordSource[] readerSnapshots = new FilteredLogRecordSource[pausedReaders.Length];
        for (int i = 0; i < pausedReaders.Length; i++)
        {
            readerSnapshots[i] = (FilteredLogRecordSource)pausedReaders[i].CloneForWorker();
        }

        long initialMatchedLineCount = readerSnapshots.Length == 0 ? 0 : readerSnapshots[^1].MatchedLineCount;
        IntPtr hwnd = _hwnd;
        SearchOptions[] workerOptions = CopySearchOptions(options);
        string query = FormatSearchQuerySummary(workerOptions);
        bool useRegex = AnySearchOptionUsesRegex(workerOptions);
        bool ignoreCase = AnySearchOptionIgnoresCase(workerOptions);
        bool invertMatch = AnySearchOptionInvertsMatch(workerOptions);
        DisplayParserRule? workerParserRule = GetEffectiveSearchParserRule();
        SearchOptions[] workerManualOptions = GetManualSearchOptions(workerOptions, workerParserRule);
        SearchBranchRuntime runtime = _mainSearchRuntime;
        CancellationTokenSource searchCancellation = BeginSearchCancellation(runtime, requestId, searchStartLevel: 0);
        CancellationToken cancellationToken = searchCancellation.Token;
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        _searchInProgress = true;
        _searchDisplayActive = true;
        _searchErrorText = string.Empty;
        InvalidateSearchBar();

        ThreadPool.QueueUserWorkItem(_ =>
        {
            Stopwatch workerStopwatch = Stopwatch.StartNew();
            long lastMatchedLineCount = initialMatchedLineCount;
            double lastProgressPercentage = runtime.ProgressPercentage;
            AppLog.Instance.Info(
                "search.resume.begin",
                "begin",
                new LogField("requestId", requestId.ToString()),
                new LogField("query", query),
                new LogField("queryLength", query.Length.ToString()),
                new LogField("searchLevelCount", workerOptions.Length.ToString()),
                new LogField("useRegex", useRegex.ToString()),
                new LogField("ignoreCase", ignoreCase.ToString()),
                new LogField("invertMatch", invertMatch.ToString()),
                new LogField("processedOffset", processedOffset.ToString()),
                new LogField("newFileSize", newFileSize.ToString()));

            try
            {
                LogSearchBuilder.ResumeStagedFilteredReadersIncremental(readerSnapshots, workerManualOptions, processedOffset, newFileSize, visibleLines, update =>
                {
                    ThrowIfCancelledBeforePostingUpdate(update, cancellationToken);
                    lastMatchedLineCount = GetFinalMatchedLineCount(update.MatchedLineCounts);
                    lastProgressPercentage = update.ProgressPercentage;
                    PostSearchWorkerResult(new SearchWorkerResult
                    {
                        RequestId = requestId,
                        Query = query,
                        SearchLevelCount = workerOptions.Length,
                        UseRegex = useRegex,
                        IgnoreCase = ignoreCase,
                        InvertMatch = invertMatch,
                        Options = CopySearchOptions(workerOptions),
                        Success = true,
                        Readers = update.Readers,
                        PreloadedVisibleLines = visibleLines,
                        ProgressPercentage = update.ProgressPercentage,
                        MatchedLineCount = lastMatchedLineCount,
                        StageMatchedLineCounts = update.MatchedLineCounts,
                        ElapsedMilliseconds = update.ElapsedMilliseconds,
                        IsFinal = update.IsFinal,
                        IsAppendUpdate = false,
                        IsPaused = update.IsPaused,
                        ProcessedOffset = update.ProcessedOffset,
                        TargetFileSize = update.TargetFileSize
                    });
                }, cancellationToken, workerParserRule);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                AppLog.Instance.Info(
                    "search.resume.cancelled",
                    "cancelled",
                    new LogField("requestId", requestId.ToString()),
                    new LogField("query", query),
                    new LogField("queryLength", query.Length.ToString()),
                    new LogField("searchLevelCount", workerOptions.Length.ToString()),
                    new LogField("useRegex", useRegex.ToString()),
                    new LogField("ignoreCase", ignoreCase.ToString()),
                    new LogField("invertMatch", invertMatch.ToString()),
                    new LogField("durationMs", workerStopwatch.ElapsedMilliseconds.ToString()),
                    new LogField("matchedLineCount", lastMatchedLineCount.ToString()),
                    new LogField("progressPercentage", Math.Round(Math.Clamp(lastProgressPercentage, 0d, 100d)).ToString()));
            }
            catch (FilteredLineStaleException ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    IsStale = true,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            catch (Exception ex)
            {
                PostSearchWorkerResult(new SearchWorkerResult
                {
                    RequestId = requestId,
                    Query = query,
                    SearchLevelCount = workerOptions.Length,
                    UseRegex = useRegex,
                    IgnoreCase = ignoreCase,
                    InvertMatch = invertMatch,
                    Options = CopySearchOptions(workerOptions),
                    Success = false,
                    Message = ex.Message,
                    ProgressPercentage = runtime.ProgressPercentage,
                    MatchedLineCount = runtime.MatchedLineCount,
                    ElapsedMilliseconds = workerStopwatch.ElapsedMilliseconds,
                    IsFinal = true,
                    IsAppendUpdate = false
                });
            }
            finally
            {
                foreach (FilteredLogRecordSource readerSnapshot in readerSnapshots)
                {
                    readerSnapshot.Dispose();
                }

                DisposeSearchCancellation(runtime, searchCancellation);
            }

            void PostSearchWorkerResult(SearchWorkerResult result)
            {
                result.RuntimeId = runtime.Id;
                GCHandle handle = GCHandle.Alloc(result);
                if (!NativeMethods.PostMessageW(hwnd, NativeMethods.WM_APP_SEARCH_COMPLETE, IntPtr.Zero, GCHandle.ToIntPtr(handle)))
                {
                    DisposeReaders(result.Readers);
                    handle.Free();
                }
            }
        });
    }

    private void MarkSearchStale(bool includeDetachedBranch = false)
    {
        _latestSearchRequestId = ++_nextSearchRequestId;
        CancelActiveSearch();
        ClearPausedSearchCheckpoint();
        ClearPendingLowerSearchChange();
        _appendSearchPending = false;
        _appendSearchInProgress = false;
        _searchInProgress = false;
        _searchStale = true;
        _searchDisplayActive = true;
        _searchProgressPercentage = 0d;
        _searchMatchedLineCount = 0;
        _searchErrorText = "Filter stale";
        SetActiveSearchResultStatus(string.Empty);
        if (includeDetachedBranch)
        {
            ForEachDetachedSearchBranch(_ => MarkDetachedSearchStale());
        }
        UpdateLayout();
    }

    private void MarkDetachedSearchStale()
    {
        if (_detachedSearchRuntime is not SearchBranchRuntime runtime)
        {
            return;
        }

        runtime.LatestRequestId = ++_nextSearchRequestId;
        CancelSearch(runtime);
        runtime.PausedCheckpoint = null;
        runtime.WaitingForPausedRequestId = 0;
        runtime.PendingLowerChange = null;
        runtime.RestartAfterPrefixCompletes = false;
        runtime.FollowTailOnNextUpdate = false;
        runtime.AppendPending = false;
        runtime.AppendInProgress = false;
        runtime.InProgress = false;
        runtime.Stale = true;
        runtime.DisplayActive = true;
        runtime.ProgressPercentage = 0d;
        runtime.MatchedLineCount = 0;
        runtime.ErrorText = "Filter stale";
        SetDetachedSearchResultStatusFromLevel(
            GetEffectivePrefixCount(RequireDetachedSearchBranch()),
            string.Empty,
            disposeReader: false,
            preserveColumnWidths: true);
        _detachedFilterWindow?.InvalidateFooter();
    }

    private void MarkDescendantBranchesStale(SearchBranchState parent)
    {
        foreach (SearchBranchState child in GetDirectChildBranchSnapshot(parent))
        {
            WithDetachedSearchBranch(child, MarkDetachedSearchStale);
            MarkDescendantBranchesStale(child);
        }
    }

    private void MarkDependentChildBranchesStale(
        SearchBranchState parent,
        int changedEffectiveIndex)
    {
        int parentPrefixCount = GetEffectivePrefixCount(parent);
        foreach (SearchBranchState child in GetDirectChildBranchSnapshot(parent))
        {
            int requiredParentLevel = parentPrefixCount +
                Math.Min(child.ParentPrefixCount, parent.ActiveLevelCount);
            if (changedEffectiveIndex >= requiredParentLevel)
            {
                continue;
            }

            WithDetachedSearchBranch(child, MarkDetachedSearchStale);
            MarkDescendantBranchesStale(child);
        }
    }

    private static bool IsFilteredLineStaleMessage(string? message)
    {
        return message is not null &&
            message.StartsWith("Filtered line ", StringComparison.Ordinal);
    }

    private void OnFilteredPaneStale(ViewportPaneWindow pane)
    {
        if (!TryFindSearchLevelByResultsPane(
                pane,
                out SearchBranchState? detachedBranch,
                out int sourceIndex) ||
            _closing)
        {
            return;
        }

        if (detachedBranch is not null)
        {
            WithDetachedSearchBranch(
                detachedBranch,
                () =>
                {
                    SearchBranchRuntime runtime = detachedBranch.Runtime;
                    CancelSearch(runtime);
                    runtime.InProgress = false;
                    runtime.Stale = true;
                    runtime.RestartAfterPrefixCompletes = false;
                    runtime.FollowTailOnNextUpdate = false;
                    runtime.DisplayActive = true;
                    runtime.ProgressPercentage = 0d;
                    runtime.MatchedLineCount = 0;
                    runtime.ErrorText = "Filter stale";
                    SetDetachedSearchResultStatusFromLevel(
                        GetEffectivePrefixCount(detachedBranch),
                        string.Empty,
                        disposeReader: false,
                        preserveColumnWidths: true);
                    detachedBranch.Window?.InvalidateFooter();
                    MarkDependentChildBranchesStale(
                        detachedBranch,
                        GetEffectivePrefixCount(detachedBranch) + sourceIndex);
                });
        }
        else
        {
            MarkSearchStale();
            MarkDependentChildBranchesStale(_rootSearchBranch, sourceIndex);
        }
    }

    private void OnFilteredRowActivated(ViewportPaneWindow pane, ViewportRowSelectionKey rowKey, long interactionOrder)
    {
        if (!TryFindSearchLevelByResultsPane(
                pane,
                out SearchBranchState? detachedBranch,
                out int sourceIndex) ||
            sourceIndex < 0 ||
            _closing ||
            _mainPane is null)
        {
            return;
        }

        _mainPane.SynchronizeToSourceOffset(rowKey.StartOffset, interactionOrder);
        if (detachedBranch is not null)
        {
            foreach (SearchLevelState prefixLevel in GetEffectivePrefixLevels(detachedBranch))
            {
                prefixLevel.ResultsPane?.SynchronizeToSearchResult(rowKey, interactionOrder);
            }

            int detachedUpperCount = Math.Min(sourceIndex, detachedBranch.ActiveLevelCount);
            for (int i = 0; i < detachedUpperCount; i++)
            {
                detachedBranch.Levels[i].ResultsPane?.SynchronizeToSearchResult(rowKey, interactionOrder);
            }
        }
        else
        {
            int upperLevelCount = Math.Min(sourceIndex, GetActiveSearchResultCount());
            for (int i = 0; i < upperLevelCount; i++)
            {
                _searchLevels[i].ResultsPane?.SynchronizeToSearchResult(rowKey, interactionOrder);
            }
        }
    }

    private static CancellationTokenSource BeginSearchCancellation(
        SearchBranchRuntime runtime,
        long requestId,
        int searchStartLevel)
    {
        var nextCancellation = new CancellationTokenSource();
        CancellationTokenSource? previousCancellation;
        lock (runtime.CancellationSync)
        {
            previousCancellation = runtime.ActiveCancellation;
            runtime.ActiveCancellation = nextCancellation;
            runtime.ActiveWorkerRequestId = requestId;
            runtime.ActiveWorkerStartLevel = searchStartLevel;
        }

        try
        {
            previousCancellation?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        return nextCancellation;
    }

    private bool CancelActiveSearch()
        => CancelSearch(_mainSearchRuntime);

    private static bool CancelSearch(SearchBranchRuntime runtime)
    {
        CancellationTokenSource? cancellation;
        lock (runtime.CancellationSync)
        {
            cancellation = runtime.ActiveCancellation;
            runtime.ActiveCancellation = null;
            runtime.ActiveWorkerRequestId = 0;
            runtime.ActiveWorkerStartLevel = 0;
        }

        if (cancellation is null)
        {
            return false;
        }

        try
        {
            cancellation.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    private static void DisposeSearchCancellation(
        SearchBranchRuntime runtime,
        CancellationTokenSource cancellation)
    {
        lock (runtime.CancellationSync)
        {
            if (ReferenceEquals(runtime.ActiveCancellation, cancellation))
            {
                runtime.ActiveCancellation = null;
                runtime.ActiveWorkerRequestId = 0;
                runtime.ActiveWorkerStartLevel = 0;
            }
        }

        cancellation.Dispose();
    }

    private void OnSearchUpdate(IntPtr lParam)
    {
        GCHandle handle = GCHandle.FromIntPtr(lParam);
        var result = (SearchWorkerResult?)handle.Target;
        handle.Free();
        if (result is null)
        {
            return;
        }

        if (_closing)
        {
            DisposeReaders(result.Readers);
            return;
        }

        SearchBranchState? detachedBranch = FindDetachedSearchBranchByRuntime(result.RuntimeId);
        if (detachedBranch is not null)
        {
            WithDetachedSearchBranch(
                detachedBranch,
                () => OnDetachedSearchUpdate(detachedBranch.Runtime, result));
            return;
        }

        if (result.RuntimeId != _mainSearchRuntime.Id)
        {
            DisposeReaders(result.Readers);
            return;
        }

        if (result.RequestId != _latestSearchRequestId || !HasActiveSearch)
        {
            if (result.IsAppendUpdate)
            {
                _appendSearchInProgress = false;
            }

            if (result.IsFinal)
            {
                LogSearchDiscarded(result);
            }

            DisposeReaders(result.Readers);
            return;
        }

        if (_waitingForPausedSearchRequestId != 0)
        {
            if (result.IsPaused && _waitingForPausedSearchRequestId == result.RequestId)
            {
                StorePausedSearchCheckpoint(result);
                if (TryGetCurrentFileSize(out long restoredFileSize) && restoredFileSize > 0)
                {
                    TryResumePausedSearch(restoredFileSize);
                }

                return;
            }

            bool isWaitingRequest = _waitingForPausedSearchRequestId == result.RequestId;
            if (result.IsFinal)
            {
                LogSearchDiscarded(result);
                if (isWaitingRequest)
                {
                    _waitingForPausedSearchRequestId = 0;
                }
            }

            DisposeReaders(result.Readers);
            if (isWaitingRequest && result.IsFinal && TryGetCurrentFileSize(out long nonZeroFileSizeAfterFinal) && nonZeroFileSizeAfterFinal > 0)
            {
                QueueAppendSearchIfNeeded();
                QueueSearchReloadAfterSameSizeChange();
                UpdateLayout();
            }

            return;
        }

        if (!_searchStale && TryGetCurrentFileSize(out long currentFileSize) && currentFileSize == 0)
        {
            if (result.IsAppendUpdate)
            {
                _appendSearchInProgress = false;
            }

            if (result.IsFinal)
            {
                _searchInProgress = false;
            }

            DisposeReaders(result.Readers);
            HandleObservedZeroFileSize();
            return;
        }

        if (result.IsPaused)
        {
            DisposeReaders(result.Readers);
            return;
        }

        int applyEndLevel = GetSearchUpdateEndLevel(result);
        DisposeReadersFromLevel(result.Readers, applyEndLevel);
        _searchProgressPercentage = Math.Clamp(result.ProgressPercentage, 0d, 100d);
        _searchMatchedLineCount = GetSearchUpdateMatchedLineCount(result);
        _searchInProgress = !result.IsFinal;
        _searchDisplayActive = true;
        _searchErrorText = string.Empty;

        if (!result.Success)
        {
            if (result.IsAppendUpdate)
            {
                _appendSearchInProgress = false;
            }

            if (result.IsStale || IsFilteredLineStaleMessage(result.Message))
            {
                DisposeReaders(result.Readers);
                MarkSearchStale();
                MarkDependentChildBranchesStale(_rootSearchBranch, result.SearchStartLevel);
                return;
            }

            _searchInProgress = false;
            _searchDisplayActive = true;
            _searchErrorText = result.UseRegex ? "Regex error" : "Filter error";
            DisposeReaders(result.Readers);
            SetActiveSearchResultStatus(string.Empty, disposeReader: false, preserveColumnWidths: true);
            FailChildBranchesWaitingForPrefix(
                _rootSearchBranch,
                result.SearchStartLevel,
                _searchErrorText);
            InvalidateSearchBar();
            AppLog.Instance.Error(
                "search.failed",
                "failed",
                new LogField("requestId", result.RequestId.ToString()),
                new LogField("query", result.Query),
                new LogField("queryLength", result.Query.Length.ToString()),
                new LogField("searchLevelCount", result.SearchLevelCount.ToString()),
                new LogField("useRegex", result.UseRegex.ToString()),
                new LogField("ignoreCase", result.IgnoreCase.ToString()),
                new LogField("invertMatch", result.InvertMatch.ToString()),
                new LogField("durationMs", result.ElapsedMilliseconds.ToString()),
                new LogField("reason", result.Message ?? "unknown error"));
            return;
        }

        if (result.Readers is not null)
        {
            try
            {
                ApplySearchResultReaders(result, markObservedZero: false);
            }
            catch (FilteredLineStaleException)
            {
                DisposeReaders(result.Readers);
                MarkSearchStale();
                MarkDependentChildBranchesStale(_rootSearchBranch, result.SearchStartLevel);
                return;
            }
            catch
            {
                DisposeReaders(result.Readers);
                throw;
            }
        }

        if (result.IsFinal)
        {
            _searchInProgress = false;
            if (result.IsAppendUpdate)
            {
                _appendSearchInProgress = false;
            }

            _searchProgressPercentage = 100d;
            string eventName = result.IsAppendUpdate ? "search.append.complete" : "search.complete";
            AppLog.Instance.Info(
                eventName,
                "complete",
                new LogField("requestId", result.RequestId.ToString()),
                new LogField("query", result.Query),
                new LogField("queryLength", result.Query.Length.ToString()),
                new LogField("searchLevelCount", result.SearchLevelCount.ToString()),
                new LogField("useRegex", result.UseRegex.ToString()),
                new LogField("ignoreCase", result.IgnoreCase.ToString()),
                new LogField("invertMatch", result.InvertMatch.ToString()),
                new LogField("durationMs", result.ElapsedMilliseconds.ToString()),
                new LogField("matchedLineCount", result.MatchedLineCount.ToString()),
                new LogField("progressPercentage", Math.Round(_searchProgressPercentage).ToString()));

            RestartChildBranchesWaitingForPrefix(_rootSearchBranch);

            if (TryDispatchPendingLowerSearchChange(result))
            {
                UpdateLayout();
                return;
            }

            if (_appendSearchPending)
            {
                QueueAppendSearchIfNeeded();
            }

        }

        InvalidateSearchBar();
    }

    private void RestartChildBranchesWaitingForPrefix(SearchBranchState parent)
    {
        foreach (SearchBranchState child in GetDirectChildBranchSnapshot(parent))
        {
            bool restarted = false;
            WithDetachedSearchBranch(
                child,
                () =>
                {
                    if (child.Runtime.RestartAfterPrefixCompletes)
                    {
                        RestartDetachedSearchAfterInputChange(
                            0,
                            dispatchImmediately: true,
                            preserveFollowTail: true);
                        restarted = child.ActiveLevelCount > 0;
                    }
                });

            if (!restarted)
            {
                RestartChildBranchesWaitingForPrefix(child);
            }
        }
    }

    private void FailChildBranchesWaitingForPrefix(
        SearchBranchState parent,
        int failedStartLevel,
        string errorText)
    {
        foreach (SearchBranchState child in GetDirectChildBranchSnapshot(parent))
        {
            int requiredParentLevel = GetEffectivePrefixCount(parent) +
                Math.Min(child.ParentPrefixCount, parent.ActiveLevelCount);
            if (requiredParentLevel <= 0 ||
                failedStartLevel >= requiredParentLevel)
            {
                continue;
            }

            if (child.Runtime.RestartAfterPrefixCompletes)
            {
                child.Runtime.RestartAfterPrefixCompletes = false;
                child.Runtime.InProgress = false;
                child.Runtime.DisplayActive = true;
                child.Runtime.ProgressPercentage = 0d;
                child.Runtime.ErrorText = errorText;
                child.Window?.InvalidateFooter();
            }

            FailChildBranchesWaitingForPrefix(child, failedStartLevel, errorText);
        }
    }

    private void OnDetachedSearchUpdate(
        SearchBranchRuntime runtime,
        SearchWorkerResult result)
    {
        if (!ReferenceEquals(runtime, _detachedSearchRuntime) ||
            result.RequestId != runtime.LatestRequestId ||
            _detachedFilterWindow is null ||
            _detachedActiveSearchLevelCount == 0)
        {
            DisposeReaders(result.Readers);
            return;
        }

        if (!runtime.Stale && TryGetCurrentFileSize(out long currentFileSize) && currentFileSize == 0)
        {
            DisposeReaders(result.Readers);
            runtime.InProgress = !result.IsFinal;
            _detachedFilterWindow.InvalidateFooter();
            return;
        }

        if (result.IsPaused)
        {
            DisposeReaders(result.Readers);
            runtime.InProgress = false;
            runtime.PausedCheckpoint = CreateSearchCheckpoint(result);
            _detachedFilterWindow.InvalidateFooter();
            return;
        }

        runtime.ProgressPercentage = Math.Clamp(result.ProgressPercentage, 0d, 100d);
        runtime.MatchedLineCount = Math.Max(0, result.MatchedLineCount);
        runtime.InProgress = !result.IsFinal;
        runtime.DisplayActive = true;
        runtime.ErrorText = string.Empty;
        if (!result.Success)
        {
            runtime.InProgress = false;
            runtime.Stale = result.IsStale || IsFilteredLineStaleMessage(result.Message);
            runtime.FollowTailOnNextUpdate = false;
            runtime.ErrorText = runtime.Stale
                ? "Filter stale"
                : result.UseRegex ? "Regex error" : "Filter error";
            DisposeReaders(result.Readers);
            SetDetachedSearchResultStatusFromLevel(
                result.SearchStartLevel,
                string.Empty,
                disposeReader: false,
                preserveColumnWidths: true);
            if (runtime.Stale)
            {
                MarkDependentChildBranchesStale(
                    RequireDetachedSearchBranch(),
                    result.SearchStartLevel);
            }
            else
            {
                FailChildBranchesWaitingForPrefix(
                    RequireDetachedSearchBranch(),
                    result.SearchStartLevel,
                    runtime.ErrorText);
            }
            _detachedFilterWindow.InvalidateFooter();
            return;
        }

        if (result.Readers is not null)
        {
            try
            {
                ApplyDetachedSearchResultReaders(result);
            }
            catch (FilteredLineStaleException)
            {
                DisposeReaders(result.Readers);
                runtime.InProgress = false;
                runtime.Stale = true;
                runtime.FollowTailOnNextUpdate = false;
                runtime.ErrorText = "Filter stale";
                MarkDependentChildBranchesStale(
                    RequireDetachedSearchBranch(),
                    result.SearchStartLevel);
                _detachedFilterWindow.InvalidateFooter();
                return;
            }
            catch
            {
                DisposeReaders(result.Readers);
                throw;
            }
        }

        if (result.IsFinal)
        {
            runtime.InProgress = false;
            runtime.ProgressPercentage = 100d;
            runtime.RestartAfterPrefixCompletes = false;
            RestartChildBranchesWaitingForPrefix(RequireDetachedSearchBranch());
        }

        _detachedFilterWindow.InvalidateFooter();
    }

    private void ApplyDetachedSearchResultReaders(SearchWorkerResult result)
    {
        if (result.Readers is null)
        {
            return;
        }

        int prefixCount = GetEffectivePrefixCount(RequireDetachedSearchBranch());
        for (int effectiveIndex = 0; effectiveIndex < result.Readers.Length; effectiveIndex++)
        {
            FilteredLogRecordSource? nextSource = result.Readers[effectiveIndex];
            if (nextSource is null)
            {
                continue;
            }

            int localIndex = effectiveIndex - prefixCount;
            if (localIndex < 0 ||
                localIndex >= _detachedActiveSearchLevelCount ||
                localIndex >= _detachedSearchLevels.Count ||
                _detachedSearchLevels[localIndex].ResultsPane is not ViewportPaneWindow pane)
            {
                nextSource.Dispose();
                result.Readers[effectiveIndex] = null;
                continue;
            }

            long desiredTopRow = 0;
            bool shouldKeepAtEnd = false;
            if (pane.Reader is ProjectedViewport { Source: FilteredLogRecordSource currentReader })
            {
                desiredTopRow = currentReader.TopRecordOrdinal;
                shouldKeepAtEnd = result.IsAppendUpdate && currentReader.IsAtConfirmedEnd;
            }

            var nextReader = new FilteredProjectedViewport(nextSource);
            SavedViewportState? savedView = TakePendingSessionView(_detachedSearchLevels[localIndex], result);
            if (savedView is not null)
            {
                nextReader.ReadFromRowOrdinal(savedView.GetResultOrdinal(nextReader), pane.VisibleDataLineCount);
            }
            else if (shouldKeepAtEnd)
            {
                nextReader.ReadFromPercentage(100d, pane.VisibleDataLineCount);
            }
            else if (desiredTopRow == nextSource.TopRecordOrdinal &&
                (nextSource.CurrentRecords.Count > 0 || !nextSource.HasContent))
            {
                nextReader.UseCurrentSourceRecords(pane.VisibleDataLineCount);
            }
            else
            {
                nextReader.ReadFromRowOrdinal(desiredTopRow, pane.VisibleDataLineCount);
            }

            pane.SetReader(
                nextReader,
                savedView is null && result.PreloadedVisibleLines is not null && effectiveIndex < result.PreloadedVisibleLines.Length
                    ? result.PreloadedVisibleLines[effectiveIndex]
                    : pane.VisibleDataLineCount,
                preserveColumnWidths: true,
                preserveSelection: true);
            if (savedView is not null)
            {
                pane.RestoreSessionPresentation(savedView);
            }

            result.Readers[effectiveIndex] = null;
        }
    }

    private static void LogSearchDiscarded(SearchWorkerResult result)
    {
        AppLog.Instance.Info(
            "search.discarded",
            "discarded",
            new LogField("requestId", result.RequestId.ToString()),
            new LogField("query", result.Query),
            new LogField("queryLength", result.Query.Length.ToString()),
            new LogField("searchLevelCount", result.SearchLevelCount.ToString()),
            new LogField("useRegex", result.UseRegex.ToString()),
            new LogField("ignoreCase", result.IgnoreCase.ToString()),
            new LogField("invertMatch", result.InvertMatch.ToString()),
            new LogField("durationMs", result.ElapsedMilliseconds.ToString()),
            new LogField("matchedLineCount", result.MatchedLineCount.ToString()));
    }

    private void OnPaint()
    {
        NativeMethods.PAINTSTRUCT ps;
        IntPtr hdc = NativeMethods.BeginPaint(_hwnd, out ps);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        NativeMethods.FillRect(hdc, ref clientRect, AppTheme.SurfaceBrush);
        PaintSearchProgress(hdc);
        NativeMethods.EndPaint(_hwnd, ref ps);
    }

    private void OnMainPaneUsefulPaint(ViewportPaneWindow pane)
    {
        if (_firstRenderLogged || pane.Reader is null)
        {
            return;
        }

        _firstRenderLogged = true;
        AppLog.Instance.Info(
            "window.first_render.complete",
            "complete",
            new LogField("source", pane.Reader.SourceName),
            new LogField("encoding", pane.Reader.EncodingName),
            new LogField("dataOffset", pane.Reader.DataOffset.ToString()),
            new LogField("fileSize", pane.Reader.FileSize.ToString()),
            new LogField("topOffset", pane.Reader.TopOffset.ToString()),
            new LogField("visibleLines", pane.VisibleLineCount.ToString()),
            new LogField("viewportBytes", pane.Reader.ViewportBytes.ToString()));
    }

    private static IntPtr CreateContentFont(int weight, bool italic)
    {
        return NativeMethods.CreateFontW(
            -13,
            0,
            0,
            0,
            weight,
            italic ? 1u : 0u,
            0,
            0,
            NativeMethods.DEFAULT_CHARSET,
            NativeMethods.OUT_OUTLINE_PRECIS,
            NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeMethods.CLEARTYPE_QUALITY,
            NativeMethods.FF_MODERN,
            "Consolas");
    }

    private static IntPtr CreateSearchInputVisibilityFont()
    {
        return NativeMethods.CreateFontW(
            -16,
            0,
            0,
            0,
            NativeMethods.FW_NORMAL,
            0,
            0,
            0,
            NativeMethods.DEFAULT_CHARSET,
            NativeMethods.OUT_DEFAULT_PRECIS,
            NativeMethods.CLIP_DEFAULT_PRECIS,
            NativeMethods.CLEARTYPE_QUALITY,
            0,
            "Segoe MDL2 Assets");
    }

    private void MeasureFont()
    {
        IntPtr hdc = NativeMethods.GetDC(_hwnd);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        IntPtr oldFont = NativeMethods.SelectObject(hdc, _font);
        if (NativeMethods.GetTextMetricsW(hdc, out NativeMethods.TEXTMETRICW tm))
        {
            _lineHeight = tm.tmHeight + tm.tmExternalLeading;
            _charWidth = Math.Max(1, tm.tmAveCharWidth);
        }

        NativeMethods.SelectObject(hdc, oldFont);
        NativeMethods.ReleaseDC(_hwnd, hdc);
    }

    private int GetPreferredSearchAreaHeight(int clientHeight)
    {
        if (clientHeight <= 0)
        {
            return 0;
        }

        int visibleResultCount = GetVisibleActiveSearchResultIndices().Length;
        int fixedHeight = GetSearchFixedAreaHeight(visibleResultCount);
        if (visibleResultCount == 0)
        {
            return Math.Min(clientHeight, fixedHeight);
        }

        if (!IsMainPanelVisibleForResize())
        {
            return clientHeight;
        }

        int requestedHeight = (int)Math.Round(
            clientHeight * GetSearchAreaRatio(visibleResultCount));
        return ClampSearchAreaHeight(requestedHeight, clientHeight);
    }

    private double GetSearchAreaRatio(int activeSearchCount)
    {
        if (_activeSearchLevelCount > 0 && !IsSearchInputVisible(0))
        {
            return 1d;
        }

        double defaultRatio = GetDefaultSearchAreaRatio(activeSearchCount);
        double ratio = _customSearchAreaRatio ?? defaultRatio;
        return double.IsFinite(ratio)
            ? Math.Clamp(ratio, 0d, 1d)
            : defaultRatio;
    }

    private static double GetDefaultSearchAreaRatio(int activeSearchCount) =>
        activeSearchCount > 0 ? activeSearchCount / (activeSearchCount + 1d) : 0d;

    private int ClampSearchAreaHeight(int requestedHeight, int clientHeight)
    {
        if (clientHeight <= 0)
        {
            return 0;
        }

        return Math.Clamp(requestedHeight, 0, clientHeight);
    }

    private int GetSearchFixedAreaHeight(int visibleResultCount)
    {
        int mainLevelCount = GetMainSearchLevelCount();
        if (mainLevelCount == 0)
        {
            return (SearchVerticalPadding * 2) + SearchProgressGap + SearchProgressRowHeight;
        }

        return CalculateSearchFixedAreaHeight(mainLevelCount, visibleResultCount);
    }

    internal static int CalculateSearchFixedAreaHeight(
        int searchLevelCount,
        int visibleResultCount)
    {
        int levelCount = Math.Max(1, searchLevelCount);
        int activeCount = Math.Clamp(visibleResultCount, 0, levelCount);
        return (SearchVerticalPadding * 2) +
            (levelCount * SearchInputRowHeight) +
            (Math.Max(0, levelCount - 1) * SearchLevelVerticalGap) +
            (activeCount * SearchLevelVerticalGap) +
            SearchProgressGap +
            SearchProgressRowHeight;
    }

    private int GetAvailableSearchResultHeight(
        int searchAreaHeight,
        int visibleResultCount)
        => Math.Max(
            0,
            searchAreaHeight - GetSearchFixedAreaHeight(visibleResultCount));

    private double[] GetNormalizedSearchResultRatios(int activeSearchCount)
    {
        int activeCount = Math.Clamp(activeSearchCount, 0, _searchLevels.Count);
        double[] ratios = new double[activeCount];
        if (activeCount == 0)
        {
            return ratios;
        }

        double defaultRatio = 1d / activeCount;
        double total = 0d;
        for (int i = 0; i < ratios.Length; i++)
        {
            double ratio = _searchLevels[i].CustomResultRatio ?? defaultRatio;
            ratio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0d, 1d) : defaultRatio;
            ratios[i] = ratio;
            total += ratio;
        }

        if (total <= 0d)
        {
            Array.Fill(ratios, defaultRatio);
            return ratios;
        }

        for (int i = 0; i < ratios.Length; i++)
        {
            ratios[i] /= total;
        }

        return ratios;
    }

    private double[] GetNormalizedVisibleSearchResultRatios(
        IReadOnlyList<int> visibleIndices,
        bool detachedHost = false)
    {
        IReadOnlyList<SearchLevelState> levels = detachedHost ? _detachedSearchLevels : _searchLevels;
        int activeCount = detachedHost
            ? Math.Min(_detachedActiveSearchLevelCount, levels.Count)
            : GetActiveSearchResultCount();
        double[] ratios = new double[activeCount];
        if (visibleIndices.Count == 0)
        {
            return ratios;
        }

        double defaultRatio = 1d / visibleIndices.Count;
        double total = 0d;
        foreach (int index in visibleIndices)
        {
            double ratio = levels[index].CustomResultRatio ?? defaultRatio;
            ratio = double.IsFinite(ratio) ? Math.Clamp(ratio, 0d, 1d) : defaultRatio;
            ratios[index] = ratio;
            total += ratio;
        }

        if (total <= 0d)
        {
            foreach (int index in visibleIndices)
            {
                ratios[index] = defaultRatio;
            }

            return ratios;
        }

        foreach (int index in visibleIndices)
        {
            ratios[index] /= total;
        }

        return ratios;
    }

    private double[] GetVisiblePanelRatios(
        bool includesMainPanel,
        IReadOnlyList<int> visibleSearchIndices,
        out int availableHeight,
        bool detachedHost = false)
    {
        int panelCount = visibleSearchIndices.Count + (includesMainPanel ? 1 : 0);
        double[] ratios = new double[panelCount];
        availableHeight = 0;
        int resultOffset = 0;
        if (includesMainPanel)
        {
            int mainHeight = GetRectHeight(_layout.ViewerRect);
            ratios[0] = mainHeight;
            availableHeight += mainHeight;
            resultOffset = 1;
        }

        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            int searchIndex = visibleSearchIndices[i];
            SearchLevelLayout[] layouts = detachedHost
                ? _detachedSearchLevelLayouts
                : _layout.SearchLevelLayouts;
            int height = searchIndex >= 0 && searchIndex < layouts.Length
                ? GetRectHeight(layouts[searchIndex].SearchResultsRect)
                : 0;
            ratios[resultOffset + i] = height;
            availableHeight += height;
        }

        if (availableHeight > 0)
        {
            for (int i = 0; i < ratios.Length; i++)
            {
                ratios[i] /= availableHeight;
            }
        }

        return ratios;
    }

    private void ApplyVisiblePanelRatios(
        IReadOnlyList<double> panelRatios,
        bool includesMainPanel,
        IReadOnlyList<int> visibleSearchIndices,
        bool detachedHost = false)
    {
        int panelCount = visibleSearchIndices.Count + (includesMainPanel ? 1 : 0);
        if (panelCount <= 0)
        {
            return;
        }

        double[] normalizedRatios = NormalizeRatios(panelRatios, panelCount);
        int resultOffset = includesMainPanel ? 1 : 0;
        if (!detachedHost)
        {
            NativeMethods.RECT clientRect = GetLayoutClientRect();
            int contentHeight = Math.Max(0, GetRectHeight(clientRect) - TopBarHeight);
            int fixedHeight = Math.Min(
                contentHeight,
                GetSearchFixedAreaHeight(visibleSearchIndices.Count));
            int flexibleHeight = Math.Max(0, contentHeight - fixedHeight);
            if (includesMainPanel)
            {
                double mainRatio = normalizedRatios[0];
                int requestedResultHeight = (int)Math.Round(flexibleHeight * Math.Max(0d, 1d - mainRatio));
                int searchAreaHeight = Math.Clamp(fixedHeight + requestedResultHeight, 0, contentHeight);
                _customSearchAreaRatio = contentHeight > 0
                    ? searchAreaHeight / (double)contentHeight
                    : GetDefaultSearchAreaRatio(GetActiveSearchResultCount());
            }
            else
            {
                _customSearchAreaRatio = 1d;
            }
        }

        double resultTotal = 0d;
        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            resultTotal += normalizedRatios[resultOffset + i];
        }

        double fallbackRatio = visibleSearchIndices.Count > 0 ? 1d / visibleSearchIndices.Count : 0d;
        IList<SearchLevelState> levels = detachedHost ? _detachedSearchLevels : _searchLevels;
        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            int searchIndex = visibleSearchIndices[i];
            if (searchIndex < 0 || searchIndex >= levels.Count)
            {
                continue;
            }

            levels[searchIndex].CustomResultRatio = resultTotal > 0d
                ? Math.Clamp(normalizedRatios[resultOffset + i] / resultTotal, 0d, 1d)
                : fallbackRatio;
        }
    }

    private int[] GetVisiblePanelMinimumHeights(
        bool includesMainPanel,
        IReadOnlyList<int> visibleSearchIndices,
        bool detachedHost = false)
    {
        int[] minimumHeights = new int[
            visibleSearchIndices.Count + (includesMainPanel ? 1 : 0)];
        int resultOffset = 0;
        if (includesMainPanel && _mainPane is not null)
        {
            minimumHeights[0] = _mainPane.MinimumHeightForOneDataLine;
            resultOffset = 1;
        }

        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            int searchIndex = visibleSearchIndices[i];
            IReadOnlyList<SearchLevelState> levels = detachedHost ? _detachedSearchLevels : _searchLevels;
            if (searchIndex < 0 || searchIndex >= levels.Count)
            {
                minimumHeights[resultOffset + i] = _lineHeight;
                continue;
            }

            ViewportPaneWindow? pane = levels[searchIndex].ResultsPane;
            minimumHeights[resultOffset + i] = pane?.MinimumHeightForOneDataLine ?? _lineHeight;
        }

        return minimumHeights;
    }

    private NativeMethods.RECT GetLayoutClientRect()
    {
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT clientRect);
        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices();
        bool includesMainPanel = IsMainPanelVisibleForResize();
        int[] minimumPanelHeights = GetVisiblePanelMinimumHeights(
            includesMainPanel,
            visibleSearchIndices);
        int minimumClientHeight = CalculateMinimumLayoutClientHeight(
            TopBarHeight,
            GetSearchFixedAreaHeight(visibleSearchIndices.Length),
            minimumPanelHeights);
        int layoutClientHeight = CalculateLayoutClientHeight(
            GetRectHeight(clientRect),
            minimumClientHeight);
        clientRect.bottom = clientRect.top + layoutClientHeight;
        return clientRect;
    }

    internal static int CalculateMinimumLayoutClientHeight(
        int topBarHeight,
        int fixedSearchHeight,
        IReadOnlyList<int> minimumPanelHeights)
    {
        long minimumClientHeight =
            Math.Max(0, topBarHeight) +
            Math.Max(0, fixedSearchHeight);
        for (int i = 0; i < minimumPanelHeights.Count; i++)
        {
            minimumClientHeight += Math.Max(0, minimumPanelHeights[i]);
        }

        return (int)Math.Min(int.MaxValue, minimumClientHeight);
    }

    internal static int CalculateLayoutClientHeight(
        int actualClientHeight,
        int minimumClientHeight) =>
        Math.Max(Math.Max(0, actualClientHeight), Math.Max(0, minimumClientHeight));

    private double[] GetVisiblePanelMinimumRatios(
        bool includesMainPanel,
        IReadOnlyList<int> visibleSearchIndices,
        int availableHeight,
        bool detachedHost = false)
    {
        int[] minimumHeights = GetVisiblePanelMinimumHeights(
            includesMainPanel,
            visibleSearchIndices,
            detachedHost);
        double[] minimumRatios = new double[minimumHeights.Length];
        if (availableHeight <= 0)
        {
            return minimumRatios;
        }

        for (int i = 0; i < minimumHeights.Length; i++)
        {
            minimumRatios[i] = Math.Max(0, minimumHeights[i]) / (double)availableHeight;
        }

        return minimumRatios;
    }

    private double[] GetConfiguredVisiblePanelRatios(
        bool includesMainPanel,
        IReadOnlyList<int> visibleSearchIndices,
        int contentHeight,
        int fixedHeight)
    {
        int panelCount = visibleSearchIndices.Count + (includesMainPanel ? 1 : 0);
        double[] panelRatios = new double[panelCount];
        int flexibleHeight = Math.Max(0, contentHeight - fixedHeight);
        if (panelCount == 0 || flexibleHeight <= 0)
        {
            return panelRatios;
        }

        int resultOffset = includesMainPanel ? 1 : 0;
        double resultTotalRatio = 1d;
        if (includesMainPanel)
        {
            int searchAreaHeight = GetPreferredSearchAreaHeight(contentHeight);
            int resultHeight = Math.Clamp(
                searchAreaHeight - fixedHeight,
                0,
                flexibleHeight);
            resultTotalRatio = resultHeight / (double)flexibleHeight;
            panelRatios[0] = 1d - resultTotalRatio;
        }

        double[] searchResultRatios = GetNormalizedVisibleSearchResultRatios(
            visibleSearchIndices);
        for (int i = 0; i < visibleSearchIndices.Count; i++)
        {
            int searchIndex = visibleSearchIndices[i];
            panelRatios[resultOffset + i] = searchIndex >= 0 && searchIndex < searchResultRatios.Length
                ? resultTotalRatio * searchResultRatios[searchIndex]
                : 0d;
        }

        return NormalizeRatios(panelRatios, panelCount);
    }

    private void ConstrainVisiblePanelRatiosToMinimums()
    {
        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices();
        bool includesMainPanel = IsMainPanelVisibleForResize();
        NativeMethods.RECT clientRect = GetLayoutClientRect();
        int contentHeight = Math.Max(0, GetRectHeight(clientRect) - TopBarHeight);
        int fixedHeight = Math.Min(
            contentHeight,
            GetSearchFixedAreaHeight(visibleSearchIndices.Length));
        int flexibleHeight = Math.Max(0, contentHeight - fixedHeight);
        int panelCount = visibleSearchIndices.Length + (includesMainPanel ? 1 : 0);
        if (panelCount == 0 || flexibleHeight <= 0)
        {
            return;
        }

        double[] configuredRatios = GetConfiguredVisiblePanelRatios(
            includesMainPanel,
            visibleSearchIndices,
            contentHeight,
            fixedHeight);
        double[] minimumRatios = GetVisiblePanelMinimumRatios(
            includesMainPanel,
            visibleSearchIndices,
            flexibleHeight);
        double[] constrainedRatios = ConstrainPanelRatiosToMinimums(
            configuredRatios,
            minimumRatios);
        ApplyVisiblePanelRatios(
            constrainedRatios,
            includesMainPanel,
            visibleSearchIndices);
    }

    internal static double[] ResizePanelRatiosAtDivider(
        IReadOnlyList<double> startRatios,
        int dividerIndex,
        double requestedDividerPosition,
        double minimumPanelRatio = 0d)
    {
        double[] minimumRatios = new double[startRatios.Count];
        double sanitizedMinimumRatio = double.IsFinite(minimumPanelRatio)
            ? Math.Max(0d, minimumPanelRatio)
            : 0d;
        Array.Fill(minimumRatios, sanitizedMinimumRatio);
        return ResizePanelRatiosAtDivider(
            startRatios,
            dividerIndex,
            requestedDividerPosition,
            minimumRatios);
    }

    internal static double[] ResizePanelRatiosAtDivider(
        IReadOnlyList<double> startRatios,
        int dividerIndex,
        double requestedDividerPosition,
        IReadOnlyList<double> minimumPanelRatios)
    {
        if (startRatios.Count == 0)
        {
            return Array.Empty<double>();
        }

        double[] normalizedRatios = NormalizeRatios(startRatios, startRatios.Count);
        if (dividerIndex < 0 || dividerIndex >= normalizedRatios.Length - 1)
        {
            return normalizedRatios;
        }

        double[] minimumRatios = NormalizeMinimumRatios(
            minimumPanelRatios,
            normalizedRatios.Length);
        double totalMinimumRatio = 0d;
        for (int i = 0; i < minimumRatios.Length; i++)
        {
            totalMinimumRatio += minimumRatios[i];
        }

        normalizedRatios = ConstrainPanelRatiosToMinimums(
            normalizedRatios,
            minimumRatios);

        double startLeftRatio = 0d;
        for (int i = 0; i <= dividerIndex; i++)
        {
            startLeftRatio += normalizedRatios[i];
        }

        double targetLeftRatio = double.IsFinite(requestedDividerPosition)
            ? Math.Clamp(requestedDividerPosition, 0d, 1d)
            : Math.Clamp(startLeftRatio, 0d, 1d);
        int leftCount = dividerIndex + 1;
        int rightCount = normalizedRatios.Length - leftCount;
        double minimumLeftRatio = 0d;
        for (int i = 0; i < leftCount; i++)
        {
            minimumLeftRatio += minimumRatios[i];
        }

        double minimumRightRatio = Math.Max(0d, totalMinimumRatio - minimumLeftRatio);
        targetLeftRatio = Math.Clamp(
            targetLeftRatio,
            minimumLeftRatio,
            1d - minimumRightRatio);
        double targetRightRatio = Math.Max(0d, 1d - targetLeftRatio);
        double[] resizedRatios = new double[normalizedRatios.Length];
        AllocatePanelRatios(
            normalizedRatios,
            minimumRatios,
            startIndex: 0,
            leftCount,
            targetLeftRatio,
            resizedRatios);
        AllocatePanelRatios(
            normalizedRatios,
            minimumRatios,
            startIndex: leftCount,
            rightCount,
            targetRightRatio,
            resizedRatios);

        return resizedRatios;
    }

    internal static double[] ConstrainPanelRatiosToMinimums(
        IReadOnlyList<double> panelRatios,
        IReadOnlyList<double> minimumPanelRatios)
    {
        if (panelRatios.Count == 0)
        {
            return Array.Empty<double>();
        }

        double[] normalizedRatios = NormalizeRatios(panelRatios, panelRatios.Count);
        double[] normalizedMinimumRatios = NormalizeMinimumRatios(
            minimumPanelRatios,
            normalizedRatios.Length);
        double[] constrainedRatios = new double[normalizedRatios.Length];
        AllocatePanelRatios(
            normalizedRatios,
            normalizedMinimumRatios,
            startIndex: 0,
            normalizedRatios.Length,
            targetTotalRatio: 1d,
            constrainedRatios);
        return constrainedRatios;
    }

    private static double[] NormalizeMinimumRatios(
        IReadOnlyList<double> minimumRatios,
        int count)
    {
        double[] normalizedMinimumRatios = SanitizeMinimumRatios(minimumRatios, count);
        double total = 0d;
        for (int i = 0; i < normalizedMinimumRatios.Length; i++)
        {
            total += normalizedMinimumRatios[i];
        }

        if (total > 1d)
        {
            for (int i = 0; i < normalizedMinimumRatios.Length; i++)
            {
                normalizedMinimumRatios[i] /= total;
            }
        }

        return normalizedMinimumRatios;
    }

    private static double[] SanitizeMinimumRatios(
        IReadOnlyList<double> minimumRatios,
        int count)
    {
        double[] sanitizedMinimumRatios = new double[count];
        for (int i = 0; i < count; i++)
        {
            sanitizedMinimumRatios[i] =
                i < minimumRatios.Count && double.IsFinite(minimumRatios[i])
                    ? Math.Max(0d, minimumRatios[i])
                    : 0d;
        }

        return sanitizedMinimumRatios;
    }

    private static void AllocatePanelRatios(
        IReadOnlyList<double> weights,
        IReadOnlyList<double> minimumRatios,
        int startIndex,
        int count,
        double targetTotalRatio,
        double[] destination)
    {
        if (count <= 0)
        {
            return;
        }

        bool[] fixedAtMinimum = new bool[count];
        int remainingCount = count;
        double minimumTotalRatio = 0d;
        double remainingWeight = 0d;
        for (int i = 0; i < count; i++)
        {
            minimumTotalRatio += minimumRatios[startIndex + i];
            remainingWeight += weights[startIndex + i];
        }

        double remainingTotalRatio = Math.Max(targetTotalRatio, minimumTotalRatio);

        while (remainingCount > 0)
        {
            if (remainingWeight <= 0d)
            {
                double remainingMinimumRatio = 0d;
                for (int i = 0; i < count; i++)
                {
                    if (!fixedAtMinimum[i])
                    {
                        remainingMinimumRatio += minimumRatios[startIndex + i];
                    }
                }

                double extraRatio = Math.Max(
                    0d,
                    remainingTotalRatio - remainingMinimumRatio) / remainingCount;
                for (int i = 0; i < count; i++)
                {
                    if (!fixedAtMinimum[i])
                    {
                        destination[startIndex + i] =
                            minimumRatios[startIndex + i] + extraRatio;
                    }
                }

                return;
            }

            double scale = remainingTotalRatio / remainingWeight;
            bool fixedAnyPanel = false;
            for (int i = 0; i < count; i++)
            {
                if (fixedAtMinimum[i])
                {
                    continue;
                }

                double weight = weights[startIndex + i];
                double minimumRatio = minimumRatios[startIndex + i];
                if ((weight * scale) >= minimumRatio)
                {
                    continue;
                }

                fixedAtMinimum[i] = true;
                destination[startIndex + i] = minimumRatio;
                remainingCount--;
                remainingTotalRatio = Math.Max(0d, remainingTotalRatio - minimumRatio);
                remainingWeight = Math.Max(0d, remainingWeight - weight);
                fixedAnyPanel = true;
            }

            if (fixedAnyPanel)
            {
                continue;
            }

            for (int i = 0; i < count; i++)
            {
                if (!fixedAtMinimum[i])
                {
                    destination[startIndex + i] = weights[startIndex + i] * scale;
                }
            }

            return;
        }
    }

    private int[] CalculateSearchResultHeights(
        int availableResultHeight,
        IReadOnlyList<int> visibleSearchIndices,
        bool detachedHost = false)
    {
        int activeCount = detachedHost
            ? Math.Min(_detachedActiveSearchLevelCount, _detachedSearchLevels.Count)
            : GetActiveSearchResultCount();
        int[] heights = new int[activeCount];
        if (activeCount == 0)
        {
            return heights;
        }

        double[] ratios = GetNormalizedVisibleSearchResultRatios(
            visibleSearchIndices,
            detachedHost);
        if (detachedHost && visibleSearchIndices.Count > 0)
        {
            double[] visibleRatios = new double[visibleSearchIndices.Count];
            for (int i = 0; i < visibleSearchIndices.Count; i++)
            {
                int searchIndex = visibleSearchIndices[i];
                visibleRatios[i] = searchIndex >= 0 && searchIndex < ratios.Length
                    ? ratios[searchIndex]
                    : 0d;
            }

            int[] minimumHeights = GetVisiblePanelMinimumHeights(
                includesMainPanel: false,
                visibleSearchIndices,
                detachedHost: true);
            int[] visibleHeights = CalculateConstrainedPanelHeights(
                availableResultHeight,
                visibleRatios,
                minimumHeights);
            for (int i = 0; i < visibleSearchIndices.Count; i++)
            {
                int searchIndex = visibleSearchIndices[i];
                if (searchIndex >= 0 && searchIndex < heights.Length)
                {
                    heights[searchIndex] = visibleHeights[i];
                }
            }

            return heights;
        }

        for (int i = 0; i < heights.Length; i++)
        {
            double ratio = i < ratios.Length ? ratios[i] : 0d;
            int desiredHeight = (int)Math.Round(Math.Max(0, availableResultHeight) * ratio);
            heights[i] = Math.Max(0, desiredHeight);
        }

        return heights;
    }

    internal static int[] CalculateConstrainedPanelHeights(
        int availableHeight,
        IReadOnlyList<double> panelRatios,
        IReadOnlyList<int> minimumHeights)
    {
        int count = Math.Max(panelRatios.Count, minimumHeights.Count);
        if (count == 0)
        {
            return Array.Empty<int>();
        }

        int[] sanitizedMinimums = new int[count];
        long minimumTotal = 0;
        for (int i = 0; i < count; i++)
        {
            int minimum = i < minimumHeights.Count ? Math.Max(0, minimumHeights[i]) : 0;
            sanitizedMinimums[i] = minimum;
            minimumTotal += minimum;
        }

        int totalHeight = Math.Max(
            Math.Max(0, availableHeight),
            (int)Math.Min(int.MaxValue, minimumTotal));
        double[] minimumRatios = new double[count];
        if (totalHeight > 0)
        {
            for (int i = 0; i < count; i++)
            {
                minimumRatios[i] = sanitizedMinimums[i] / (double)totalHeight;
            }
        }

        double[] constrainedRatios = ConstrainPanelRatiosToMinimums(
            panelRatios,
            minimumRatios);
        int[] heights = new int[count];
        double[] targets = new double[count];
        int allocated = 0;
        for (int i = 0; i < count; i++)
        {
            targets[i] = constrainedRatios[i] * totalHeight;
            heights[i] = Math.Max(sanitizedMinimums[i], (int)Math.Floor(targets[i]));
            allocated += heights[i];
        }

        while (allocated < totalHeight)
        {
            int bestIndex = 0;
            double bestDeficit = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                double deficit = targets[i] - heights[i];
                if (deficit > bestDeficit)
                {
                    bestDeficit = deficit;
                    bestIndex = i;
                }
            }

            heights[bestIndex]++;
            allocated++;
        }

        while (allocated > totalHeight)
        {
            int bestIndex = -1;
            double largestExcess = double.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                if (heights[i] <= sanitizedMinimums[i])
                {
                    continue;
                }

                double excess = heights[i] - targets[i];
                if (excess > largestExcess)
                {
                    largestExcess = excess;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
            {
                break;
            }

            heights[bestIndex]--;
            allocated--;
        }

        return heights;
    }

    internal NativeMethods.RECT LayoutDetachedFilterBranch(
        long branchId,
        NativeMethods.RECT clientRect)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        if (branch is null)
        {
            return default;
        }

        return WithDetachedSearchBranch(
            branch,
            () => LayoutDetachedFilterBranchCore(clientRect));
    }

    private NativeMethods.RECT LayoutDetachedFilterBranchCore(NativeMethods.RECT clientRect)
    {
        SearchBranchState branch = RequireDetachedSearchBranch();
        DetachedFilterWindow? window = _detachedFilterWindow;
        if (window is null ||
            window.Hwnd == IntPtr.Zero ||
            _detachedSearchLevels.Count == 0 ||
            NativeMethods.GetParent(_detachedSearchLevels[0].SearchEdit) != window.Hwnd)
        {
            return default;
        }

        int activeCount = Math.Min(_detachedActiveSearchLevelCount, _detachedSearchLevels.Count);
        List<int> visibleIndices = new();
        for (int i = 0; i < activeCount; i++)
        {
            if (IsSearchResultVisible(i, detachedHost: true))
            {
                visibleIndices.Add(i);
            }
        }

        int levelCount = _detachedSearchLevels.Count;
        int fixedHeight =
            (levelCount * SearchInputRowHeight) +
            (Math.Max(0, levelCount - 1) * SearchLevelVerticalGap) +
            (visibleIndices.Count * SearchLevelVerticalGap);
        int[] minimumPanelHeights = GetVisiblePanelMinimumHeights(
            includesMainPanel: false,
            visibleIndices,
            detachedHost: true);
        int minimumContentHeight = CalculateMinimumLayoutClientHeight(
            topBarHeight: 0,
            fixedHeight,
            minimumPanelHeights) + (SearchVerticalPadding * 2);
        DetachedFilterLayoutBounds hostLayout = DetachedFilterWindow.CalculateVirtualLayoutBounds(
            clientRect,
            minimumContentHeight);
        NativeMethods.RECT inner = InsetRect(
            hostLayout.ContentRect,
            SearchHorizontalPadding,
            SearchVerticalPadding);
        int availableResultHeight = Math.Max(0, GetRectHeight(inner) - fixedHeight);
        int[] resultHeights = CalculateSearchResultHeights(
            availableResultHeight,
            visibleIndices,
            detachedHost: true);
        SearchLevelLayout[] layouts = new SearchLevelLayout[_detachedSearchLevels.Count];
        int rowTop = inner.top;
        bool hasVisibleLevel = false;
        for (int i = 0; i < _detachedSearchLevels.Count; i++)
        {
            if (hasVisibleLevel)
            {
                rowTop += SearchLevelVerticalGap;
            }

            int inputBottom = Math.Min(inner.bottom, rowTop + SearchInputRowHeight);
            NativeMethods.RECT inputRow = new()
            {
                left = inner.left,
                top = rowTop,
                right = inner.right,
                bottom = inputBottom
            };
            NativeMethods.RECT visibilityRect = CreateZeroRect();
            NativeMethods.RECT detachRect = CreateZeroRect();
            int editLeft = inputRow.left;
            if (ShouldShowDetachedInputVisibilityButton(i, activeCount))
            {
                int width = Math.Min(SearchInputVisibilityButtonWidth, GetRectWidth(inputRow));
                visibilityRect = new NativeMethods.RECT
                {
                    left = inputRow.left,
                    top = inputRow.top,
                    right = inputRow.left + width,
                    bottom = inputRow.bottom
                };
                editLeft = Math.Min(inputRow.right, visibilityRect.right + SearchControlGap);
            }

            if (i < activeCount)
            {
                int detachWidth = Math.Min(
                    SearchDetachButtonWidth,
                    Math.Max(0, inputRow.right - editLeft));
                if (detachWidth > 0)
                {
                    detachRect = new NativeMethods.RECT
                    {
                        left = editLeft,
                        top = inputRow.top,
                        right = editLeft + detachWidth,
                        bottom = inputRow.bottom
                    };
                    editLeft = Math.Min(inputRow.right, detachRect.right + SearchControlGap);
                }
            }

            NativeMethods.RECT invertRect = new()
            {
                left = Math.Max(inputRow.left, inputRow.right - InvertMatchToggleWidth),
                top = inputRow.top,
                right = inputRow.right,
                bottom = inputRow.bottom
            };
            int ignoreRight = Math.Max(inputRow.left, invertRect.left - SearchToggleGap);
            NativeMethods.RECT ignoreRect = new()
            {
                left = Math.Max(inputRow.left, ignoreRight - IgnoreCaseToggleWidth),
                top = inputRow.top,
                right = ignoreRight,
                bottom = inputRow.bottom
            };
            int regexRight = Math.Max(inputRow.left, ignoreRect.left - SearchToggleGap);
            NativeMethods.RECT regexRect = new()
            {
                left = Math.Max(inputRow.left, regexRight - RegexToggleWidth),
                top = inputRow.top,
                right = regexRight,
                bottom = inputRow.bottom
            };
            int editRight = Math.Max(inputRow.left, regexRect.left - SearchToggleGap);
            NativeMethods.RECT moveUpRect = CreateZeroRect();
            int moveUpWidth = GetBranchMoveUpTargetIndex(branch, i) >= 0 &&
                Math.Max(0, editRight - editLeft) > SearchMoveUpButtonWidth + SearchControlGap
                    ? SearchMoveUpButtonWidth
                    : 0;
            if (moveUpWidth > 0)
            {
                moveUpRect = new NativeMethods.RECT
                {
                    left = editRight - moveUpWidth,
                    top = inputRow.top,
                    right = editRight,
                    bottom = inputRow.bottom
                };
                editRight = Math.Max(inputRow.left, moveUpRect.left - SearchControlGap);
            }

            NativeMethods.RECT editRect = new()
            {
                left = editLeft,
                top = inputRow.top,
                right = editRight,
                bottom = inputRow.bottom
            };
            NativeMethods.RECT resultRect = CreateZeroRect();
            int dividerY = -1;
            rowTop = inputBottom;
            if (i < activeCount && IsSearchResultVisible(i, detachedHost: true))
            {
                rowTop += SearchLevelVerticalGap;
                dividerY = rowTop;
                int height = i < resultHeights.Length ? resultHeights[i] : 0;
                int resultBottom = Math.Min(inner.bottom, rowTop + height);
                if (resultBottom > rowTop)
                {
                    resultRect = new NativeMethods.RECT
                    {
                        left = inner.left,
                        top = rowTop,
                        right = inner.right,
                        bottom = resultBottom
                    };
                }

                rowTop = resultBottom;
            }

            layouts[i] = new SearchLevelLayout(
                visibilityRect,
                detachRect,
                editRect,
                moveUpRect,
                regexRect,
                ignoreRect,
                invertRect,
                resultRect,
                dividerY);
            hasVisibleLevel = true;
        }

        _detachedSearchLevelLayouts = layouts;
        ApplyDetachedFilterLayout(layouts, clientRect);
        return hostLayout.FooterRect;
    }

    private void ApplyDetachedFilterLayout(
        IReadOnlyList<SearchLevelLayout> layouts,
        NativeMethods.RECT visibleClientRect)
    {
        for (int i = 0; i < _detachedSearchLevels.Count && i < layouts.Count; i++)
        {
            SearchLevelState level = _detachedSearchLevels[i];
            SearchLevelLayout layout = layouts[i];
            MoveSearchLevelControls(level, layout);
            bool searchControlsFit = !IsZeroRect(layout.SearchEditRect);
            ShowControlWithinBounds(
                level.InputVisibilityButton,
                layout.InputVisibilityButtonRect,
                visibleClientRect);
            ShowControlWithinBounds(
                level.DetachButton,
                layout.SearchDetachButtonRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.SearchEdit,
                layout.SearchEditRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.MoveUpButton,
                layout.SearchMoveUpButtonRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.RegexCheckbox,
                layout.SearchRegexToggleRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.IgnoreCaseCheckbox,
                layout.SearchIgnoreCaseToggleRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.InvertMatchCheckbox,
                layout.SearchInvertMatchToggleRect,
                visibleClientRect,
                searchControlsFit);
            level.ResultsPane?.SetBounds(
                layout.SearchResultsRect,
                i < _detachedActiveSearchLevelCount &&
                    RectIntersectsBounds(layout.SearchResultsRect, visibleClientRect));
        }
    }

    private static void MoveSearchLevelControls(SearchLevelState level, SearchLevelLayout layout)
    {
        MoveControl(level.InputVisibilityButton, layout.InputVisibilityButtonRect);
        MoveControl(level.DetachButton, layout.SearchDetachButtonRect);
        MoveControl(level.SearchEdit, layout.SearchEditRect);
        MoveControl(level.MoveUpButton, layout.SearchMoveUpButtonRect);
        MoveControl(level.RegexCheckbox, layout.SearchRegexToggleRect);
        MoveControl(level.IgnoreCaseCheckbox, layout.SearchIgnoreCaseToggleRect);
        MoveControl(level.InvertMatchCheckbox, layout.SearchInvertMatchToggleRect);
    }

    private static void MoveControl(IntPtr hwnd, NativeMethods.RECT rect)
    {
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                hwnd,
                rect.left,
                rect.top,
                GetRectWidth(rect),
                GetRectHeight(rect),
                false);
        }
    }

    private void UpdateLayout(LayoutRedrawMode redrawMode = LayoutRedrawMode.Deferred)
    {
        RecalculateLayoutWithMinimumPanelConstraints();
        ApplyLayout(redrawMode);
        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            branch.Window?.RequestLayout(redrawMode == LayoutRedrawMode.Immediate);
        }
    }

    private void RecalculateLayoutWithMinimumPanelConstraints()
    {
        double? configuredSearchAreaRatio = _customSearchAreaRatio;
        double?[] configuredResultRatios = new double?[_searchLevels.Count];
        for (int i = 0; i < _searchLevels.Count; i++)
        {
            configuredResultRatios[i] = _searchLevels[i].CustomResultRatio;
        }

        try
        {
            ConstrainVisiblePanelRatiosToMinimums();
            RecalculateLayout();
        }
        finally
        {
            _customSearchAreaRatio = configuredSearchAreaRatio;
            for (int i = 0; i < _searchLevels.Count && i < configuredResultRatios.Length; i++)
            {
                _searchLevels[i].CustomResultRatio = configuredResultRatios[i];
            }
        }
    }

    private void RecalculateLayout()
    {
        int[] visibleSearchIndices = GetVisibleActiveSearchResultIndices();
        NativeMethods.RECT clientRect = GetLayoutClientRect();
        int clientHeight = GetRectHeight(clientRect);
        int contentHeight = Math.Max(0, clientHeight - TopBarHeight);
        int searchAreaHeight = GetPreferredSearchAreaHeight(contentHeight);
        int availableResultHeight = GetAvailableSearchResultHeight(
            searchAreaHeight,
            visibleSearchIndices.Length);
        int[] searchResultHeights = CalculateSearchResultHeights(
            availableResultHeight,
            visibleSearchIndices);
        int topBarBottom = Math.Min(clientRect.bottom, clientRect.top + TopBarHeight);
        NativeMethods.RECT topBarRect = new()
        {
            left = clientRect.left,
            top = clientRect.top,
            right = clientRect.right,
            bottom = topBarBottom
        };
        ToolbarLayout toolbarLayout = CalculateToolbarLayout(topBarRect);
        int viewerBottom = Math.Max(topBarBottom, clientRect.bottom - searchAreaHeight);
        int searchAreaTop = viewerBottom;
        int searchAreaBottom = Math.Min(clientRect.bottom, searchAreaTop + searchAreaHeight);
        NativeMethods.RECT viewerRect = new()
        {
            left = clientRect.left,
            top = topBarBottom,
            right = clientRect.right,
            bottom = viewerBottom
        };
        NativeMethods.RECT searchAreaRect = new()
        {
            left = clientRect.left,
            top = searchAreaTop,
            right = clientRect.right,
            bottom = searchAreaBottom
        };

        NativeMethods.RECT searchAreaInner = InsetRect(
            searchAreaRect,
            SearchHorizontalPadding,
            SearchVerticalPadding);
        SearchLevelLayout[] searchLevelLayouts = new SearchLevelLayout[_searchLevels.Count];
        int mainSearchLevelCount = GetMainSearchLevelCount();
        int rowTop = searchAreaInner.top;
        bool hasVisibleLevel = false;
        for (int i = 0; i < searchLevelLayouts.Length; i++)
        {
            if (i >= mainSearchLevelCount)
            {
                searchLevelLayouts[i] = default;
                continue;
            }

            if (hasVisibleLevel)
            {
                rowTop += SearchLevelVerticalGap;
            }

            int inputBottom = Math.Min(searchAreaInner.bottom, rowTop + SearchInputRowHeight);
            NativeMethods.RECT inputRowRect = new()
            {
                left = searchAreaInner.left,
                top = rowTop,
                right = searchAreaInner.right,
                bottom = inputBottom
            };

            NativeMethods.RECT inputVisibilityRect = CreateZeroRect();
            NativeMethods.RECT detachRect = CreateZeroRect();
            int editLeft = inputRowRect.left;
            if (i < _activeSearchLevelCount)
            {
                int visibilityButtonWidth = Math.Min(
                    SearchInputVisibilityButtonWidth,
                    GetRectWidth(inputRowRect));
                inputVisibilityRect = new NativeMethods.RECT
                {
                    left = inputRowRect.left,
                    top = inputRowRect.top,
                    right = inputRowRect.left + visibilityButtonWidth,
                    bottom = inputRowRect.bottom
                };
                editLeft = Math.Min(
                    inputRowRect.right,
                    inputVisibilityRect.right + SearchControlGap);
            }

            bool canDetachLevel = i >= _parserFilterLevelCount &&
                i < _activeSearchLevelCount;
            if (canDetachLevel)
            {
                int detachButtonWidth = Math.Min(
                    SearchDetachButtonWidth,
                    Math.Max(0, inputRowRect.right - editLeft));
                if (detachButtonWidth > 0)
                {
                    detachRect = new NativeMethods.RECT
                    {
                        left = editLeft,
                        top = inputRowRect.top,
                        right = editLeft + detachButtonWidth,
                        bottom = inputRowRect.bottom
                    };
                    editLeft = Math.Min(inputRowRect.right, detachRect.right + SearchControlGap);
                }
            }

            NativeMethods.RECT invertMatchRect = new()
            {
                left = Math.Max(inputRowRect.left, inputRowRect.right - InvertMatchToggleWidth),
                top = inputRowRect.top,
                right = inputRowRect.right,
                bottom = inputRowRect.bottom
            };
            int ignoreCaseRight = Math.Max(inputRowRect.left, invertMatchRect.left - SearchToggleGap);
            NativeMethods.RECT ignoreCaseRect = new()
            {
                left = Math.Max(inputRowRect.left, ignoreCaseRight - IgnoreCaseToggleWidth),
                top = inputRowRect.top,
                right = ignoreCaseRight,
                bottom = inputRowRect.bottom
            };
            int regexRight = Math.Max(inputRowRect.left, ignoreCaseRect.left - SearchToggleGap);
            NativeMethods.RECT regexRect = new()
            {
                left = Math.Max(inputRowRect.left, regexRight - RegexToggleWidth),
                top = inputRowRect.top,
                right = regexRight,
                bottom = inputRowRect.bottom
            };
            int editRight = Math.Max(inputRowRect.left, regexRect.left - SearchToggleGap);
            NativeMethods.RECT moveUpRect = CreateZeroRect();
            int availableMoveUpWidth = Math.Max(0, editRight - editLeft);
            int moveUpButtonWidth = GetBranchMoveUpTargetIndex(_rootSearchBranch, i) >= 0 &&
                availableMoveUpWidth > SearchMoveUpButtonWidth + SearchControlGap
                    ? SearchMoveUpButtonWidth
                    : 0;
            if (moveUpButtonWidth > 0)
            {
                moveUpRect = new NativeMethods.RECT
                {
                    left = editRight - moveUpButtonWidth,
                    top = inputRowRect.top,
                    right = editRight,
                    bottom = inputRowRect.bottom
                };
                editRight = Math.Max(inputRowRect.left, moveUpRect.left - SearchControlGap);
            }

            NativeMethods.RECT editRect = new()
            {
                left = editLeft,
                top = inputRowRect.top,
                right = editRight,
                bottom = inputRowRect.bottom
            };

            NativeMethods.RECT resultRect = CreateZeroRect();
            int resultDividerY = -1;
            rowTop = inputBottom;
            if (i < _activeSearchLevelCount && IsSearchResultVisible(i))
            {
                rowTop += SearchLevelVerticalGap;
                resultDividerY = rowTop;
                int resultHeight = i < searchResultHeights.Length ? searchResultHeights[i] : 0;
                int resultBottom = Math.Min(searchAreaInner.bottom, rowTop + resultHeight);
                if (rowTop < resultBottom)
                {
                    resultRect = new NativeMethods.RECT
                    {
                        left = searchAreaInner.left,
                        top = rowTop,
                        right = searchAreaInner.right,
                        bottom = resultBottom
                    };
                }

                rowTop = resultBottom;
            }

            searchLevelLayouts[i] = new SearchLevelLayout(
                inputVisibilityRect,
                detachRect,
                editRect,
                moveUpRect,
                regexRect,
                ignoreCaseRect,
                invertMatchRect,
                resultRect,
                resultDividerY);
            hasVisibleLevel = true;
        }

        int progressTop = Math.Min(searchAreaInner.bottom, rowTop + SearchProgressGap);
        NativeMethods.RECT progressRect = progressTop < searchAreaInner.bottom
            ? new NativeMethods.RECT
            {
                left = searchAreaInner.left,
                top = progressTop,
                right = searchAreaInner.right,
                bottom = Math.Min(searchAreaInner.bottom, progressTop + SearchProgressRowHeight)
            }
            : CreateZeroRect();

        _layout = new WindowLayout(
            clientRect,
            topBarRect,
            toolbarLayout.OpenButtonRect,
            toolbarLayout.PasteButtonRect,
            toolbarLayout.ParserComboRect,
            toolbarLayout.HighlightingButtonRect,
            toolbarLayout.ThemeButtonRect,
            toolbarLayout.RegexReferenceButtonRect,
            toolbarLayout.GuideButtonRect,
            viewerRect,
            searchAreaRect,
            searchLevelLayouts,
            progressRect);
    }

    internal static ToolbarLayout CalculateToolbarLayout(NativeMethods.RECT topBarRect)
    {
        int controlTop = topBarRect.top + TopBarPadding;
        int controlBottom = Math.Min(topBarRect.bottom, controlTop + SearchInputRowHeight);
        int controlsRight = Math.Max(topBarRect.left + TopBarPadding, topBarRect.right - TopBarPadding);
        int controlCursor = topBarRect.left + TopBarPadding;
        int openButtonWidth = Math.Min(OpenButtonWidth, Math.Max(0, controlsRight - controlCursor));
        NativeMethods.RECT openButtonRect = new()
        {
            left = controlCursor,
            top = controlTop,
            right = controlCursor + openButtonWidth,
            bottom = controlBottom
        };
        if (openButtonWidth > 0)
        {
            controlCursor = openButtonRect.right + SearchToggleGap;
        }

        int pasteButtonWidth = Math.Min(PasteButtonWidth, Math.Max(0, controlsRight - controlCursor));
        NativeMethods.RECT pasteButtonRect = new()
        {
            left = controlCursor,
            top = controlTop,
            right = controlCursor + pasteButtonWidth,
            bottom = controlBottom
        };
        if (pasteButtonWidth > 0)
        {
            controlCursor = pasteButtonRect.right + SearchToggleGap;
        }

        int parserComboLeft = controlCursor;
        int availableControlsWidth = Math.Max(0, controlsRight - parserComboLeft);
        int guideWidth = Math.Min(ReferenceButtonWidth, availableControlsWidth);
        int remainingBeforeGuide = Math.Max(0, availableControlsWidth - guideWidth);
        int guideGap = guideWidth > 0 && remainingBeforeGuide > 0
            ? Math.Min(SearchToggleGap, remainingBeforeGuide)
            : 0;
        remainingBeforeGuide -= guideGap;
        int regexReferenceWidth = Math.Min(ReferenceButtonWidth, remainingBeforeGuide);
        int remainingBeforeRegexReference = Math.Max(0, remainingBeforeGuide - regexReferenceWidth);
        int regexReferenceGap = regexReferenceWidth > 0 && remainingBeforeRegexReference > 0
            ? Math.Min(SearchToggleGap, remainingBeforeRegexReference)
            : 0;
        remainingBeforeRegexReference -= regexReferenceGap;
        int themeWidth = Math.Min(ReferenceButtonWidth, remainingBeforeRegexReference);
        int remainingBeforeTheme = Math.Max(0, remainingBeforeRegexReference - themeWidth);
        int themeGap = themeWidth > 0 && remainingBeforeTheme > 0
            ? Math.Min(SearchToggleGap, remainingBeforeTheme)
            : 0;
        remainingBeforeTheme -= themeGap;
        int highlightingWidth = Math.Min(HighlightingButtonWidth, remainingBeforeTheme);
        int remainingBeforeHighlighting = Math.Max(0, remainingBeforeTheme - highlightingWidth);
        int highlightingGap = highlightingWidth > 0 && remainingBeforeHighlighting > 0
            ? Math.Min(SearchToggleGap, remainingBeforeHighlighting)
            : 0;
        int parserComboWidth = Math.Min(
            ParserComboWidth,
            Math.Max(0, remainingBeforeHighlighting - highlightingGap));
        NativeMethods.RECT parserComboRect = new()
        {
            left = parserComboLeft,
            top = controlTop,
            right = parserComboLeft + parserComboWidth,
            bottom = controlTop + 220
        };
        NativeMethods.RECT highlightingButtonRect = new()
        {
            left = parserComboRect.right + highlightingGap,
            top = controlTop,
            right = Math.Min(controlsRight, parserComboRect.right + highlightingGap + highlightingWidth),
            bottom = controlBottom
        };
        int guideLeft = Math.Max(parserComboLeft, controlsRight - guideWidth);
        NativeMethods.RECT guideButtonRect = new()
        {
            left = guideLeft,
            top = controlTop,
            right = controlsRight,
            bottom = controlBottom
        };
        int regexReferenceRight = Math.Max(parserComboLeft, guideButtonRect.left - guideGap);
        int regexReferenceLeft = Math.Max(parserComboLeft, regexReferenceRight - regexReferenceWidth);
        NativeMethods.RECT regexReferenceButtonRect = new()
        {
            left = regexReferenceLeft,
            top = controlTop,
            right = regexReferenceRight,
            bottom = controlBottom
        };
        int themeRight = Math.Max(parserComboLeft, regexReferenceButtonRect.left - regexReferenceGap);
        int themeLeft = Math.Max(parserComboLeft, themeRight - themeWidth);
        NativeMethods.RECT themeButtonRect = new()
        {
            left = themeLeft,
            top = controlTop,
            right = themeRight,
            bottom = controlBottom
        };

        return new ToolbarLayout(
            openButtonRect,
            pasteButtonRect,
            parserComboRect,
            highlightingButtonRect,
            themeButtonRect,
            regexReferenceButtonRect,
            guideButtonRect);
    }

    private void ApplyLayout(LayoutRedrawMode redrawMode)
    {
        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT visibleClientRect);

        if (_openButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _openButton,
                _layout.OpenButtonRect.left,
                _layout.OpenButtonRect.top,
                GetRectWidth(_layout.OpenButtonRect),
                GetRectHeight(_layout.OpenButtonRect),
                false);
            NativeMethods.ShowWindow(_openButton, GetRectWidth(_layout.OpenButtonRect) > 0 ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        if (_pasteButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _pasteButton,
                _layout.PasteButtonRect.left,
                _layout.PasteButtonRect.top,
                GetRectWidth(_layout.PasteButtonRect),
                GetRectHeight(_layout.PasteButtonRect),
                false);
            NativeMethods.ShowWindow(_pasteButton, GetRectWidth(_layout.PasteButtonRect) > 0 ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        if (_parserCombo != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _parserCombo,
                _layout.ParserComboRect.left,
                _layout.ParserComboRect.top,
                GetRectWidth(_layout.ParserComboRect),
                GetRectHeight(_layout.ParserComboRect),
                false);
            NativeMethods.ShowWindow(_parserCombo, GetRectWidth(_layout.ParserComboRect) > 0 ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        if (_highlightingButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _highlightingButton,
                _layout.HighlightingButtonRect.left,
                _layout.HighlightingButtonRect.top,
                GetRectWidth(_layout.HighlightingButtonRect),
                GetRectHeight(_layout.HighlightingButtonRect),
                false);
            NativeMethods.ShowWindow(_highlightingButton, GetRectWidth(_layout.HighlightingButtonRect) > 0 ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE);
        }

        if (_themeButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _themeButton,
                _layout.ThemeButtonRect.left,
                _layout.ThemeButtonRect.top,
                GetRectWidth(_layout.ThemeButtonRect),
                GetRectHeight(_layout.ThemeButtonRect),
                false);
            NativeMethods.ShowWindow(
                _themeButton,
                GetRectWidth(_layout.ThemeButtonRect) > 0
                    ? NativeMethods.SW_SHOW
                    : NativeMethods.SW_HIDE);
        }

        if (_regexReferenceButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _regexReferenceButton,
                _layout.RegexReferenceButtonRect.left,
                _layout.RegexReferenceButtonRect.top,
                GetRectWidth(_layout.RegexReferenceButtonRect),
                GetRectHeight(_layout.RegexReferenceButtonRect),
                false);
            NativeMethods.ShowWindow(
                _regexReferenceButton,
                GetRectWidth(_layout.RegexReferenceButtonRect) > 0
                    ? NativeMethods.SW_SHOW
                    : NativeMethods.SW_HIDE);
        }

        if (_guideButton != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(
                _guideButton,
                _layout.GuideButtonRect.left,
                _layout.GuideButtonRect.top,
                GetRectWidth(_layout.GuideButtonRect),
                GetRectHeight(_layout.GuideButtonRect),
                false);
            NativeMethods.ShowWindow(
                _guideButton,
                GetRectWidth(_layout.GuideButtonRect) > 0
                    ? NativeMethods.SW_SHOW
                    : NativeMethods.SW_HIDE);
        }

        _mainPane?.SetBounds(
            _layout.ViewerRect,
            IsMainPanelVisibleForResize() &&
                RectIntersectsBounds(_layout.ViewerRect, visibleClientRect));

        for (int i = 0; i < _searchLevels.Count && i < _layout.SearchLevelLayouts.Length; i++)
        {
            SearchLevelState level = _searchLevels[i];
            SearchLevelLayout levelLayout = _layout.SearchLevelLayouts[i];
            NativeMethods.MoveWindow(
                level.InputVisibilityButton,
                levelLayout.InputVisibilityButtonRect.left,
                levelLayout.InputVisibilityButtonRect.top,
                GetRectWidth(levelLayout.InputVisibilityButtonRect),
                GetRectHeight(levelLayout.InputVisibilityButtonRect),
                false);
            NativeMethods.MoveWindow(
                level.DetachButton,
                levelLayout.SearchDetachButtonRect.left,
                levelLayout.SearchDetachButtonRect.top,
                GetRectWidth(levelLayout.SearchDetachButtonRect),
                GetRectHeight(levelLayout.SearchDetachButtonRect),
                false);
            NativeMethods.MoveWindow(
                level.SearchEdit,
                levelLayout.SearchEditRect.left,
                levelLayout.SearchEditRect.top,
                GetRectWidth(levelLayout.SearchEditRect),
                GetRectHeight(levelLayout.SearchEditRect),
                false);
            NativeMethods.MoveWindow(
                level.MoveUpButton,
                levelLayout.SearchMoveUpButtonRect.left,
                levelLayout.SearchMoveUpButtonRect.top,
                GetRectWidth(levelLayout.SearchMoveUpButtonRect),
                GetRectHeight(levelLayout.SearchMoveUpButtonRect),
                false);
            NativeMethods.MoveWindow(
                level.RegexCheckbox,
                levelLayout.SearchRegexToggleRect.left,
                levelLayout.SearchRegexToggleRect.top,
                GetRectWidth(levelLayout.SearchRegexToggleRect),
                GetRectHeight(levelLayout.SearchRegexToggleRect),
                false);
            NativeMethods.MoveWindow(
                level.IgnoreCaseCheckbox,
                levelLayout.SearchIgnoreCaseToggleRect.left,
                levelLayout.SearchIgnoreCaseToggleRect.top,
                GetRectWidth(levelLayout.SearchIgnoreCaseToggleRect),
                GetRectHeight(levelLayout.SearchIgnoreCaseToggleRect),
                false);
            NativeMethods.MoveWindow(
                level.InvertMatchCheckbox,
                levelLayout.SearchInvertMatchToggleRect.left,
                levelLayout.SearchInvertMatchToggleRect.top,
                GetRectWidth(levelLayout.SearchInvertMatchToggleRect),
                GetRectHeight(levelLayout.SearchInvertMatchToggleRect),
                false);
            bool searchControlsFit = !IsZeroRect(levelLayout.SearchEditRect);
            ShowControlWithinBounds(
                level.InputVisibilityButton,
                levelLayout.InputVisibilityButtonRect,
                visibleClientRect);
            ShowControlWithinBounds(
                level.DetachButton,
                levelLayout.SearchDetachButtonRect,
                visibleClientRect);
            ShowControlWithinBounds(
                level.SearchEdit,
                levelLayout.SearchEditRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.MoveUpButton,
                levelLayout.SearchMoveUpButtonRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.RegexCheckbox,
                levelLayout.SearchRegexToggleRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.IgnoreCaseCheckbox,
                levelLayout.SearchIgnoreCaseToggleRect,
                visibleClientRect,
                searchControlsFit);
            ShowControlWithinBounds(
                level.InvertMatchCheckbox,
                levelLayout.SearchInvertMatchToggleRect,
                visibleClientRect,
                searchControlsFit);
            bool resultsVisible =
                i < _activeSearchLevelCount &&
                RectIntersectsBounds(levelLayout.SearchResultsRect, visibleClientRect);
            level.ResultsPane?.SetBounds(levelLayout.SearchResultsRect, resultsVisible);
        }

        RedrawHostAfterLayout(redrawMode);
    }

    private void ScheduleSearch()
    {
        if (!HasActiveSearch)
        {
            return;
        }

        RestartSearchAfterInputChange();
    }

    private void DisposeResources()
    {
        if (_resourcesDisposed)
        {
            return;
        }

        _resourcesDisposed = true;
        _coordinationStop.Cancel();
        _deferredRestoreResult?.Discard();
        _deferredRestoreResult = null;
        _pasteTransferCancellation.Cancel();
        NativeMethods.KillTimer(_hwnd, SearchDebounceTimerId);
        StopFileWatcher();
        CancelActiveSearch();
        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            NativeMethods.KillTimer(_hwnd, branch.DebounceTimerId);
            CancelSearch(branch.Runtime);
        }
        if (_searchPanelResize is not null)
        {
            _searchPanelResize = null;
            NativeMethods.ReleaseCapture();
        }

        _rowDetails?.Dispose();
        _mainPane?.Dispose();

        TextReferenceWindow? regexReferenceWindow = _regexReferenceWindow;
        _regexReferenceWindow = null;
        regexReferenceWindow?.Dispose();

        LogBladeGuideWindow? guideWindow = _guideWindow;
        _guideWindow = null;
        guideWindow?.Dispose();

        if (_openButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_openButton);
            _openButton = IntPtr.Zero;
        }

        if (_pasteButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_pasteButton);
            _pasteButton = IntPtr.Zero;
        }

        if (_parserCombo != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_parserCombo);
            _parserCombo = IntPtr.Zero;
        }

        if (_highlightingButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_highlightingButton);
            _highlightingButton = IntPtr.Zero;
        }

        if (_themeButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_themeButton);
            _themeButton = IntPtr.Zero;
        }

        if (_regexReferenceButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_regexReferenceButton);
            _regexReferenceButton = IntPtr.Zero;
        }

        if (_guideButton != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_guideButton);
            _guideButton = IntPtr.Zero;
        }

        foreach (SearchLevelState level in _searchLevels)
        {
            DestroySearchLevel(level);
        }

        _searchLevels.Clear();

        foreach (SearchBranchState branch in _detachedSearchBranches)
        {
            foreach (SearchLevelState level in branch.Levels)
            {
                DestroySearchLevel(level);
            }

            branch.Levels.Clear();
        }

        _detachedSearchBranches.Clear();

        if (_tooltipWindow != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_tooltipWindow);
            _tooltipWindow = IntPtr.Zero;
        }

        if (_regexReferenceTooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_regexReferenceTooltipText);
            _regexReferenceTooltipText = IntPtr.Zero;
        }

        if (_themeTooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_themeTooltipText);
            _themeTooltipText = IntPtr.Zero;
        }

        if (_guideTooltipText != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(_guideTooltipText);
            _guideTooltipText = IntPtr.Zero;
        }

        if (_searchInputVisibilityFont != IntPtr.Zero && _searchInputVisibilityFont != _font)
        {
            NativeMethods.DeleteObject(_searchInputVisibilityFont);
        }

        _searchInputVisibilityFont = IntPtr.Zero;
        if (_font != IntPtr.Zero && _font != NativeMethods.GetStockObject(NativeMethods.SYSTEM_FIXED_FONT))
        {
            NativeMethods.DeleteObject(_font);
        }

        DeleteOwnedFont(ref _boldFont);
        DeleteOwnedFont(ref _italicFont);
        DeleteOwnedFont(ref _boldItalicFont);
        _font = IntPtr.Zero;
        _pasteTransferCancellation.Dispose();
    }

    private static void DeleteOwnedFont(ref IntPtr font)
    {
        if (font != IntPtr.Zero)
        {
            NativeMethods.DeleteObject(font);
            font = IntPtr.Zero;
        }
    }

    private void PaintSearchProgress(IntPtr hdc)
        => PaintBranchStatus(
            hdc,
            _layout.SearchProgressRect,
            _mainSearchRuntime,
            _activeSearchLevelCount);

    internal void PaintDetachedFilterFooter(long branchId, IntPtr hdc, NativeMethods.RECT footerRect)
    {
        SearchBranchState? branch = FindDetachedSearchBranch(branchId);
        if (branch is not null)
        {
            PaintBranchStatus(hdc, footerRect, branch.Runtime, branch.ActiveLevelCount);
        }
    }

    private void PaintBranchStatus(
        IntPtr hdc,
        NativeMethods.RECT rowRect,
        SearchBranchRuntime runtime,
        int activeSearchLevelCount)
    {
        bool showSearchStatus = runtime.DisplayActive || !string.IsNullOrEmpty(runtime.ErrorText);
        bool showFileSize = _contentFileSize.IsObservedKnown;
        if ((!showSearchStatus && !showFileSize) || IsZeroRect(rowRect))
        {
            return;
        }

        NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        int statusWidth = GetRectWidth(rowRect);
        int maximumFileSizeWidth = showSearchStatus ? statusWidth / 2 : statusWidth;
        string fileSizeText = showFileSize
            ? FileSizeFormatter.SelectForWidth(
                _contentFileSize.ObservedSize,
                Math.Max(0, maximumFileSizeWidth - 10),
                text => MeasureStatusTextWidth(hdc, text))
            : string.Empty;
        int preferredFileSizeWidth = showFileSize
            ? MeasureStatusTextWidth(hdc, fileSizeText) + 10
            : 0;
        FooterStatusRects statusRects = CalculateFooterStatusRects(
            rowRect,
            showSearchStatus,
            showFileSize,
            preferredFileSizeWidth);

        if (!IsZeroRect(statusRects.ProgressRect))
        {
            NativeMethods.RECT progressInnerRect = PaintFooterStatusFrame(hdc, statusRects.ProgressRect);
            int progressWidth = GetRectWidth(progressInnerRect);
            if (progressWidth > 0 && string.IsNullOrEmpty(runtime.ErrorText))
            {
                int filledWidth = (int)Math.Round(progressWidth * Math.Clamp(runtime.ProgressPercentage, 0d, 100d) / 100d);
                if (filledWidth > 0)
                {
                    NativeMethods.RECT progressFill = progressInnerRect;
                    progressFill.right = Math.Min(progressFill.right, progressFill.left + filledWidth);
                    NativeMethods.FillRect(hdc, ref progressFill, AppTheme.ProgressBrush);
                }
            }

            string progressText = string.IsNullOrEmpty(runtime.ErrorText)
                ? FormatSearchProgressText(runtime, activeSearchLevelCount)
                : runtime.ErrorText;
            NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
            NativeMethods.DrawTextW(
                hdc,
                progressText,
                progressText.Length,
                ref progressInnerRect,
                NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX);
        }

        if (!IsZeroRect(statusRects.FileSizeRect))
        {
            NativeMethods.RECT fileSizeInnerRect = PaintFooterStatusFrame(hdc, statusRects.FileSizeRect);
            NativeMethods.SetTextColor(hdc, AppTheme.TextColor);
            NativeMethods.DrawTextW(
                hdc,
                fileSizeText,
                fileSizeText.Length,
                ref fileSizeInnerRect,
                NativeMethods.DT_RIGHT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX);
        }
    }

    internal static FooterStatusRects CalculateFooterStatusRects(
        NativeMethods.RECT rowRect,
        bool showSearchStatus,
        bool showFileSize,
        int preferredFileSizeWidth)
    {
        if (IsZeroRect(rowRect))
        {
            return new FooterStatusRects(CreateZeroRect(), CreateZeroRect());
        }

        if (!showSearchStatus)
        {
            return new FooterStatusRects(
                CreateZeroRect(),
                showFileSize ? rowRect : CreateZeroRect());
        }

        if (!showFileSize)
        {
            return new FooterStatusRects(rowRect, CreateZeroRect());
        }

        const int statusCellGap = 4;
        int rowWidth = GetRectWidth(rowRect);
        int fileSizeWidth = Math.Clamp(preferredFileSizeWidth, 0, rowWidth / 2);
        if (fileSizeWidth == 0)
        {
            return new FooterStatusRects(rowRect, CreateZeroRect());
        }

        NativeMethods.RECT fileSizeRect = rowRect;
        fileSizeRect.left = fileSizeRect.right - fileSizeWidth;
        NativeMethods.RECT progressRect = rowRect;
        progressRect.right = Math.Max(
            progressRect.left,
            fileSizeRect.left - Math.Min(statusCellGap, rowWidth - fileSizeWidth));
        return new FooterStatusRects(progressRect, fileSizeRect);
    }

    private static NativeMethods.RECT PaintFooterStatusFrame(IntPtr hdc, NativeMethods.RECT frameRect)
    {
        NativeMethods.FrameRect(hdc, ref frameRect, AppTheme.BorderBrush);
        NativeMethods.RECT innerRect = frameRect;
        innerRect.left += 1;
        innerRect.top += 1;
        innerRect.right = Math.Max(innerRect.left, innerRect.right - 1);
        innerRect.bottom = Math.Max(innerRect.top, innerRect.bottom - 1);
        NativeMethods.FillRect(hdc, ref innerRect, AppTheme.ControlBrush);
        return innerRect;
    }

    private int MeasureStatusTextWidth(IntPtr hdc, string text)
    {
        return NativeMethods.GetTextExtentPoint32W(hdc, text, text.Length, out NativeMethods.SIZE size)
            ? Math.Max(0, size.cx)
            : text.Length * Math.Max(1, _charWidth);
    }

    private string FormatSearchProgressText()
        => FormatSearchProgressText(_mainSearchRuntime, _activeSearchLevelCount);

    private static string FormatSearchProgressText(
        SearchBranchRuntime runtime,
        int activeSearchLevelCount)
    {
        long matches = Math.Max(0, runtime.MatchedLineCount);
        string label = matches == 1 ? "match" : "matches";
        string filterLabel = activeSearchLevelCount == 1 ? "filter" : "filters";
        return $"{Math.Round(runtime.ProgressPercentage):0}% \u2022 {matches} {label} \u2022 {activeSearchLevelCount} {filterLabel}";
    }

    private void InvalidateHost()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.InvalidateRect(_hwnd, IntPtr.Zero, false);
        }
    }

    private void RedrawHostAfterLayout(LayoutRedrawMode redrawMode)
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        uint flags = NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_FRAME | NativeMethods.RDW_ALLCHILDREN;
        if (redrawMode == LayoutRedrawMode.Immediate)
        {
            flags |= NativeMethods.RDW_UPDATENOW;
        }

        NativeMethods.RedrawWindow(
            _hwnd,
            IntPtr.Zero,
            IntPtr.Zero,
            flags);
    }

    private void InvalidateSearchBar()
    {
        if (_hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.RECT rect = IsZeroRect(_layout.SearchAreaRect) ? _layout.ClientRect : _layout.SearchAreaRect;
        NativeMethods.InvalidateRect(_hwnd, ref rect, false);
    }

    private static bool IsControlKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_CONTROL) & unchecked((short)0x8000)) != 0;

    private static bool IsShiftKeyDown() =>
        (NativeMethods.GetKeyState(NativeMethods.VK_SHIFT) & unchecked((short)0x8000)) != 0;

    private static bool IsButtonChecked(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        return NativeMethods.SendMessageW(hwnd, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt32() == NativeMethods.BST_CHECKED;
    }

    private static void SetButtonChecked(IntPtr hwnd, bool checkedState)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.SendMessageW(
            hwnd,
            NativeMethods.BM_SETCHECK,
            new IntPtr(checkedState ? NativeMethods.BST_CHECKED : NativeMethods.BST_UNCHECKED),
            IntPtr.Zero);
    }

    private static string ReadWindowText(IntPtr hwnd)
    {
        int length = NativeMethods.GetWindowTextLengthW(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        NativeMethods.GetWindowTextW(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static NativeMethods.RECT CreateZeroRect() => new();

    private static NativeMethods.RECT InsetRect(
        NativeMethods.RECT rect,
        int horizontalInset,
        int verticalInset)
    {
        return new NativeMethods.RECT
        {
            left = Math.Min(rect.right, rect.left + horizontalInset),
            top = Math.Min(rect.bottom, rect.top + verticalInset),
            right = Math.Max(rect.left, rect.right - horizontalInset),
            bottom = Math.Max(rect.top, rect.bottom - verticalInset)
        };
    }

    private static bool IsZeroRect(NativeMethods.RECT rect) => GetRectWidth(rect) <= 0 || GetRectHeight(rect) <= 0;

    internal static bool RectIntersectsBounds(
        NativeMethods.RECT rect,
        NativeMethods.RECT bounds) =>
        !IsZeroRect(rect) &&
        !IsZeroRect(bounds) &&
        rect.left < bounds.right &&
        rect.right > bounds.left &&
        rect.top < bounds.bottom &&
        rect.bottom > bounds.top;

    private static void ShowControlWithinBounds(
        IntPtr control,
        NativeMethods.RECT rect,
        NativeMethods.RECT bounds,
        bool allowedByLayout = true) =>
        NativeMethods.ShowWindow(
            control,
            ShouldShowControlWithinBounds(allowedByLayout, rect, bounds)
                ? NativeMethods.SW_SHOW
                : NativeMethods.SW_HIDE);

    internal static bool ShouldShowControlWithinBounds(
        bool allowedByLayout,
        NativeMethods.RECT rect,
        NativeMethods.RECT bounds) =>
        allowedByLayout && RectIntersectsBounds(rect, bounds);

    private static int GetRectWidth(NativeMethods.RECT rect) => Math.Max(0, rect.right - rect.left);

    private static int GetRectHeight(NativeMethods.RECT rect) => Math.Max(0, rect.bottom - rect.top);
}
