using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (IsolatedDesktop.Run(ref args) is int exitCode)
        {
            return exitCode;
        }

        if (args is ["--parser-id-peer", string path])
        {
            return RunParserIdentityPeer(path);
        }

        if (args is ["--document-session-peer", string batchPath, string entryId])
        {
            return RunDocumentSessionPeer(batchPath, entryId);
        }

        if (args is ["--disconnect-coordinator"])
        {
            // Simulate an abrupt coordinator exit without running its release logic.
            CloseAllCoordination.RunAsync(_ => Environment.Exit(0)).GetAwaiter().GetResult();
            return 1;
        }

        string tempBase = Environment.GetEnvironmentVariable("LOGBLADE_TEST_TEMP") ?? Path.GetTempPath();
        string tempRoot = Path.Combine(tempBase, "logblade-front-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            switch (args)
            {
                case ["--coordination-window"]:
                    return RunCoordinationWindow(tempRoot, useFile: false);
                case ["--coordination-file-window"]:
                    return RunCoordinationWindow(tempRoot, useFile: true);
                case ["--close-all-shortcut"]:
                    RunCloseAllShortcut(tempRoot);
                    return 0;
                case ["--close-all-window", string session, string log]:
                    return RunCloseAllPeer(tempRoot, session, log);
                case ["--coordination-blocked-window"]:
                    return RunCoordinationWindow(tempRoot, useFile: false, blockPipe: true);
                case ["--parser-identity"]:
                    Run("parser identity", () => RunParserIdentity(tempRoot));
                    return 0;
                case ["--table-viewport"]:
                    RunTableViewportTests(tempRoot);
                    return 0;
                case ["--column-lists"]:
                    RunColumnListTests(tempRoot);
                    return 0;
                case ["--guide"]:
                    RunGuideTests();
                    return 0;
                case ["--viewport-arrows"]:
                    Run("viewport arrow navigation", RunViewportArrowNavigation);
                    return 0;
                case ["--file-reload"]:
                    RunOnDedicatedThread("file reload", () => RunFileReload(tempRoot));
                    return 0;
                case ["--window-state"]:
                    RunWindowStateTests(tempRoot);
                    return 0;
                case ["--unsaved-changes"]:
                    RunUnsavedConfigurationTests(tempRoot);
                    return 0;
                case ["--close-document"]:
                    Run("restored Detached filter controls", () => RunRestoredDetachedFilterControls(tempRoot));
                    return 0;
                case ["--document-sessions"]:
                    RunDocumentSessionTests(tempRoot);
                    return 0;
                case ["--close-all-coordination"]:
                    RunCoordinationTests(tempRoot);
                    return 0;
            }

            Run("main projection", () => RunMainProjection(tempRoot));
            Run("memory projection", RunMemoryProjection);
            Run("memory content editing", RunMemoryContentEditing);
        Run("document memory edit queue", RunDocumentMemoryEditQueue);
            Run("pasted text serialization", RunPastedTextSerialization);
            Run("pasted text launch failure", RunPastedTextLaunchFailure);
            Run("pasted text transfer state", RunPastedTextTransferState);
            Run("dropped file opening", () => RunDroppedFileOpening(tempRoot));
            Run("combined parser", () => RunCombinedParserProjection(tempRoot));
            Run("search projection", () => RunSearchProjection(tempRoot));
            Run("record navigation", () => RunRecordNavigation(tempRoot));
            Run("batched navigation", RunBatchedNavigation);
            Run("mixed wrapped batched navigation", RunMixedWrappedBatchedNavigation);
            Run("large line scrollbar", () => RunLargeLineScrollbar(tempRoot));
            Run("parsed scrollbar", () => RunParsedScrollbar(tempRoot));
            Run("encoded scrollbar offsets", () => RunEncodedScrollbarOffsets(tempRoot));
            Run("selection", () => RunSelectionAcrossRecords(tempRoot));
            Run("zero", () => RunZeroProjection(tempRoot));
            Run("word boundary", () => RunWordAcrossSegmentBoundary(tempRoot));
            Run("word tokens", RunWordTokenSelection);
            Run("word drag snapping", RunWordDragSnapping);
            Run("non-word double click", RunNonWordDoubleClickSelection);
            Run("display text normalization", RunDisplayTextNormalization);
            Run("text truncation", RunTextTruncation);
            Run("file size formatting", RunFileSizeFormatting);
            Run("dark theme palette", RunAppThemePalette);
            Run("live theme switching", RunLiveThemeSwitching);
            Run("repeated native high contrast switching", RunRepeatedNativeHighContrastSwitching);
            Run("theme toolbar", RunThemeToolbar);
            Run("toolbar keyboard navigation", RunToolbarKeyboardNavigation);
            Run("multiline edit normalization", RunMultilineEditNormalization);
            Run("clipboard headers", RunClipboardHeaders);
            Run("cascaded filter stage preview", RunCascadedFilterStagePreview);
            Run("parser rule sample bounds", RunParserRuleSampleBounds);
            Run("parser stage sample preservation", RunParserStageSamplePreservation);
            Run("parser processing equivalence", RunParserProcessingEquivalence);
            RunUnsavedConfigurationTests(tempRoot);
            Run("viewer keys during configuration", () => RunViewerKeysDuringConfiguration(tempRoot));
            Run("automatic parser selection", RunAutomaticParserSelection);
            Run("parser identity", () => RunParserIdentity(tempRoot));
            Run("search input visibility", RunSearchInputVisibility);
            Run("visible pane focus navigation", RunVisiblePaneFocusNavigation);
            Run("search row focus navigation", RunSearchRowFocusNavigation);
            Run("manual search reordering", RunManualSearchReordering);
            Run("detached filter branches", RunDetachedFilterBranches);
            Run("window handle target resolution", RunWindowHandleTargetResolution);
            Run("viewport arrow navigation", RunViewportArrowNavigation);
            RunOnDedicatedThread("file reload", () => RunFileReload(tempRoot));
            RunTableViewportTests(tempRoot);
            RunColumnListTests(tempRoot);
            Run("panel divider resize", RunPanelDividerResize);
            Run("viewport minimum height", RunViewportMinimumHeight);
            Run("undersized virtual layout", RunUndersizedVirtualLayout);
            Run("output export", () => RunOutputExport(tempRoot));
            RunWindowStateTests(tempRoot);
            Run("saved file session", () => RunSavedFileSession(tempRoot));
            RunDocumentSessionTests(tempRoot);
            RunCoordinationTests(tempRoot);
            Run("restored Detached filter controls", () => RunRestoredDetachedFilterControls(tempRoot));
            Run("startup content selection", RunStartupContentSelection);
            Run("application settings store", () => RunApplicationSettingsStore(tempRoot));
            Run("theme settings store", () => RunThemeSettingsStore(tempRoot));
            Run("custom theme editing", () => RunCustomThemeEditing(tempRoot));
            Run("custom theme external edits", () => RunCustomThemeExternalEdits(tempRoot));
            Run("theme editor field color", RunThemeEditorFieldColor);
            Run("custom theme duplication", () => RunCustomThemeDuplication(tempRoot));
            Run("custom theme deletion", () => RunCustomThemeDeletion(tempRoot));
            Run("custom theme rename", () => RunCustomThemeRename(tempRoot));
            Run("configuration rule stores", () => RunConfigurationRuleStores(tempRoot));
            Run("highlighting rules save", () => RunHighlightRulesSave(tempRoot));
            Run("portable configuration paths", () => RunPortableConfigurationPaths(tempRoot));
            Run("regex reference content", RunRegexReferenceContent);
            RunGuideTests();
            Console.WriteLine("Front smoke tests passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Front smoke tests failed.");
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            try
            {
                Directory.Delete(tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    private static void Run(string name, Action action)
    {
        Console.WriteLine("Running " + name + "...");
        action();
    }

    // Keep activation messages from earlier windows out of this test's input queue.
    private static void RunOnDedicatedThread(string name, Action action) =>
        Run(name, () => Task.Factory.StartNew(action, TaskCreationOptions.LongRunning).GetAwaiter().GetResult());

    private static void RunGuideTests()
    {
        Run("LogBlade guide content", RunLogBladeGuideContent);
        RunOnDedicatedThread("LogBlade guide keyboard navigation", RunLogBladeGuideKeyboardNavigation);
        RunOnDedicatedThread("window keys", RunWindowKeys);
    }

    private static void RunRegexReferenceContent()
    {
        string reference = RegexReferenceContent.Text;
        AssertContentContains("Regex reference", reference, ".NET REGEX PATTERNS");
        AssertContentContains("Regex reference", reference, "This syntax belongs to .NET Regex.");
        AssertContentContains("Regex reference", reference, "LOGBLADE REGEX EXECUTION");
        AssertContentContains("Regex reference", reference, "These are LogBlade rules, not Regex syntax.");
        AssertContentContains("Regex reference", reference, "LOGBLADE OUTPUT TEMPLATES");
        AssertContentContains("Regex reference", reference, "This is LogBlade syntax, not Regex pattern syntax");
        AssertContentContains("Regex reference", reference, "$1");
        AssertContentContains("Regex reference", reference, "${State.Message}");
        AssertContentContains("Regex reference", reference, "${upper:name}");
        AssertContentContains("Regex reference", reference, @"\b");
        AssertContentContains("Regex reference", reference, @"\.");
        AssertContentContains("Regex reference", reference, @"\\");
        AssertContentContains("Regex reference", reference, "Anchors and alternation");
        AssertContentContains("Regex reference", reference, "Start of the current input");
        AssertContentContains("Regex reference", reference, "End of the current input");
        AssertContentContains("Regex reference", reference, "Complete parser example");
        AssertContentContains("Regex reference", reference, "Display template");
        AssertContentContains("Regex reference", reference, "Input             12:34:56 error Disk full");
        AssertContentContains("Regex reference", reference, "Result            12:34:56 [ERROR] Disk full");
        AssertContentContains("Regex reference", reference, "Regex Replace renders the template for every match.");
        AssertContentContains("Regex reference", reference, "Lookarounds and backreferences in patterns are not supported by NonBacktracking.");
        AssertContentContains("Regex reference", reference, "Filter captures");
        AssertContentContains("Regex reference", reference, "Displayed as result columns");
        AssertContentContains("Regex reference", reference, "File name Regex");
        AssertContentContains("Regex reference", reference, "Complete file name, including extension");
    }

    private static void RunLogBladeGuideContent()
    {
        AssertEqual("guide page title", LogBladeGuideContent.PageTitle, "Key features");
        AssertEqual("guide feature count", LogBladeGuideContent.Features.Count, 6);
        AssertEqual("guide full action", LogBladeGuideContent.OpenFullGuideText, "Open full guide");
        AssertEqual("first guide feature", LogBladeGuideContent.Features[0].Title, "Build reusable parsers");
        AssertEqual("second guide feature", LogBladeGuideContent.Features[1].Title, "Filter in stages");
        AssertEqual("third guide feature", LogBladeGuideContent.Features[2].Title, "Navigate large and changing logs");
        AssertEqual("last guide feature", LogBladeGuideContent.Features[^1].Title, "Save and export output");

        string featureText = string.Join(
            "\n",
            LogBladeGuideContent.Features.Select(feature =>
                feature.Title + "\n" + feature.Summary + "\n" + feature.Details));
        AssertContentContains("LogBlade guide features", featureText, "Build reusable parsers");
        AssertContentContains("LogBlade guide features", featureText, "File name Regex");
        AssertContentContains("LogBlade guide features", featureText, "Filters saved in a parser");
        AssertContentContains("LogBlade guide features", featureText, "Filters added while viewing a log");
        AssertContentContains("LogBlade guide features", featureText, "Later parser stages receive only the lines kept");
        AssertContentContains("LogBlade guide features", featureText, "Highlight important records");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Tab advances through the main window and the Detached windows");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Tab focuses that row's results");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Shift+Tab focuses the nearest available pane above the row");
        AssertContentContains("LogBlade guide features", featureText, "Up and Down focus the same control");
        AssertContentContains("LogBlade guide features", featureText, "Left and Right move across a Filter row");
        AssertContentContains("LogBlade guide features", featureText, "Enter or Space to activate");
        AssertContentContains("LogBlade guide features", featureText, "Hold Alt with an arrow key");
        AssertContentContains("LogBlade guide features", featureText, "Alt+Ctrl with an arrow key");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Down");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Up");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Shift+C");
        AssertContentContains("LogBlade guide features", featureText, "Delete removes selected source lines");
        AssertContentContains("LogBlade guide features", featureText, "Ctrl+Shift+S");
        AssertContentContains("LogBlade guide features", featureText, "nested branches");
        AssertContentContains("LogBlade guide features", featureText, "Swap with parent");
        AssertContentContains("LogBlade guide features", featureText, "Use the .* button");
        AssertEqual(
            "opening data is not a key feature",
            featureText.Contains("OPENING DATA", StringComparison.Ordinal),
            false);

        string guide = LogBladeGuideContent.FullText;
        AssertContentContains("LogBlade full guide", guide, "OPENING DATA");
        AssertContentContains("LogBlade full guide", guide, "Open... loads a log file");
        AssertContentContains("LogBlade full guide", guide, "LogBlade.exe --session A.log B.log");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Shift+V appends clipboard lines");
        AssertContentContains("LogBlade full guide", guide, "even from a configuration editor");
        AssertContentContains("LogBlade full guide", guide, "Save, Discard or Cancel");
        AssertContentContains("LogBlade full guide", guide, "Configure parsers...");
        AssertContentContains("LogBlade full guide", guide, "first matching parser");
        AssertContentContains("LogBlade full guide", guide, "FILTERING IN STAGES");
        AssertContentContains("LogBlade full guide", guide, "first branch button returns or swaps");
        AssertContentContains("LogBlade full guide", guide, "later Filter buttons can create nested branches");
        AssertContentContains("LogBlade full guide", guide, "LARGE AND CHANGING LOGS");
        AssertContentContains("LogBlade full guide", guide, "HIGHLIGHTING");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Tab advances through the main window and the Detached windows");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Tab focuses that row's results");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Shift+Tab focuses the nearest available pane above the row");
        AssertContentContains("LogBlade full guide", guide, "Up and Down focus the same control");
        AssertContentContains("LogBlade full guide", guide, "Left and Right move across a Filter row");
        AssertContentContains("LogBlade full guide", guide, "Enter or Space to activate");
        AssertContentContains("LogBlade full guide", guide, "Hold Alt with an arrow key");
        AssertContentContains("LogBlade full guide", guide, "Alt+Ctrl with an arrow key");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Down");
        AssertContentContains("LogBlade full guide", guide, "Ctrl+Up");
        AssertEqual(
            "full guide heading count",
            LogBladeGuideContent.FullGuideHeadings.Count,
            9);

        string[] implementationTerms =
        [
            "global line index",
            "file-backed sources",
            "logical records",
            "explicit lines",
            "NonBacktracking engine",
            "persisted parser stage",
            "configured position",
            "MANUAL SEARCHES",
            "search"
        ];
        foreach (string implementationTerm in implementationTerms)
        {
            AssertEqual(
                $"guide omits implementation term {implementationTerm}",
                featureText.Contains(implementationTerm, StringComparison.OrdinalIgnoreCase) ||
                    guide.Contains(implementationTerm, StringComparison.OrdinalIgnoreCase),
                false);
        }

        if (featureText.Contains("LogBlade highlights", StringComparison.OrdinalIgnoreCase) ||
            guide.Contains("LogBlade highlights", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Guide must not use the ambiguous LogBlade highlights title.");
        }
    }

    private static void RunAppThemePalette()
    {
        AssertEqual("dark background", AppTheme.BackgroundColor, NativeMethods.RGB(30, 30, 30));
        AssertEqual("dark surface", AppTheme.SurfaceColor, NativeMethods.RGB(37, 37, 38));
        AssertEqual("dark control", AppTheme.ControlColor, NativeMethods.RGB(45, 45, 48));
        AssertEqual("dark button", AppTheme.ButtonColor, NativeMethods.RGB(45, 45, 48));
        AssertEqual("dark border", AppTheme.BorderColor, NativeMethods.RGB(63, 63, 70));
        AssertEqual("dark grid line", AppTheme.GridLineColor, NativeMethods.RGB(56, 56, 60));
        AssertEqual("dark text", AppTheme.TextColor, NativeMethods.RGB(241, 241, 241));
        AssertEqual("dark muted text", AppTheme.MutedTextColor, NativeMethods.RGB(160, 160, 160));
        AssertEqual("dark disabled text", AppTheme.DisabledTextColor, NativeMethods.RGB(160, 160, 160));
        AssertEqual("dark secondary text", AppTheme.SecondaryTextColor, NativeMethods.RGB(160, 160, 160));
        AssertEqual("dark tooltip background", AppTheme.TooltipBackgroundColor, NativeMethods.RGB(45, 45, 48));
        AssertEqual("dark tooltip text", AppTheme.TooltipTextColor, NativeMethods.RGB(241, 241, 241));
        AssertEqual("dark trailing area", AppTheme.TrailingAreaColor, NativeMethods.RGB(24, 24, 24));
        AssertEqual("dark selection", AppTheme.SelectionColor, NativeMethods.RGB(9, 71, 113));
        AssertEqual("dark selection text", AppTheme.SelectionTextColor, NativeMethods.RGB(255, 255, 255));
        AssertEqual("dark inactive selection", AppTheme.InactiveSelectionColor, NativeMethods.RGB(55, 55, 61));
        AssertEqual("dark accent", AppTheme.AccentColor, NativeMethods.RGB(0, 120, 212));
        AssertEqual("dark progress", AppTheme.ProgressColor, NativeMethods.RGB(0, 120, 212));
        AssertEqual("dark link", AppTheme.LinkColor, NativeMethods.RGB(78, 161, 255));
        AssertEqual("dark focused link", AppTheme.LinkFocusColor, NativeMethods.RGB(241, 241, 241));
        AssertEqual("dark interactive border", AppTheme.InteractiveBorderColor, NativeMethods.RGB(115, 115, 122));
        AssertEqual("dark data row", AppTheme.DataRowColor, NativeMethods.RGB(45, 45, 48));
        AssertEqual("dark header", AppTheme.HeaderColor, NativeMethods.RGB(51, 51, 55));
        AssertEqual("dark pressed control", AppTheme.PressedColor, NativeMethods.RGB(63, 63, 70));
        AssertEqual("dark keyboard focus", AppTheme.FocusColor, NativeMethods.RGB(241, 241, 241));
    }

    private static void RunLiveThemeSwitching()
    {
        IntPtr initialBackgroundBrush = AppTheme.BackgroundBrush;
        using (AppTheme.PreparedThemeResources unused = AppTheme.PrepareDefinition(ThemeSettingsStore.LightDefinition))
        {
            AssertEqual(
                "preparing light theme does not change active mode",
                AppTheme.NativeMode,
                ThemeNativeMode.Dark);
            AssertEqual(
                "preparing light theme does not change active background",
                AppTheme.BackgroundColor,
                NativeMethods.RGB(30, 30, 30));
        }

        using (AppTheme.PreparedThemeResources light = AppTheme.PrepareDefinition(ThemeSettingsStore.LightDefinition))
        {
            AppTheme.ApplyPreparedPalette(light, Array.Empty<IntPtr>());
        }

        AssertEqual("live theme switches native mode", AppTheme.NativeMode, ThemeNativeMode.Light);
        AssertEqual("live theme switches background", AppTheme.BackgroundColor, NativeMethods.RGB(255, 255, 255));
        AssertEqual("live theme switches surface", AppTheme.SurfaceColor, NativeMethods.RGB(240, 240, 240));
        AssertEqual(
            "live theme replaces background brush",
            AppTheme.BackgroundBrush == initialBackgroundBrush,
            false);
        AssertEqual("fixed light theme does not follow system colors", AppTheme.RequiresSystemColorRefresh, false);

        ThemeDefinition highContrastDefinition = ThemeSettingsStore.HighContrastDefinition;
        ThemePalette highContrastFallback = ThemeSettingsStore.HighContrastFallbackPalette;
        AssertEqual("high contrast fallback differs from light", highContrastFallback == ThemeSettingsStore.LightPalette, false);
        AssertEqual("high contrast fallback differs from dark", highContrastFallback == ThemeSettingsStore.DefaultPalette, false);
        using (AppTheme.PreparedThemeResources highContrast =
            AppTheme.PrepareDefinition(highContrastDefinition, queryHighContrast: () => false))
        {
            AssertEqual("disabled Windows high contrast prepares fallback", highContrast.Palette, highContrastFallback);
            AppTheme.ApplyPreparedPalette(highContrast, Array.Empty<IntPtr>());
        }

        AssertEqual("fallback uses dark native controls", AppTheme.NativeMode, ThemeNativeMode.Dark);
        AssertEqual("fallback background", AppTheme.BackgroundColor, NativeMethods.RGB(0, 0, 0));
        AssertEqual("fallback text", AppTheme.TextColor, NativeMethods.RGB(255, 255, 255));
        AssertEqual("fallback selection", AppTheme.SelectionColor, NativeMethods.RGB(255, 255, 0));
        AssertEqual("fallback selected text", AppTheme.SelectionTextColor, NativeMethods.RGB(0, 0, 0));
        AssertEqual("fallback links", AppTheme.LinkColor, NativeMethods.RGB(0, 229, 255));
        AssertEqual("fallback keyboard focus", AppTheme.FocusColor, NativeMethods.RGB(255, 255, 0));
        AssertEqual("fallback still follows Windows high contrast", AppTheme.RequiresSystemColorRefresh, true);
        using (AppTheme.PreparedThemeResources? refreshed = AppTheme.PrepareSystemColorRefresh(
            queryHighContrast: () => true,
            systemColorResolver: index => 1_000 + index))
        {
            AssertEqual("enabling high contrast keeps selected definition", refreshed?.Definition, highContrastDefinition);
            AppTheme.ApplyPreparedPalette(refreshed!, Array.Empty<IntPtr>());
        }

        AssertEqual("live theme switches to system native mode", AppTheme.NativeMode, ThemeNativeMode.System);
        AssertEqual("live theme resolves Windows colors", AppTheme.BackgroundColor, 1_000 + NativeMethods.COLOR_WINDOW);
        using (AppTheme.PreparedThemeResources? refreshed = AppTheme.PrepareSystemColorRefresh(
            queryHighContrast: () => null))
        {
            AssertEqual("failed Windows query prepares fallback", refreshed?.Palette, highContrastFallback);
            AssertEqual("failed Windows query keeps selected definition", refreshed?.Definition, highContrastDefinition);
            AppTheme.ApplyPreparedPalette(refreshed!, Array.Empty<IntPtr>());
        }

        using (AppTheme.PreparedThemeResources? refreshed = AppTheme.PrepareSystemColorRefresh(
            queryHighContrast: () => true,
            systemColorResolver: index => 2_000 + index))
        {
            AppTheme.ApplyPreparedPalette(refreshed!, Array.Empty<IntPtr>());
        }

        AssertEqual("refresh continues after fallback", AppTheme.BackgroundColor, 2_000 + NativeMethods.COLOR_WINDOW);
        using (AppTheme.PreparedThemeResources? refreshed = AppTheme.PrepareSystemColorRefresh(
            queryHighContrast: () => false))
        {
            AssertEqual("disabling high contrast keeps selected definition", refreshed?.Definition, highContrastDefinition);
            AppTheme.ApplyPreparedPalette(refreshed!, Array.Empty<IntPtr>());
        }

        AssertEqual("disabling Windows high contrast restores fallback", AppTheme.BackgroundColor, highContrastFallback.Background);

        using (AppTheme.PreparedThemeResources dark = AppTheme.PrepareDefinition(ThemeSettingsStore.DefaultDefinition))
        {
            AppTheme.ApplyPreparedPalette(dark, Array.Empty<IntPtr>());
        }

        AssertEqual("live theme restores native mode", AppTheme.NativeMode, ThemeNativeMode.Dark);
        AssertEqual("live theme restores background", AppTheme.BackgroundColor, NativeMethods.RGB(30, 30, 30));
        AssertEqual("live theme restores text", AppTheme.TextColor, NativeMethods.RGB(241, 241, 241));
        AssertEqual("restored dark theme does not follow system colors", AppTheme.RequiresSystemColorRefresh, false);
    }

    private static void RunRepeatedNativeHighContrastSwitching()
    {
        try
        {
            for (int i = 0; i < 8; i++)
            {
                AppTheme.Initialize(ThemeSettingsStore.LightDefinition);
                AppTheme.Initialize(ThemeSettingsStore.HighContrastDefinition);
                AssertEqual("native high contrast remains refreshable", AppTheme.RequiresSystemColorRefresh, true);
            }
        }
        finally
        {
            AppTheme.Initialize(ThemeSettingsStore.DefaultDefinition);
        }
    }

    private static void RunThemeToolbar()
    {
        AssertEqual(
            "dark theme selects dark menu item",
            ViewerWindow.GetThemeMenuCommand(ThemeSettingsStore.DefaultThemeName),
            1U);
        AssertEqual(
            "light theme selects light menu item",
            ViewerWindow.GetThemeMenuCommand(ThemeSettingsStore.LightThemeName),
            2U);
        AssertEqual(
            "high contrast theme selects high contrast menu item",
            ViewerWindow.GetThemeMenuCommand(ThemeSettingsStore.HighContrastThemeName),
            3U);
        AssertEqual(
            "unlisted custom theme does not select a menu item",
            ViewerWindow.GetThemeMenuCommand("custom-theme"),
            0U);
        AssertEqual(
            "dark menu item selects dark theme",
            ViewerWindow.GetThemeName(1),
            ThemeSettingsStore.DefaultThemeName);
        AssertEqual(
            "light menu item selects light theme",
            ViewerWindow.GetThemeName(2),
            ThemeSettingsStore.LightThemeName);
        AssertEqual(
            "high contrast menu item selects high contrast theme",
            ViewerWindow.GetThemeName(3),
            ThemeSettingsStore.HighContrastThemeName);
        AssertEqual("unknown menu item is ignored", ViewerWindow.GetThemeName(99), null);
        AssertEqual("configure themes command is not a theme", ViewerWindow.GetThemeName(4, ["custom"]), null);

        ToolbarLayout wide = ViewerWindow.CalculateToolbarLayout(new NativeMethods.RECT
        {
            left = 0,
            top = 0,
            right = 1100,
            bottom = 34
        });
        AssertEqual(
            "wide toolbar shows full theme button",
            wide.ThemeButtonRect.right - wide.ThemeButtonRect.left,
            36);
        AssertEqual(
            "theme button follows highlighting",
            wide.ThemeButtonRect.left > wide.HighlightingButtonRect.right,
            true);
        AssertEqual(
            "theme button precedes Regex reference",
            wide.ThemeButtonRect.right < wide.RegexReferenceButtonRect.left,
            true);

        ToolbarLayout narrow = ViewerWindow.CalculateToolbarLayout(new NativeMethods.RECT
        {
            left = 0,
            top = 0,
            right = 800,
            bottom = 34
        });
        AssertEqual(
            "narrow toolbar preserves compact theme button",
            narrow.ThemeButtonRect.right - narrow.ThemeButtonRect.left,
            36);
        AssertEqual(
            "narrow highlighting does not overlap Regex reference",
            narrow.HighlightingButtonRect.right <= narrow.RegexReferenceButtonRect.left,
            true);
        AssertEqual(
            "narrow theme button does not overlap Regex reference",
            narrow.ThemeButtonRect.right <= narrow.RegexReferenceButtonRect.left,
            true);
    }

    private static void RunTextTruncation()
    {
        AssertEqual("short text is unchanged", TextTruncation.WithEllipsis("short", 8), "short");
        AssertEqual("exact text is unchanged", TextTruncation.WithEllipsis("12345678", 8), "12345678");
        AssertEqual("ASCII text is truncated", TextTruncation.WithEllipsis("123456789", 8), "12345...");

        string splitEmoji = new string('a', 60) + "\U0001F600" + "tail";
        AssertEqual(
            "emoji split at boundary stays valid",
            TextTruncation.WithEllipsis(splitEmoji, 64),
            new string('a', 60) + "...");

        string includedEmoji = new string('a', 59) + "\U0001F600" + "tail";
        AssertEqual(
            "emoji before boundary is preserved",
            TextTruncation.WithEllipsis(includedEmoji, 64),
            new string('a', 59) + "\U0001F600...");

        string afterBoundaryEmoji = new string('a', 61) + "\U0001F600" + "tail";
        AssertEqual(
            "emoji after boundary is excluded cleanly",
            TextTruncation.WithEllipsis(afterBoundaryEmoji, 64),
            new string('a', 61) + "...");
    }

    private static void RunFileSizeFormatting()
    {
        AssertEqual("zero file size", FileSizeFormatter.Format(0).Compact, "0 B");
        AssertEqual("single byte detail", FileSizeFormatter.Format(1).Detailed, "1 B (1 byte)");
        AssertEqual("byte file size", FileSizeFormatter.Format(512).Compact, "512 B");
        AssertEqual("kilobyte file size", FileSizeFormatter.Format(1024).Compact, "1 KB");
        AssertEqual("megabyte file size", FileSizeFormatter.Format(13_002_321).Compact, "12.4 MB");
        AssertEqual("gigabyte file size", FileSizeFormatter.Format(3L * 1024 * 1024 * 1024).Compact, "3 GB");
        AssertEqual("terabyte file size", FileSizeFormatter.Format(2L * 1024 * 1024 * 1024 * 1024).Compact, "2 TB");
        AssertEqual(
            "detailed file size",
            FileSizeFormatter.Format(13_002_321).Detailed,
            "12.4 MB (13,002,321 bytes)");
        AssertEqual(
            "detailed file size fits",
            FileSizeFormatter.SelectForWidth(13_002_321, 240, text => text.Length * 8),
            "12.4 MB (13,002,321 bytes)");
        AssertEqual(
            "compact file size when narrow",
            FileSizeFormatter.SelectForWidth(13_002_321, 80, text => text.Length * 8),
            "12.4 MB");

        ContentFileSizeState sizeState = ContentFileSizeState.Known(13_002_321);
        sizeState = sizeState.Observe(0);
        AssertEqual("zero observation preserves confirmed size", sizeState.ConfirmedSize, 13_002_321L);
        AssertEqual("zero observation updates displayed size", sizeState.ObservedSize, 0L);
        AssertEqual("zero observation is known", sizeState.IsObservedKnown, true);
        sizeState = sizeState.Observe(2048);
        AssertEqual("nonzero observation updates confirmed size", sizeState.ConfirmedSize, 2048L);
        AssertEqual("nonzero observation updates displayed size", sizeState.ObservedSize, 2048L);

        NativeMethods.RECT statusRow = new()
        {
            left = 0,
            top = 0,
            right = 1000,
            bottom = 24
        };
        FooterStatusRects split = ViewerWindow.CalculateFooterStatusRects(
            statusRow,
            showSearchStatus: true,
            showFileSize: true,
            preferredFileSizeWidth: 200);
        AssertEqual("progress and file size do not overlap", split.ProgressRect.right < split.FileSizeRect.left, true);
        AssertEqual("file size cell width", split.FileSizeRect.right - split.FileSizeRect.left, 200);
        AssertEqual(
            "file size cell uses at most half the row",
            split.FileSizeRect.right - split.FileSizeRect.left <= 500,
            true);

        FooterStatusRects sizeOnly = ViewerWindow.CalculateFooterStatusRects(
            statusRow,
            showSearchStatus: false,
            showFileSize: true,
            preferredFileSizeWidth: 200);
        AssertEqual("size-only row starts at left", sizeOnly.FileSizeRect.left, statusRow.left);
        AssertEqual("size-only row ends at right", sizeOnly.FileSizeRect.right, statusRow.right);

        FooterStatusRects progressOnly = ViewerWindow.CalculateFooterStatusRects(
            statusRow,
            showSearchStatus: true,
            showFileSize: false,
            preferredFileSizeWidth: 0);
        AssertEqual("progress-only row starts at left", progressOnly.ProgressRect.left, statusRow.left);
        AssertEqual("progress-only row ends at right", progressOnly.ProgressRect.right, statusRow.right);

        NativeMethods.RECT narrowRow = statusRow;
        narrowRow.right = 100;
        FooterStatusRects narrow = ViewerWindow.CalculateFooterStatusRects(
            narrowRow,
            showSearchStatus: true,
            showFileSize: true,
            preferredFileSizeWidth: 200);
        AssertEqual("narrow file size cell is limited", narrow.FileSizeRect.right - narrow.FileSizeRect.left, 50);
        AssertEqual("narrow progress and file size do not overlap", narrow.ProgressRect.right < narrow.FileSizeRect.left, true);
    }

    private static void AssertContentContains(string contentName, string content, string expected)
    {
        if (!content.Contains(expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(contentName + " is missing: " + expected);
        }
    }

    private static void RunCascadedFilterStagePreview()
    {
        const string sample =
            "2126-04-21T13:00:00.000Z OUT 8=FIX.4.4|35=A|148=old|\r\n" +
            "2026-04-21T13:00:01.000Z IN 8=FIX.4.4|35=A|\r\n" +
            "2026-04-21T13:00:02.000Z OUT 8=FIX.4.4|35=0|369=0|\r\n" +
            "2026-04-21T13:00:02.000Z IN FIX4.4|8=FIX.4.4|35=B|148=Cross asset volumes remain elevated after macro releases|10=146|";
        var previousRule = new DisplayParserRule
        {
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.Filter,
                    Rule = "21T13:00:02.000Z ",
                    UseRegex = true
                },
                new()
                {
                    Mode = DisplayParserMode.RegexReplace,
                    Rule = @"\|",
                    Template = "\r\n"
                }
            }
        };
        var secondFilter = new DisplayParserStage
        {
            Mode = DisplayParserMode.Filter,
            Rule = "148",
            UseRegex = true
        };

        string filtered = ParserStageEditorWindow.EvaluateStagePreview(
            sample,
            previousRule.Stages,
            secondFilter);
        AssertEqual(
            "cascaded filter preview",
            filtered,
            "148=Cross asset volumes remain elevated after macro releases");

        var replacement = new DisplayParserStage
        {
            Mode = DisplayParserMode.RegexReplace,
            Rule = "=",
            Template = "|"
        };
        string replaced = ParserStageEditorWindow.EvaluateStagePreview(
            sample,
            [.. previousRule.Stages, secondFilter],
            replacement);
        AssertEqual(
            "stage after cascaded filter preview",
            replaced,
            "148|Cross asset volumes remain elevated after macro releases");
    }

    private static void RunParserStageSamplePreservation()
    {
        const string initialSample = "original";
        const string editedSample = "a";
        string ruleSample = ParserStageEditorWindow.ResolveRuleSampleWhenAddingStage(
            initialSample,
            editedSample,
            previousStageCount: 0);
        AssertEqual("first stage captures edited sample", ruleSample, editedSample);

        var previousStages = new List<DisplayParserStage>
        {
            new()
            {
                Mode = DisplayParserMode.RegexReplace,
                Rule = "a",
                Template = "aa"
            }
        };
        string secondStageInput = ParserStageEditorWindow.EvaluatePreviousStages(ruleSample, previousStages);
        AssertEqual("second stage receives first output", secondStageInput, "aa");

        ruleSample = ParserStageEditorWindow.ResolveRuleSampleWhenAddingStage(
            ruleSample,
            secondStageInput,
            previousStages.Count);
        AssertEqual("second stage preserves original sample", ruleSample, editedSample);

        previousStages.Add(new DisplayParserStage
        {
            Mode = DisplayParserMode.RegexReplace,
            Rule = "a",
            Template = "b"
        });
        string thirdStageInput = ParserStageEditorWindow.EvaluatePreviousStages(ruleSample, previousStages);
        AssertEqual("third stage applies previous stages once", thirdStageInput, "bb");

        ruleSample = ParserStageEditorWindow.ResolveRuleSampleWhenAddingStage(
            ruleSample,
            thirdStageInput,
            previousStages.Count);
        AssertEqual("third stage preserves original sample", ruleSample, editedSample);

        previousStages.Add(new DisplayParserStage
        {
            Mode = DisplayParserMode.RegexReplace,
            Rule = "b",
            Template = "c"
        });
        AssertEqual(
            "later stages continue from original sample",
            ParserStageEditorWindow.EvaluatePreviousStages(ruleSample, previousStages),
            "cc");
        AssertEqual("undo restores preserved sample", ruleSample, editedSample);
    }

    private static void RunParserRuleSampleBounds()
    {
        string multiline = "first\r\nsecond\nthird\rfourth";
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(multiline), writable: false))
        {
            string sample = ViewerWindow.ReadBoundedParserRuleSample(
                stream,
                Encoding.UTF8,
                maxCharacters: 1024,
                maxLines: 3);
            AssertEqual(
                "parser sample keeps only the first three lines",
                sample,
                string.Join(Environment.NewLine, "first", "second", "third"));
        }

        string oversizedLine = new(
            'x',
            ViewerWindow.DefaultParserRuleSampleCharacterLimit + 4096);
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(oversizedLine), writable: false))
        {
            string sample = ViewerWindow.ReadBoundedParserRuleSample(
                stream,
                Encoding.UTF8,
                ViewerWindow.DefaultParserRuleSampleCharacterLimit,
                maxLines: 3);
            AssertEqual(
                "parser sample caps a single oversized line",
                sample.Length,
                ViewerWindow.DefaultParserRuleSampleCharacterLimit);
            AssertEqual(
                "parser sample preserves the bounded line prefix",
                sample,
                oversizedLine[..ViewerWindow.DefaultParserRuleSampleCharacterLimit]);
        }

        string surrogateBoundary = new string(
            'x',
            ViewerWindow.DefaultParserRuleSampleCharacterLimit - 1) + "\U0001F600";
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(surrogateBoundary), writable: false))
        {
            string sample = ViewerWindow.ReadBoundedParserRuleSample(
                stream,
                Encoding.UTF8,
                ViewerWindow.DefaultParserRuleSampleCharacterLimit,
                maxLines: 3);
            AssertEqual(
                "parser sample removes a split surrogate pair",
                sample.Length,
                ViewerWindow.DefaultParserRuleSampleCharacterLimit - 1);
            AssertEqual(
                "parser sample remains valid at a surrogate boundary",
                sample,
                new string('x', ViewerWindow.DefaultParserRuleSampleCharacterLimit - 1));
        }
    }

    private static void RunParserProcessingEquivalence()
    {
        DisplayParserRule original = new()
        {
            Name = "Original",
            FileNameRegex = @"original-.*\.log",
            Sample = "sample-a",
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.Regex,
                    Rule = "(?<value>.*)",
                    Template = "${value}",
                    UseRegex = true,
                    IgnoreCase = true,
                    InvertMatch = true
                },
                new()
                {
                    Mode = DisplayParserMode.Json,
                    Rule = "${Value}",
                    Template = "ignored-json-template",
                    IgnoreCase = true
                },
                new()
                {
                    Mode = DisplayParserMode.RegexReplace,
                    Rule = "=",
                    Template = "|"
                },
                new()
                {
                    Mode = DisplayParserMode.Filter,
                    Rule = "ERROR",
                    Template = "ignored-filter-template",
                    UseRegex = true,
                    IgnoreCase = false,
                    InvertMatch = false
                }
            }
        };

        DisplayParserRule equivalent = original.Clone();
        equivalent.Name = "Renamed";
        equivalent.FileNameRegex = @"renamed-.*\.log";
        equivalent.Sample = "sample-b";
        equivalent.Stages[0].UseRegex = false;
        equivalent.Stages[0].IgnoreCase = false;
        equivalent.Stages[0].InvertMatch = false;
        equivalent.Stages[1].Template = "different-ignored-json-template";
        equivalent.Stages[1].UseRegex = true;
        equivalent.Stages[3].Template = "different-ignored-filter-template";
        AssertEqual(
            "parser processing ignores metadata and inactive properties",
            DisplayParserRuleProcessingComparer.AreEquivalent(original, equivalent),
            true);

        DisplayParserRule equivalentEmptyTemplate = original.Clone();
        equivalentEmptyTemplate.Stages[2].Template = null!;
        original.Stages[2].Template = string.Empty;
        AssertEqual(
            "parser processing normalizes empty output text",
            DisplayParserRuleProcessingComparer.AreEquivalent(original, equivalentEmptyTemplate),
            true);

        AssertParserProcessingDifferent(original, rule => rule.Stages[0].Rule = "different", "rule");
        AssertParserProcessingDifferent(original, rule => rule.Stages[0].Template = "different", "regex template");
        AssertParserProcessingDifferent(original, rule => rule.Stages[0].Mode = DisplayParserMode.RegexReplace, "mode");
        AssertParserProcessingDifferent(original, rule => rule.Stages[2].Template = "different", "regex replace template");
        AssertParserProcessingDifferent(original, rule => rule.Stages[3].UseRegex = false, "filter regex");
        AssertParserProcessingDifferent(original, rule => rule.Stages[3].IgnoreCase = true, "filter ignore case");
        AssertParserProcessingDifferent(original, rule => rule.Stages[3].InvertMatch = true, "filter invert match");
        AssertParserProcessingDifferent(original, rule => rule.Stages.RemoveAt(3), "stage count");

        var table = new DisplayParserRule
        {
            Stages = [new() { Mode = DisplayParserMode.Table, Rule = @"(?<Key>\d+)=(?<Value>.*?)\|", Template = "35, 55" }]
        };
        AssertParserProcessingDifferent(table, rule => rule.Stages[0].Template = "55, 35", "table columns");
        AssertParserProcessingDifferent(table, rule => rule.Stages[0].Rule = "different", "table regex");

        DisplayParserRule reordered = original.Clone();
        (reordered.Stages[0], reordered.Stages[1]) = (reordered.Stages[1], reordered.Stages[0]);
        AssertEqual(
            "parser processing detects stage order",
            DisplayParserRuleProcessingComparer.AreEquivalent(original, reordered),
            false);
        AssertEqual(
            "parser processing detects null",
            DisplayParserRuleProcessingComparer.AreEquivalent(original, null),
            false);
        AssertEqual(
            "parser processing accepts matching null",
            DisplayParserRuleProcessingComparer.AreEquivalent(null, null),
            true);
    }

    private static void RunUnsavedConfigurationTests(string tempRoot)
    {
        Run("unsaved configuration tracking", RunUnsavedConfigurationTracking);
        RunOnDedicatedThread("unsaved editor detection", () => RunUnsavedEditorDetection(tempRoot));
        RunOnDedicatedThread("unsaved configuration dialog", RunConfigurationChangesDialog);
    }

    private static void RunUnsavedConfigurationTracking()
    {
        AssertEqual(
            "unsaved prompt maps Save to save",
            UnsavedConfigurationPrompt.ResolveChoice(NativeMethods.IDYES),
            UnsavedConfigurationChoice.Save);
        AssertEqual(
            "unsaved prompt maps Discard to discard",
            UnsavedConfigurationPrompt.ResolveChoice(NativeMethods.IDNO),
            UnsavedConfigurationChoice.Discard);
        AssertEqual(
            "unsaved prompt maps Cancel to keep editing",
            UnsavedConfigurationPrompt.ResolveChoice(NativeMethods.IDCANCEL),
            UnsavedConfigurationChoice.KeepEditing);
        AssertEqual(
            "unsaved prompt keeps editing when the dialog fails",
            UnsavedConfigurationPrompt.ResolveChoice(0),
            UnsavedConfigurationChoice.KeepEditing);
        AssertEqual(
            "unsaved prompt keeps editing on a dialog creation error",
            UnsavedConfigurationPrompt.ResolveChoice(-1),
            UnsavedConfigurationChoice.KeepEditing);

        var originalHighlights = new List<HighlightRule>
        {
            new()
            {
                Enabled = true,
                Pattern = "ERROR",
                IgnoreCase = true,
                InvertMatch = false,
                Bold = true,
                Italic = false,
                BackgroundColor = "#112233",
                ForegroundColor = "#F1F1F1"
            },
            new()
            {
                Enabled = false,
                Pattern = "WARN",
                IgnoreCase = false,
                InvertMatch = true,
                Bold = false,
                Italic = true,
                BackgroundColor = "#445566",
                ForegroundColor = "#A0A0A0"
            }
        };
        List<HighlightRule> currentHighlights = originalHighlights.ConvertAll(rule => rule.Clone());
        AssertEqual(
            "matching highlighting configuration is unchanged",
            ConfigurationSnapshotComparer.AreEquivalent(originalHighlights, currentHighlights),
            true);
        currentHighlights[0].Pattern = "FATAL";
        AssertEqual(
            "highlighting pattern change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalHighlights, currentHighlights),
            false);
        currentHighlights[0].Pattern = originalHighlights[0].Pattern;
        AssertEqual(
            "restored highlighting pattern is unchanged",
            ConfigurationSnapshotComparer.AreEquivalent(originalHighlights, currentHighlights),
            true);
        (currentHighlights[0], currentHighlights[1]) = (currentHighlights[1], currentHighlights[0]);
        AssertEqual(
            "highlighting order change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalHighlights, currentHighlights),
            false);
        currentHighlights = originalHighlights.ConvertAll(rule => rule.Clone());
        currentHighlights[0].ForegroundColor = "#FFFFFF";
        AssertEqual(
            "highlighting style change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalHighlights, currentHighlights),
            false);

        DisplayParserRule originalRule = new()
        {
            Name = "Orders",
            FileNameRegex = @"orders-.*\.log",
            Sample = "sample",
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.Regex,
                    Rule = "(?<message>.*)",
                    Template = "${message}"
                },
                new()
                {
                    Mode = DisplayParserMode.Filter,
                    Rule = "ERROR",
                    UseRegex = true,
                    IgnoreCase = true,
                    InvertMatch = false
                }
            }
        };
        DisplayParserRule currentRule = originalRule.Clone();
        AssertEqual(
            "matching parser rule is unchanged",
            ConfigurationSnapshotComparer.AreEquivalent(originalRule, currentRule),
            true);
        currentRule.FileNameRegex = @"orders-.*\.txt";
        AssertEqual(
            "parser file name Regex change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalRule, currentRule),
            false);
        currentRule.FileNameRegex = originalRule.FileNameRegex;
        currentRule.Sample = "changed sample";
        AssertEqual(
            "parser sample change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalRule, currentRule),
            false);
        currentRule.Sample = originalRule.Sample;
        (currentRule.Stages[0], currentRule.Stages[1]) = (currentRule.Stages[1], currentRule.Stages[0]);
        AssertEqual(
            "parser stage order change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalRule, currentRule),
            false);

        DisplayParserStage originalStage = originalRule.Stages[1].Clone();
        DisplayParserStage currentStage = originalStage.Clone();
        AssertEqual(
            "matching parser stage is unchanged",
            ConfigurationSnapshotComparer.AreEquivalent(originalStage, currentStage),
            true);
        currentStage.InvertMatch = true;
        AssertEqual(
            "parser Filter option change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalStage, currentStage),
            false);
        currentStage.InvertMatch = originalStage.InvertMatch;
        AssertEqual(
            "restored parser Filter option is unchanged",
            ConfigurationSnapshotComparer.AreEquivalent(originalStage, currentStage),
            true);
        currentStage.Template = "changed output template";
        AssertEqual(
            "parser stage persisted template change is detected",
            ConfigurationSnapshotComparer.AreEquivalent(originalStage, currentStage),
            false);
    }

    private static void RunAutomaticParserSelection()
    {
        var rules = new List<DisplayParserRule>
        {
            new() { Name = "Disabled", FileNameRegex = null },
            new() { Name = "Orders", FileNameRegex = @"orders-.*\.log" },
            new() { Name = "Specific", FileNameRegex = @"orders-2026\.log" }
        };

        AssertEqual(
            "restored parser selection uses saved name instead of file match",
            new ParserSelection("Specific").ResolveIndex(rules),
            2);
        AssertEqual(
            "restored parser selection ignores name casing",
            new ParserSelection("specific").ResolveIndex(rules),
            2);
        AssertEqual(
            "restored parser selection preserves no parser",
            default(ParserSelection).ResolveIndex(rules),
            -1);
        AssertEqual(
            "restored parser selection does not fall back when rule is missing",
            new ParserSelection("Removed").ResolveIndex(rules),
            -1);

        AssertEqual(
            "automatic parser first matching rule wins",
            ViewerWindow.ResolveParserRuleIndexForFile(
                rules,
                @"C:\logs\orders-2026.log",
                currentRuleIndex: -1),
            1);
        (rules[1], rules[2]) = (rules[2], rules[1]);
        int reorderedMatch = ViewerWindow.ResolveParserRuleIndexForFile(
            rules,
            @"C:\logs\orders-2026.log",
            currentRuleIndex: -1);
        AssertEqual("automatic parser reordered first match index", reorderedMatch, 1);
        AssertEqual("automatic parser reordered first match rule", rules[reorderedMatch].Name, "Specific");
        (rules[1], rules[2]) = (rules[2], rules[1]);
        AssertEqual(
            "automatic parser matches only file name",
            ViewerWindow.ResolveParserRuleIndexForFile(
                rules,
                @"C:\orders-folder\ORDERS-2027.LOG",
                currentRuleIndex: -1),
            1);
        AssertEqual(
            "automatic parser no match preserves current selection",
            ViewerWindow.ResolveParserRuleIndexForFile(
                rules,
                @"C:\logs\unmatched.log",
                currentRuleIndex: 2),
            2);
        AssertEqual(
            "automatic parser no match without selection stays empty",
            ViewerWindow.ResolveParserRuleIndexForFile(
                rules,
                @"C:\logs\unmatched.log",
                currentRuleIndex: -1),
            -1);

        rules.Insert(0, new DisplayParserRule { Name = "Invalid", FileNameRegex = "[" });
        int invalidPatternCount = 0;
        AssertEqual(
            "automatic parser skips invalid pattern",
            ViewerWindow.ResolveParserRuleIndexForFile(
                rules,
                @"C:\logs\orders-2026.log",
                currentRuleIndex: -1,
                (_, _) => invalidPatternCount++),
            2);
        AssertEqual("automatic parser reports invalid pattern", invalidPatternCount, 1);

        DisplayParserRule validRule = new()
        {
            Name = "Valid",
            FileNameRegex = @"valid-.*\.log",
            Stages = new List<DisplayParserStage>
            {
                new() { Mode = DisplayParserMode.Regex, Rule = "(.*)", Template = "$0" }
            }
        };
        DisplayParserRuleConfigurationValidator.Validate(validRule);
        AssertEqual(
            "automatic parser clone preserves file name regex",
            validRule.Clone().FileNameRegex,
            validRule.FileNameRegex);
        DisplayParserRule ruleWithoutAssociation = validRule.Clone();
        ruleWithoutAssociation.FileNameRegex = null;
        string ruleWithoutAssociationJson = JsonSerializer.Serialize(
            ruleWithoutAssociation,
            LogBladeJsonSerializerContext.Default.DisplayParserRule);
        AssertEqual(
            "automatic parser omits empty association from json",
            ruleWithoutAssociationJson.Contains("FileNameRegex", StringComparison.Ordinal),
            false);
        DisplayParserRule invalidRule = validRule.Clone();
        invalidRule.FileNameRegex = "[";
        AssertThrows<ArgumentException>(
            "automatic parser configuration rejects invalid pattern",
            () => DisplayParserRuleConfigurationValidator.Validate(invalidRule));
    }

    private static void AssertParserProcessingDifferent(
        DisplayParserRule original,
        Action<DisplayParserRule> change,
        string name)
    {
        DisplayParserRule changed = original.Clone();
        change(changed);
        AssertEqual(
            "parser processing detects " + name,
            DisplayParserRuleProcessingComparer.AreEquivalent(original, changed),
            false);
    }

    private static void RunSearchInputVisibility()
    {
        AssertEqual(
            "main pane visible without active search",
            ViewerWindow.ShouldShowMainPaneForSearchInputs(0, firstSearchInputVisible: false),
            true);
        AssertEqual(
            "main pane hidden when first search input is hidden",
            ViewerWindow.ShouldShowMainPaneForSearchInputs(3, firstSearchInputVisible: false),
            false);
        AssertEqual(
            "main pane visible when first search input is shown",
            ViewerWindow.ShouldShowMainPaneForSearchInputs(3, firstSearchInputVisible: true),
            true);
        AssertEqual(
            "first result is controlled by second search input",
            ViewerWindow.GetInputControllerIndexForSearchResult(0, 3),
            1);
        AssertEqual(
            "second result is controlled by third search input",
            ViewerWindow.GetInputControllerIndexForSearchResult(1, 3),
            2);
        AssertEqual(
            "last active result is always visible",
            ViewerWindow.GetInputControllerIndexForSearchResult(2, 3),
            -1);
        AssertEqual(
            "single search result is always visible",
            ViewerWindow.GetInputControllerIndexForSearchResult(0, 1),
            -1);
        AssertEqual(
            "parser filters start collapsed",
            ViewerWindow.GetDefaultSearchInputVisibility(isParserFilter: true),
            false);
        AssertEqual(
            "manual searches start expanded",
            ViewerWindow.GetDefaultSearchInputVisibility(isParserFilter: false),
            true);
    }

    private static void RunVisiblePaneFocusNavigation()
    {
        AssertEqual("no visible pane", ViewerWindow.GetNextPaneFocusIndex(0, -1, moveBackward: false), -1);
        AssertEqual("enter only pane", ViewerWindow.GetNextPaneFocusIndex(1, -1, moveBackward: false), 0);
        AssertEqual("stay on only pane", ViewerWindow.GetNextPaneFocusIndex(1, 0, moveBackward: false), 0);
        AssertEqual("stay on only pane backwards", ViewerWindow.GetNextPaneFocusIndex(1, 0, moveBackward: true), 0);
        AssertEqual("enter first pane", ViewerWindow.GetNextPaneFocusIndex(3, -1, moveBackward: false), 0);
        AssertEqual("enter last pane backwards", ViewerWindow.GetNextPaneFocusIndex(3, -1, moveBackward: true), 2);
        AssertEqual("next pane", ViewerWindow.GetNextPaneFocusIndex(3, 1, moveBackward: false), 2);
        AssertEqual("previous pane", ViewerWindow.GetNextPaneFocusIndex(3, 1, moveBackward: true), 0);
        AssertEqual("wrap to first pane", ViewerWindow.GetNextPaneFocusIndex(3, 2, moveBackward: false), 0);
        AssertEqual("wrap to last pane", ViewerWindow.GetNextPaneFocusIndex(3, 0, moveBackward: true), 2);
    }

    private static void RunSearchRowFocusNavigation()
    {
        SearchRowControls first = MakeRow(100);
        SearchRowControls second = MakeRow(200);
        SearchRowControls third = MakeRow(300) with { BranchAction = IntPtr.Zero };
        SearchRowControls fourth = MakeRow(400);
        SearchRowControls empty = MakeRow(500) with { BranchAction = IntPtr.Zero, MoveUp = IntPtr.Zero };
        SearchRowControls[] rows = [first, second, third, fourth, empty];

        for (int column = 0; column < SearchRowControls.ColumnCount; column++)
        {
            AssertTarget($"down stays in column {column}", first[column], false, second[column]);
            AssertTarget($"up stays in column {column}", second[column], true, first[column]);
        }

        AssertTarget("skip missing branch button", second.BranchAction, false, fourth.BranchAction);
        AssertTarget("skip hidden visibility button", second.InputVisibility, false, fourth.InputVisibility);
        AssertTarget("skip disabled Regex checkbox", fourth.Regex, true, second.Regex);
        AssertTarget("another column can still focus an available control in the row", second.IgnoreCase, false, third.IgnoreCase);
        AssertTarget("reach the empty search field", fourth.Edit, false, empty.Edit);
        AssertTarget("return from the empty search field", empty.Edit, true, fourth.Edit);
        AssertTarget("do not wrap before first row", first.Regex, true, IntPtr.Zero);
        AssertTarget("do not wrap after last available button", fourth.BranchAction, false, IntPtr.Zero);
        AssertTarget("do not wrap after last field", empty.Edit, false, IntPtr.Zero);

        AssertEqual(
            "do not consume a shortcut from outside the branch rows",
            Find(new IntPtr(900), false, out _),
            false);
        AssertEqual("missing handles cannot be a source", Find(IntPtr.Zero, false, out _), false);

        AssertTarget("right from visibility reaches detach", first.InputVisibility, false, first.BranchAction, horizontally: true);
        AssertTarget("left from move reaches edit", first.MoveUp, true, first.Edit, horizontally: true);
        AssertTarget("skip hidden and missing buttons to the left", third.Edit, true, IntPtr.Zero, horizontally: true);
        AssertTarget("skip disabled Regex to the right", third.MoveUp, false, third.IgnoreCase, horizontally: true);
        AssertTarget("skip disabled Regex to the left", third.IgnoreCase, true, third.MoveUp, horizontally: true);
        AssertTarget("skip missing move on empty row", empty.Edit, false, empty.Regex, horizontally: true);
        AssertTarget("do not wrap horizontally", first.InvertMatch, false, IntPtr.Zero, horizontally: true);
        AssertEqual("horizontal shortcut outside Search is ignored", Find(new IntPtr(900), true, out _, horizontally: true), false);

        AssertEqual("leave populated edit from start", ViewerWindow.CanLeaveSearchEdit(0, 0, 5, true, false), true);
        AssertEqual("leave populated edit from end", ViewerWindow.CanLeaveSearchEdit(5, 5, 5, false, false), true);
        AssertEqual("caret at start cannot leave right", ViewerWindow.CanLeaveSearchEdit(0, 0, 5, false, false), false);
        AssertEqual("caret at end cannot leave left", ViewerWindow.CanLeaveSearchEdit(5, 5, 5, true, false), false);
        AssertEqual("caret inside text cannot leave left", ViewerWindow.CanLeaveSearchEdit(2, 2, 5, true, false), false);
        AssertEqual("caret inside text cannot leave right", ViewerWindow.CanLeaveSearchEdit(2, 2, 5, false, false), false);
        AssertEqual("selected text prevents leaving left", ViewerWindow.CanLeaveSearchEdit(0, 3, 5, true, false), false);
        AssertEqual("selected text prevents leaving right", ViewerWindow.CanLeaveSearchEdit(2, 5, 5, false, false), false);
        AssertEqual("leave empty edit left", ViewerWindow.CanLeaveSearchEdit(0, 0, 0, true, false), true);
        AssertEqual("leave empty edit right", ViewerWindow.CanLeaveSearchEdit(0, 0, 0, false, false), true);
        AssertEqual("repeat cannot leave start", ViewerWindow.CanLeaveSearchEdit(0, 0, 5, true, true), false);
        AssertEqual("repeat cannot leave end", ViewerWindow.CanLeaveSearchEdit(5, 5, 5, false, true), false);

        bool Find(IntPtr source, bool moveBackward, out IntPtr target, bool horizontally = false) =>
            ViewerWindow.TryGetSearchRowNavigationTarget(
                source,
                rows.Length,
                moveBackward,
                horizontally,
                row => rows[row],
                control => control != third.InputVisibility && control != third.Regex,
                out target);

        void AssertTarget(string label, IntPtr source, bool moveBackward, IntPtr expected, bool horizontally = false)
        {
            AssertEqual(label + " handles shortcut", Find(source, moveBackward, out IntPtr target, horizontally), true);
            AssertEqual(label, target, expected);
        }

        static SearchRowControls MakeRow(int start) => new(
            new IntPtr(start),
            new IntPtr(start + 1),
            new IntPtr(start + 2),
            new IntPtr(start + 3),
            new IntPtr(start + 4),
            new IntPtr(start + 5),
            new IntPtr(start + 6));
    }

    private static void RunManualSearchReordering()
    {
        ManualSearchMoveState f1 = SearchMoveState(
            "F1",
            useRegex: false,
            ignoreCase: false,
            invertMatch: false,
            showInputPane: true,
            customResultRatio: 0.10d);
        ManualSearchMoveState f2 = SearchMoveState(
            "F2",
            useRegex: true,
            ignoreCase: true,
            invertMatch: false,
            showInputPane: false,
            customResultRatio: 0.20d);
        ManualSearchMoveState f3 = SearchMoveState(
            "F3",
            useRegex: true,
            ignoreCase: false,
            invertMatch: true,
            showInputPane: true,
            customResultRatio: 0.70d);

        var moveSecond = new List<ManualSearchMoveState> { f1, f2, f3 };
        AssertEqual(
            "second manual search can move up",
            ViewerWindow.TryMoveManualSearchUp(moveSecond, searchIndex: 1, parserFilterCount: 0),
            true);
        AssertSequence(
            "moving F2 swaps it with F1",
            moveSecond.Select(state => state.Options.Query).ToArray(),
            "F2",
            "F1",
            "F3");
        AssertEqual("moving F2 preserves its complete state", moveSecond[0], f2);
        AssertEqual("moving F2 preserves F1 complete state", moveSecond[1], f1);

        var moveThird = new List<ManualSearchMoveState> { f1, f2, f3 };
        AssertEqual(
            "third manual search can move up",
            ViewerWindow.TryMoveManualSearchUp(moveThird, searchIndex: 2, parserFilterCount: 0),
            true);
        AssertSequence(
            "moving F3 swaps it with F2",
            moveThird.Select(state => state.Options.Query).ToArray(),
            "F1",
            "F3",
            "F2");
        AssertEqual("moving F3 preserves its complete state", moveThird[1], f3);
        AssertEqual("moving F3 preserves F2 complete state", moveThird[2], f2);

        ManualSearchMoveState p1 = SearchMoveState("P1", true, false, false, false, 0.10d);
        ManualSearchMoveState p2 = SearchMoveState("P2", true, false, false, false, 0.10d);
        var parserAndManual = new List<ManualSearchMoveState> { p1, p2, f1, f2 };
        AssertEqual(
            "first manual search cannot cross parser filters",
            ViewerWindow.TryMoveManualSearchUp(parserAndManual, searchIndex: 2, parserFilterCount: 2),
            false);
        AssertSequence(
            "parser filter order remains unchanged",
            parserAndManual.Select(state => state.Options.Query).ToArray(),
            "P1",
            "P2",
            "F1",
            "F2");
        AssertEqual(
            "later manual search moves within the manual block",
            ViewerWindow.TryMoveManualSearchUp(parserAndManual, searchIndex: 3, parserFilterCount: 2),
            true);
        AssertSequence(
            "manual reorder preserves parser prefix",
            parserAndManual.Select(state => state.Options.Query).ToArray(),
            "P1",
            "P2",
            "F2",
            "F1");

        AssertEqual(
            "first manual search has no move button",
            ViewerWindow.CalculateSearchMoveUpButtonWidth(0, 0, 3, availableWidth: 200),
            0);
        AssertEqual(
            "second manual search has a move button",
            ViewerWindow.CalculateSearchMoveUpButtonWidth(1, 0, 3, availableWidth: 200),
            24);
        AssertEqual(
            "trailing empty search has no move button",
            ViewerWindow.CalculateSearchMoveUpButtonWidth(3, 0, 3, availableWidth: 200),
            0);
        AssertEqual(
            "move button yields its space in a narrow row",
            ViewerWindow.CalculateSearchMoveUpButtonWidth(1, 0, 3, availableWidth: 28),
            0);
        AssertEqual(
            "search cannot move across a child split",
            ViewerWindow.GetManualSearchMoveUpTargetIndex(2, 0, 4, new[] { 2 }),
            -1);
        AssertEqual(
            "search can move before a later child split",
            ViewerWindow.GetManualSearchMoveUpTargetIndex(2, 0, 4, new[] { 3 }),
            1);
        AssertEqual(
            "manual active search can detach",
            ViewerWindow.CanDetachManualSearch(2, 1, 4, isParserFilter: false),
            true);
        AssertEqual(
            "parser filter cannot detach",
            ViewerWindow.CanDetachManualSearch(0, 1, 4, isParserFilter: true),
            false);
        AssertEqual(
            "active branch filter can detach",
            ViewerWindow.CanDetachManualSearch(
                2,
                1,
                4,
                isParserFilter: false),
            true);
        AssertEqual(
            "deeper suffix can create a nested branch",
            ViewerWindow.CanDetachManualSearch(
                3,
                1,
                4,
                isParserFilter: false),
            true);
        AssertEqual(
            "main first filter keeps detach action",
            ViewerWindow.UsesParentBranchAction(isRootBranch: true, searchIndex: 0),
            false);
        AssertEqual(
            "detached first filter uses parent action",
            ViewerWindow.UsesParentBranchAction(isRootBranch: false, searchIndex: 0),
            true);
        AssertEqual(
            "detached later filter keeps detach action",
            ViewerWindow.UsesParentBranchAction(isRootBranch: false, searchIndex: 1),
            false);
        AssertEqual(
            "stable search runtime can detach",
            ViewerWindow.IsSearchRuntimeBusyState(
                inProgress: false,
                appendPending: false,
                appendInProgress: false,
                waitingForPausedRequestId: 0,
                hasActiveCancellation: false),
            false);
        AssertEqual(
            "successful runtime is detachable",
            ViewerWindow.IsSearchRuntimeDetachableState(
                inProgress: false,
                appendPending: false,
                appendInProgress: false,
                waitingForPausedRequestId: 0,
                hasActiveCancellation: false,
                stale: false,
                errorText: string.Empty),
            true);
        AssertEqual(
            "runtime with Regex error cannot detach",
            ViewerWindow.IsSearchRuntimeDetachableState(
                inProgress: false,
                appendPending: false,
                appendInProgress: false,
                waitingForPausedRequestId: 0,
                hasActiveCancellation: false,
                stale: false,
                errorText: "Regex error"),
            false);
        AssertEqual(
            "stale runtime cannot detach",
            ViewerWindow.IsSearchRuntimeDetachableState(
                inProgress: false,
                appendPending: false,
                appendInProgress: false,
                waitingForPausedRequestId: 0,
                hasActiveCancellation: false,
                stale: true,
                errorText: "Filter stale"),
            false);
        var busyRuntimeStates = new[]
        {
            ("active search runtime blocks detach", true, false, false, 0L, false),
            ("pending append blocks detach", false, true, false, 0L, false),
            ("active append blocks detach", false, false, true, 0L, false),
            ("paused search transition blocks detach", false, false, false, 42L, false),
            ("active cancellation blocks detach", false, false, false, 0L, true)
        };
        foreach ((string name, bool inProgress, bool appendPending, bool appendInProgress,
            long waitingForPausedRequestId, bool hasActiveCancellation) in busyRuntimeStates)
        {
            AssertEqual(
                name,
                ViewerWindow.IsSearchRuntimeBusyState(
                    inProgress,
                    appendPending,
                    appendInProgress,
                    waitingForPausedRequestId,
                    hasActiveCancellation),
                true);
        }
        AssertEqual(
            "detached first input visibility button is hidden",
            ViewerWindow.ShouldShowDetachedInputVisibilityButton(0, 3),
            false);
        AssertEqual(
            "detached later input visibility button is shown",
            ViewerWindow.ShouldShowDetachedInputVisibilityButton(1, 3),
            true);
        AssertEqual(
            "detached trailing input visibility button is hidden",
            ViewerWindow.ShouldShowDetachedInputVisibilityButton(3, 3),
            false);
        AssertEqual(
            "detached window handles plain Tab",
            DetachedFilterWindow.IsTabNavigationMessage(
                message: NativeMethods.WM_KEYDOWN,
                wParam: new IntPtr(NativeMethods.VK_TAB),
                controlDown: false),
            true);
        AssertEqual(
            "detached window preserves Ctrl+Tab",
            DetachedFilterWindow.IsTabNavigationMessage(
                message: NativeMethods.WM_KEYDOWN,
                wParam: new IntPtr(NativeMethods.VK_TAB),
                controlDown: true),
            false);
        AssertEqual(
            "detached window ignores non-key messages with pointer-sized wParam",
            DetachedFilterWindow.IsTabNavigationMessage(
                message: NativeMethods.WM_COMMAND,
                wParam: new IntPtr(long.MaxValue),
                controlDown: false),
            false);
        IntPtr preferredDialogOwner = new(101);
        IntPtr fallbackDialogOwner = new(202);
        AssertEqual(
            "export keeps a valid detached owner",
            ViewerWindow.SelectAvailableDialogOwner(
                preferredDialogOwner,
                fallbackDialogOwner,
                hwnd => hwnd == preferredDialogOwner),
            preferredDialogOwner);
        AssertEqual(
            "export falls back after detached owner is destroyed",
            ViewerWindow.SelectAvailableDialogOwner(
                preferredDialogOwner,
                fallbackDialogOwner,
                hwnd => hwnd == fallbackDialogOwner),
            fallbackDialogOwner);
        AssertEqual(
            "export has no owner when both windows are destroyed",
            ViewerWindow.SelectAvailableDialogOwner(
                preferredDialogOwner,
                fallbackDialogOwner,
                _ => false),
            IntPtr.Zero);
        IntPtr[] searchTabOrder = ViewerWindow.CreateSearchLevelTabOrder(
            inputVisibilityButton: new IntPtr(1),
            detachButton: new IntPtr(2),
            searchEdit: new IntPtr(3),
            moveUpButton: new IntPtr(4),
            regexCheckbox: new IntPtr(5),
            ignoreCaseCheckbox: new IntPtr(6),
            invertMatchCheckbox: new IntPtr(7),
            resultsPane: new IntPtr(8));
        AssertEqual("search control tab order count", searchTabOrder.Length, 8);
        for (int i = 0; i < searchTabOrder.Length; i++)
        {
            AssertEqual(
                $"search control tab order [{i}]",
                searchTabOrder[i],
                new IntPtr(i + 1));
        }
        AssertEqual(
            "child uses levels before its split",
            ViewerWindow.BranchUsesLocalLevel(parentPrefixCount: 3, localLevelIndex: 2),
            true);
        AssertEqual(
            "child does not use level at its split",
            ViewerWindow.BranchUsesLocalLevel(parentPrefixCount: 2, localLevelIndex: 2),
            false);
        AssertEqual(
            "detach rebases dependent child prefix",
            ViewerWindow.RebaseChildPrefixAfterDetach(oldPrefixCount: 5, detachIndex: 2),
            3);
        AssertEqual(
            "reattach restores dependent child prefix",
            ViewerWindow.RebaseChildPrefixAfterReattach(childPrefixCount: 3, attachIndex: 2),
            5);
        AssertEqual(
            "empty parent action reattaches",
            ViewerWindow.GetBranchActionText(hasParentContinuation: false, parentIsRoot: false),
            "Reattach");
        AssertEqual(
            "root continuation action swaps with main",
            ViewerWindow.GetBranchActionText(hasParentContinuation: true, parentIsRoot: true),
            "Swap with main");
        AssertEqual(
            "nested continuation action swaps with parent",
            ViewerWindow.GetBranchActionText(hasParentContinuation: true, parentIsRoot: false),
            "Swap with parent");
    }

    private static void RunWindowHandleTargetResolution()
    {
        var target = new WindowHandleTargetFixture();
        GCHandle handle = GCHandle.Alloc(target);
        try
        {
            IntPtr pointer = GCHandle.ToIntPtr(handle);
            AssertEqual(
                "matching window handle target resolves",
                ReferenceEquals(WindowHandleTarget.Get<WindowHandleTargetFixture>(pointer), target),
                true);
            AssertEqual(
                "different window handle target returns null",
                WindowHandleTarget.Get<StringBuilder>(pointer) is null,
                true);
            AssertEqual(
                "zero window handle target returns null",
                WindowHandleTarget.Get<WindowHandleTargetFixture>(IntPtr.Zero) is null,
                true);
        }
        finally
        {
            handle.Free();
        }
    }

    private static void RunDetachedFilterBranches()
    {
        object common = new();
        object mainFirst = new();
        object mainSecond = new();
        var main = new List<object> { common, mainFirst, mainSecond };
        var detached = new List<object>();
        var secondDetached = new List<object>();

        ViewerWindow.DetachBranchSuffix(main, detached, startIndex: 1);
        AssertEqual("detach preserves common prefix", main.Count, 1);
        AssertEqual("detach keeps common identity", ReferenceEquals(main[0], common), true);
        AssertEqual("detach moves complete suffix", detached.Count, 2);
        AssertEqual("detach keeps first suffix identity", ReferenceEquals(detached[0], mainFirst), true);
        AssertEqual("detach keeps second suffix identity", ReferenceEquals(detached[1], mainSecond), true);

        object parallel = new();
        object parallelSecond = new();
        main.Add(parallel);
        main.Add(parallelSecond);
        ViewerWindow.DetachBranchSuffix(main, secondDetached, startIndex: 1);
        AssertEqual("second detach preserves common prefix", main.Count, 1);
        AssertEqual("second detach keeps its first identity", ReferenceEquals(secondDetached[0], parallel), true);
        AssertEqual("second detach keeps its second identity", ReferenceEquals(secondDetached[1], parallelSecond), true);
        AssertEqual("second detach leaves first branch unchanged", ReferenceEquals(detached[0], mainFirst), true);

        var nested = new List<object>();
        ViewerWindow.DetachBranchSuffix(detached, nested, startIndex: 1);
        AssertEqual("nested detach leaves its local prefix", ReferenceEquals(detached[0], mainFirst), true);
        AssertEqual("nested detach moves only its local suffix", ReferenceEquals(nested[0], mainSecond), true);
        ViewerWindow.ReattachBranchSuffix(detached, nested);
        AssertEqual("nested reattach restores its parent branch", ReferenceEquals(detached[1], mainSecond), true);

        object replacement = new();
        main.Add(replacement);
        ViewerWindow.SwapBranchSuffix(main, detached, commonPrefixCount: 1);
        AssertEqual("swap preserves common prefix", ReferenceEquals(main[0], common), true);
        AssertEqual("detached suffix becomes main", ReferenceEquals(main[1], mainFirst), true);
        AssertEqual("main suffix becomes detached", ReferenceEquals(detached[0], replacement), true);
        AssertEqual("swap leaves sibling branch unchanged", ReferenceEquals(secondDetached[0], parallel), true);

        ViewerWindow.SwapBranchSuffix(main, detached, commonPrefixCount: 1);
        AssertEqual("second swap restores main suffix", ReferenceEquals(main[1], replacement), true);
        AssertEqual("second swap restores detached suffix", ReferenceEquals(detached[0], mainFirst), true);

        main.RemoveAt(1);
        ViewerWindow.ReattachBranchSuffix(main, detached);
        AssertEqual("reattach empties detached list", detached.Count, 0);
        AssertEqual("reattach preserves first identity", ReferenceEquals(main[1], mainFirst), true);
        AssertEqual("reattach preserves second identity", ReferenceEquals(main[2], mainSecond), true);
    }

    private sealed class WindowHandleTargetFixture
    {
    }

    private static ManualSearchMoveState SearchMoveState(
        string query,
        bool useRegex,
        bool ignoreCase,
        bool invertMatch,
        bool showInputPane,
        double? customResultRatio) =>
        new(
            new SearchOptions(query, useRegex, ignoreCase, invertMatch),
            showInputPane,
            customResultRatio);

    private static void RunPanelDividerResize()
    {
        double[] startRatios = { 0.30d, 0.20d, 0.10d, 0.40d };
        AssertDividerPositions(
            "second divider moves left",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, 0.25d),
            0.15d,
            0.25d,
            0.40d);
        AssertDividerPositions(
            "second divider moves right",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, 0.75d),
            0.45d,
            0.75d,
            0.80d);
        AssertPanelRatios(
            "first divider preserves right proportions",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 0.20d, 0.30d, 0.10d, 0.40d }, 0, 0.40d),
            0.40d,
            0.225d,
            0.075d,
            0.30d);
        AssertPanelRatios(
            "last divider preserves left proportions",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 0.20d, 0.30d, 0.10d, 0.40d }, 2, 0.80d),
            0.26666666666666666d,
            0.40d,
            0.13333333333333333d,
            0.20d);
        AssertPanelRatios(
            "left endpoint collapses left panels",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, 0d),
            0d,
            0d,
            0.20d,
            0.80d);
        AssertPanelRatios(
            "right endpoint collapses right panels",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, 1d),
            0.60d,
            0.40d,
            0d,
            0d);
        AssertPanelRatios(
            "collapsed left side reopens evenly",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 0d, 0d, 0.40d, 0.60d }, 1, 0.20d),
            0.10d,
            0.10d,
            0.32d,
            0.48d);
        AssertPanelRatios(
            "collapsed right side reopens evenly",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 0.40d, 0.60d, 0d, 0d }, 1, 0.80d),
            0.32d,
            0.48d,
            0.10d,
            0.10d);
        AssertPanelRatios(
            "invalid ratios normalize before resize",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { double.NaN, -1d, 2d }, 1, 0.40d),
            0.20d,
            0.20d,
            0.60d);
        AssertPanelRatios(
            "invalid divider leaves normalized ratios unchanged",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 2d, 1d }, 3, 0.50d),
            0.50d,
            0.50d);
        AssertPanelRatios(
            "invalid target keeps the original divider",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, double.NaN),
            startRatios);
        AssertPanelRatios(
            "visible-only ratios exclude hidden panels",
            ViewerWindow.ResizePanelRatiosAtDivider(new[] { 0.25d, 0.75d }, 0, 0.40d),
            0.40d,
            0.60d);
        AssertPanelRatios(
            "minimum panel size clamps the left endpoint",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.25d, 0.25d, 0.25d, 0.25d },
                1,
                0d,
                0.10d),
            0.10d,
            0.10d,
            0.40d,
            0.40d);
        AssertPanelRatios(
            "minimum panel size clamps the right endpoint",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.25d, 0.25d, 0.25d, 0.25d },
                1,
                1d,
                0.10d),
            0.40d,
            0.40d,
            0.10d,
            0.10d);
        AssertPanelRatios(
            "minimum panel size applies to the first divider",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.25d, 0.25d, 0.25d, 0.25d },
                0,
                0d,
                0.10d),
            0.10d,
            0.30d,
            0.30d,
            0.30d);
        AssertPanelRatios(
            "minimum panel size applies to the last divider",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.25d, 0.25d, 0.25d, 0.25d },
                2,
                1d,
                0.10d),
            0.30d,
            0.30d,
            0.30d,
            0.10d);
        AssertPanelRatios(
            "panel at minimum does not block another lower panel",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.50d, 0.10d, 0.40d },
                0,
                0.70d,
                0.10d),
            0.70d,
            0.10d,
            0.20d);
        AssertPanelRatios(
            "divider stops only when all lower panels reach minimum",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.50d, 0.10d, 0.40d },
                0,
                1d,
                0.10d),
            0.80d,
            0.10d,
            0.10d);
        AssertPanelRatios(
            "lower panels freeze successively",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.30d, 0.10d, 0.15d, 0.45d },
                0,
                0.65d,
                0.10d),
            0.65d,
            0.10d,
            0.10d,
            0.15d);
        AssertPanelRatios(
            "upper panels use the same progressive minimum",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.40d, 0.10d, 0.50d },
                1,
                0.30d,
                0.10d),
            0.20d,
            0.10d,
            0.70d);
        AssertPanelRatios(
            "expanding side releases a panel from minimum",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.50d, 0.10d, 0.40d },
                0,
                0.40d,
                0.10d),
            0.40d,
            0.12d,
            0.48d);
        AssertPanelRatios(
            "main pane uses its smaller individual minimum",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.50d, 0.25d, 0.25d },
                0,
                0d,
                new[] { 0.05d, 0.10d, 0.10d }),
            0.05d,
            0.475d,
            0.475d);
        AssertPanelRatios(
            "different result minimums clamp independently",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0.50d, 0.25d, 0.25d },
                0,
                1d,
                new[] { 0.05d, 0.10d, 0.15d }),
            0.75d,
            0.10d,
            0.15d);
        AssertPanelRatios(
            "window resize redistributes panels that cross their minimum",
            ViewerWindow.ConstrainPanelRatiosToMinimums(
                new[] { 0.70d, 0.10d, 0.20d },
                new[] { 0.10d, 0.20d, 0.20d }),
            0.60d,
            0.20d,
            0.20d);
        AssertDividerPositions(
            "minimum does not change a valid proportional resize",
            ViewerWindow.ResizePanelRatiosAtDivider(startRatios, 1, 0.25d, 0.05d),
            0.15d,
            0.25d,
            0.40d);
        AssertPanelRatios(
            "undersized starting panel is restored to the minimum",
            ViewerWindow.ResizePanelRatiosAtDivider(
                new[] { 0d, 0.50d, 0.25d, 0.25d },
                1,
                0.30d,
                0.10d),
            0.10d,
            0.20d,
            0.35d,
            0.35d);
        AssertEqual(
            "empty panel ratios stay empty",
            ViewerWindow.ResizePanelRatiosAtDivider(Array.Empty<double>(), 0, 0.50d).Length,
            0);
    }

    private static void RunViewportMinimumHeight()
    {
        AssertEqual(
            "raw viewport needs one line",
            ViewportPaneWindow.CalculateRequiredClientHeightForOneDataLine(
                lineHeight: 16,
                hasHeader: false),
            16);
        AssertEqual(
            "tabular viewport needs header and one data line",
            ViewportPaneWindow.CalculateRequiredClientHeightForOneDataLine(
                lineHeight: 16,
                hasHeader: true),
            32);
        AssertEqual(
            "minimum includes the existing border and horizontal scrollbar",
            ViewportPaneWindow.CalculateMinimumOuterHeight(
                requiredClientHeight: 32,
                currentOuterHeight: 34,
                currentClientHeight: 15),
            51);
        AssertEqual(
            "minimum ignores invalid negative chrome",
            ViewportPaneWindow.CalculateMinimumOuterHeight(
                requiredClientHeight: 16,
                currentOuterHeight: 10,
                currentClientHeight: 12),
            16);
        AssertEqual(
            "hidden viewport keeps scrollbar and border fallback",
            ViewportPaneWindow.CalculateMinimumOuterHeight(
                requiredClientHeight: 32,
                currentOuterHeight: 0,
                currentClientHeight: 0,
                fallbackChromeHeight: 19),
            51);
    }

    private static void RunUndersizedVirtualLayout()
    {
        const int topBarHeight = 30;
        int fixedSearchHeight = ViewerWindow.CalculateSearchFixedAreaHeight(
            searchLevelCount: 3,
            visibleResultCount: 2);
        AssertEqual(
            "fixed search layout keeps three rows followed by status",
            fixedSearchHeight,
            100);

        int[] minimumPanelHeights = { 35, 51, 51 };
        int minimumClientHeight = ViewerWindow.CalculateMinimumLayoutClientHeight(
            topBarHeight,
            fixedSearchHeight,
            minimumPanelHeights);
        AssertEqual(
            "minimum client height includes fixed controls and every pane",
            minimumClientHeight,
            267);
        AssertEqual(
            "window above minimum uses its actual height",
            ViewerWindow.CalculateLayoutClientHeight(
                actualClientHeight: 320,
                minimumClientHeight),
            320);
        AssertEqual(
            "window below minimum keeps a virtual minimum-height canvas",
            ViewerWindow.CalculateLayoutClientHeight(
                actualClientHeight: 220,
                minimumClientHeight),
            minimumClientHeight);
        AssertEqual(
            "extreme window height still keeps the full virtual canvas",
            ViewerWindow.CalculateLayoutClientHeight(
                actualClientHeight: 0,
                minimumClientHeight),
            minimumClientHeight);
        AssertEqual(
            "virtual canvas leaves every pane at its minimum",
            minimumClientHeight - topBarHeight - fixedSearchHeight,
            137);
        AssertEqual(
            "manually hidden pane stays outside the virtual canvas",
            ViewerWindow.CalculateMinimumLayoutClientHeight(
                topBarHeight,
                fixedSearchHeight,
                minimumPanelHeights: new[] { 35, 51 }),
            216);

        const double combinedPanelMinimum = 137d;
        AssertPanelRatios(
            "panes remain at their individual minimums in the virtual canvas",
            ViewerWindow.ConstrainPanelRatiosToMinimums(
                new[] { 0.70d, 0.10d, 0.20d },
                new[]
                {
                    35d / combinedPanelMinimum,
                    51d / combinedPanelMinimum,
                    51d / combinedPanelMinimum
                }),
            35d / combinedPanelMinimum,
            51d / combinedPanelMinimum,
            51d / combinedPanelMinimum);

        AssertEqual(
            "dividers are disabled at the combined minimum",
            ViewerWindow.HasPanelResizeCapacity(
                availableHeight: (int)combinedPanelMinimum,
                minimumPanelHeights),
            false);
        AssertEqual(
            "dividers return after recovering spare height",
            ViewerWindow.HasPanelResizeCapacity(
                availableHeight: (int)combinedPanelMinimum + 1,
                minimumPanelHeights),
            true);

        double[] detachedRatios = { 0.70d, 0.10d, 0.20d };
        int[] detachedMinimumHeights = { 35, 51, 51 };
        int[] constrainedHeights = ViewerWindow.CalculateConstrainedPanelHeights(
            availableHeight: 137,
            detachedRatios,
            detachedMinimumHeights);
        AssertEqual("detached minimum-height allocation count", constrainedHeights.Length, 3);
        AssertEqual("detached first pane keeps minimum", constrainedHeights[0], 35);
        AssertEqual("detached second pane keeps minimum", constrainedHeights[1], 51);
        AssertEqual("detached third pane keeps minimum", constrainedHeights[2], 51);
        int[] expandedDetachedHeights = ViewerWindow.CalculateConstrainedPanelHeights(
            availableHeight: 200,
            detachedRatios,
            detachedMinimumHeights);
        AssertEqual(
            "detached expanded allocation preserves total height",
            expandedDetachedHeights.Sum(),
            200);
        for (int i = 0; i < expandedDetachedHeights.Length; i++)
        {
            AssertEqual(
                $"detached expanded pane {i} respects minimum",
                expandedDetachedHeights[i] >= detachedMinimumHeights[i],
                true);
        }
        AssertPanelRatios(
            "detached layout does not overwrite configured ratios",
            detachedRatios,
            0.70d,
            0.10d,
            0.20d);

        DetachedFilterLayoutBounds fittingDetachedLayout =
            DetachedFilterWindow.CalculateVirtualLayoutBounds(
                new NativeMethods.RECT { left = 0, top = 0, right = 900, bottom = 620 },
                minimumContentHeight: 400);
        AssertEqual(
            "fitting detached content uses available height before footer",
            fittingDetachedLayout.ContentRect.bottom,
            590);
        AssertEqual(
            "fitting detached footer remains at the physical bottom",
            fittingDetachedLayout.FooterRect.bottom,
            620);

        DetachedFilterLayoutBounds clippedDetachedLayout =
            DetachedFilterWindow.CalculateVirtualLayoutBounds(
                new NativeMethods.RECT { left = 0, top = 0, right = 900, bottom = 180 },
                minimumContentHeight: 400);
        AssertEqual(
            "small detached window keeps the virtual content minimum",
            clippedDetachedLayout.ContentRect.bottom,
            400);
        AssertEqual(
            "small detached footer follows the virtual canvas",
            clippedDetachedLayout.FooterRect.top,
            400);
        AssertEqual(
            "small detached footer may fall below the physical client",
            clippedDetachedLayout.FooterRect.bottom,
            430);

        NativeMethods.RECT physicalClient = new()
        {
            left = 0,
            top = 0,
            right = 900,
            bottom = 180
        };
        AssertEqual(
            "partially visible virtual control remains visible",
            ViewerWindow.RectIntersectsBounds(
                new NativeMethods.RECT { left = 4, top = 170, right = 896, bottom = 194 },
                physicalClient),
            true);
        AssertEqual(
            "control below the physical client is hidden",
            ViewerWindow.RectIntersectsBounds(
                new NativeMethods.RECT { left = 4, top = 180, right = 896, bottom = 204 },
                physicalClient),
            false);
        AssertEqual(
            "zero-sized control is hidden",
            ViewerWindow.RectIntersectsBounds(default, physicalClient),
            false);
        NativeMethods.RECT visibleOption = new()
        {
            left = 700,
            top = 20,
            right = 780,
            bottom = 44
        };
        AssertEqual(
            "search option is hidden when the search edit does not fit",
            ViewerWindow.ShouldShowControlWithinBounds(
                allowedByLayout: false,
                visibleOption,
                physicalClient),
            false);
        AssertEqual(
            "search option is shown when layout and client both allow it",
            ViewerWindow.ShouldShowControlWithinBounds(
                allowedByLayout: true,
                visibleOption,
                physicalClient),
            true);

        AssertEqual(
            "enabled result keeps its divider",
            ViewerWindow.GetSearchPanelDividerIndex(
                visibleSearchIndices: new[] { 0, 1 },
                includesMainPanel: true,
                searchResultIndex: 1),
            1);
        AssertEqual(
            "manually hidden result has no divider",
            ViewerWindow.GetSearchPanelDividerIndex(
                visibleSearchIndices: new[] { 0, 1 },
                includesMainPanel: true,
                searchResultIndex: 2),
            -1);
        AssertEqual(
            "first result without main has no upper divider",
            ViewerWindow.GetSearchPanelDividerIndex(
                visibleSearchIndices: new[] { 0, 1 },
                includesMainPanel: false,
                searchResultIndex: 0),
            -1);
        AssertEqual(
            "second result without main owns the internal divider",
            ViewerWindow.GetSearchPanelDividerIndex(
                visibleSearchIndices: new[] { 0, 1 },
                includesMainPanel: false,
                searchResultIndex: 1),
            0);
    }

    private static void AssertDividerPositions(
        string name,
        IReadOnlyList<double> panelRatios,
        params double[] expectedPositions)
    {
        AssertEqual(name + " panel count", panelRatios.Count, expectedPositions.Length + 1);
        double position = 0d;
        for (int i = 0; i < expectedPositions.Length; i++)
        {
            position += panelRatios[i];
            AssertNear(name + " divider " + i, position, expectedPositions[i], 0.000000001d);
        }
    }

    private static void AssertPanelRatios(
        string name,
        IReadOnlyList<double> actual,
        params double[] expected)
    {
        AssertEqual(name + " count", actual.Count, expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertNear(name + " [" + i + "]", actual[i], expected[i], 0.000000001d);
        }
    }

    private static void RunOutputExport(string tempRoot)
    {
        string parsedSourcePath = WriteLog(
            tempRoot,
            "output-export-source.log",
            "{\"Value\":\"first\"}\r\n{\"Value\":\"second\"}\r\n");
        DisplayParserRule parser = JsonParser("${Value}\nparsed");
        string parsedOutputPath = Path.Combine(tempRoot, "output-export-parsed.log");
        File.WriteAllText(parsedOutputPath, "old content", Encoding.UTF8);
        using (var source = new LogRecordSource(parsedSourcePath, Encoding.UTF8, 0, parser))
        {
            LogOutputExporter.SaveParsedLog(source, parsedOutputPath);
        }

        AssertUtf8Bom("parsed export BOM", parsedOutputPath);
        AssertEqual(
            "parsed export content",
            File.ReadAllText(parsedOutputPath, Encoding.UTF8),
            "first\nparsed\r\nsecond\nparsed");

        string longOriginalLine = new('x', ProjectedViewport.VisibleSegmentChars + 25);
        string originalSourcePath = WriteLog(tempRoot, "output-export-original.log", longOriginalLine + "\nsecond");
        string originalOutputPath = Path.Combine(tempRoot, "output-export-original-result.log");
        using (var source = new LogRecordSource(originalSourcePath, Encoding.UTF8, 0))
        {
            LogOutputExporter.SaveParsedLog(source, originalOutputPath);
        }

        AssertEqual(
            "original export normalizes record separators",
            File.ReadAllText(originalOutputPath, Encoding.UTF8),
            longOriginalLine + "\r\nsecond");

        string searchSourcePath = WriteLog(
            tempRoot,
            "output-export-search.log",
            "INFO code=10\r\nERROR\tcode=42\r\n");
        string searchOutputPath = Path.Combine(tempRoot, "output-export-search.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            searchSourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions(@"ERROR\tcode=(?<code>\d+)", UseRegex: true, IgnoreCase: false)))
        {
            LogOutputExporter.SaveSearchResults(source, searchOutputPath);
        }

        AssertUtf8Bom("search export BOM", searchOutputPath);
        AssertEqual(
            "search export content",
            File.ReadAllText(searchOutputPath, Encoding.UTF8),
            "Text\tcode\r\nERROR code=42\t42");

        string searchWithoutMetadataPath = Path.Combine(tempRoot, "output-export-search-no-metadata.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            searchSourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions(@"ERROR\tcode=(?<code>\d+)", UseRegex: true, IgnoreCase: false)))
        {
            LogOutputExporter.Save(
                source,
                searchWithoutMetadataPath,
                new LogExportOptions(LogExportFormat.Tsv, IncludeLineNumber: false, IncludeHeaders: false));
        }

        AssertEqual(
            "search export omits line number and headers",
            File.ReadAllText(searchWithoutMetadataPath, Encoding.UTF8),
            "ERROR code=42\t42");

        string searchWithoutTextPath = Path.Combine(tempRoot, "output-export-search-no-text.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            searchSourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions(@"ERROR\tcode=(?<code>\d+)", UseRegex: true, IgnoreCase: false)))
        {
            LogOutputExporter.Save(
                source,
                searchWithoutTextPath,
                new LogExportOptions(
                    LogExportFormat.Tsv,
                    IncludeLineNumber: true,
                    IncludeHeaders: true,
                    IncludeText: false));
        }

        AssertEqual(
            "search export can omit Text when captures exist",
            File.ReadAllText(searchWithoutTextPath, Encoding.UTF8),
            "#\tcode\r\n2\t42");

        string csvOutputPath = Path.Combine(tempRoot, "output-export-search.csv");
        var csvRecords = new[]
        {
            new LogViewportRecord(
                new LogRecordKey(0, 10),
                10,
                "value, \"quoted\"\nnext",
                "value, \"quoted\"\nnext",
                new[] { "7", "value, \"quoted\"\nnext", "caf\u00e9" })
        };
        using (var source = new CountingRecordSource(csvRecords, new[] { "#", "Text", "capture" }))
        {
            LogOutputExporter.Save(
                source,
                csvOutputPath,
                new LogExportOptions(LogExportFormat.Csv, IncludeLineNumber: true, IncludeHeaders: true));
        }

        AssertEqual(
            "CSV export quotes delimiters quotes and newlines",
            File.ReadAllText(csvOutputPath, Encoding.UTF8),
            "#,Text,capture\r\n7,\"value, \"\"quoted\"\"\nnext\",caf\u00e9");

        string viewerCsvPath = Path.Combine(tempRoot, "output-export-viewer.csv");
        using (var source = new CountingRecordSource(
            new[]
            {
                new LogViewportRecord(
                    new LogRecordKey(0, 10),
                    10,
                    "alpha,beta",
                    "alpha,beta")
            }))
        {
            LogOutputExporter.Save(
                source,
                viewerCsvPath,
                new LogExportOptions(LogExportFormat.Csv, IncludeLineNumber: false, IncludeHeaders: false));
        }

        AssertEqual(
            "viewer CSV export omits header",
            File.ReadAllText(viewerCsvPath, Encoding.UTF8),
            "\"alpha,beta\"");

        string viewerTsvPath = Path.Combine(tempRoot, "output-export-viewer.tsv");
        using (var source = new CountingRecordSource(
            new[]
            {
                new LogViewportRecord(
                    new LogRecordKey(0, 10),
                    10,
                    "alpha\tbeta",
                    "alpha\tbeta")
            }))
        {
            LogOutputExporter.Save(
                source,
                viewerTsvPath,
                new LogExportOptions(LogExportFormat.Tsv, IncludeLineNumber: false, IncludeHeaders: false));
        }

        AssertEqual(
            "viewer TSV export omits header",
            File.ReadAllText(viewerTsvPath, Encoding.UTF8),
            "alpha beta");
        AssertEqual(
            "Text disables line number option",
            ExportOptionsWindow.IsLineNumberOptionEnabled(LogExportFormat.Text, supportsLineNumber: true),
            false);
        AssertEqual(
            "viewer disables line number option",
            ExportOptionsWindow.IsLineNumberOptionEnabled(LogExportFormat.Csv, supportsLineNumber: false),
            false);
        AssertEqual(
            "search enables line number option",
            ExportOptionsWindow.IsLineNumberOptionEnabled(LogExportFormat.Tsv, supportsLineNumber: true),
            true);
        AssertEqual(
            "line number defaults to excluded",
            ExportOptionsWindow.DefaultIncludeLineNumber,
            false);
        AssertEqual(
            "Text disables headers option",
            ExportOptionsWindow.IsHeadersOptionEnabled(LogExportFormat.Text, supportsHeaders: true),
            false);
        AssertEqual(
            "viewer disables headers option",
            ExportOptionsWindow.IsHeadersOptionEnabled(LogExportFormat.Csv, supportsHeaders: false),
            false);
        AssertEqual(
            "search enables headers option",
            ExportOptionsWindow.IsHeadersOptionEnabled(LogExportFormat.Csv, supportsHeaders: true),
            true);
        AssertEqual(
            "viewer requires Text",
            ExportOptionsWindow.IsTextOptionEnabled(LogExportFormat.Csv, supportsTextExclusion: false),
            false);
        AssertEqual(
            "search with groups can omit Text",
            ExportOptionsWindow.IsTextOptionEnabled(LogExportFormat.Csv, supportsTextExclusion: true),
            true);

        (
            bool viewerLineNumberEnabled,
            bool viewerLineNumberChecked,
            bool viewerTextEnabled,
            bool viewerTextChecked,
            bool viewerHeadersEnabled,
            bool viewerHeadersChecked) = ExportOptionsWindow.ResolveOptionState(
                LogExportFormat.Csv,
                supportsLineNumber: false,
                supportsHeaders: false,
                supportsTextExclusion: false,
                includeLineNumberPreference: true,
                includeTextPreference: false,
                includeHeadersPreference: false);
        AssertEqual("viewer line number remains disabled", viewerLineNumberEnabled, false);
        AssertEqual("viewer line number is unchecked", viewerLineNumberChecked, false);
        AssertEqual("viewer Text option remains disabled", viewerTextEnabled, false);
        AssertEqual("viewer Text remains included", viewerTextChecked, true);
        AssertEqual("viewer headers remain disabled", viewerHeadersEnabled, false);
        AssertEqual("viewer headers are unchecked", viewerHeadersChecked, false);

        (
            bool searchLineNumberEnabled,
            bool searchLineNumberChecked,
            bool searchTextEnabled,
            bool searchTextChecked,
            bool searchHeadersEnabled,
            bool searchHeadersChecked) = ExportOptionsWindow.ResolveOptionState(
                LogExportFormat.Csv,
                supportsLineNumber: true,
                supportsHeaders: true,
                supportsTextExclusion: true,
                includeLineNumberPreference: ExportOptionsWindow.DefaultIncludeLineNumber,
                includeTextPreference: false,
                includeHeadersPreference: false);
        AssertEqual("search line number option is enabled", searchLineNumberEnabled, true);
        AssertEqual("search line number defaults to unchecked", searchLineNumberChecked, false);
        AssertEqual("search Text option is enabled", searchTextEnabled, true);
        AssertEqual("search Text preference is preserved", searchTextChecked, false);
        AssertEqual("search headers are enabled", searchHeadersEnabled, true);
        AssertEqual("search header preference is preserved", searchHeadersChecked, false);

        string emptyOutputPath = Path.Combine(tempRoot, "output-export-empty.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            searchSourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions("missing", UseRegex: false, IgnoreCase: false)))
        {
            LogOutputExporter.SaveSearchResults(source, emptyOutputPath);
        }

        AssertEqual(
            "empty search export keeps headers",
            File.ReadAllText(emptyOutputPath, Encoding.UTF8),
            "Text");

        string emptyWithoutHeadersPath = Path.Combine(tempRoot, "output-export-empty-no-headers.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            searchSourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions("missing", UseRegex: false, IgnoreCase: false)))
        {
            LogOutputExporter.Save(
                source,
                emptyWithoutHeadersPath,
                new LogExportOptions(LogExportFormat.Tsv, IncludeLineNumber: false, IncludeHeaders: false));
        }

        AssertEqual(
            "empty configured export can omit headers",
            File.ReadAllText(emptyWithoutHeadersPath, Encoding.UTF8),
            string.Empty);

        string deletedEmptySourcePath = WriteLog(
            tempRoot,
            "output-export-deleted-empty-source.log",
            "present\r\n");
        string deletedEmptyOutputPath = Path.Combine(tempRoot, "output-export-deleted-empty.tsv");
        using (FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            deletedEmptySourcePath,
            Encoding.UTF8,
            0,
            new SearchOptions("missing", UseRegex: false, IgnoreCase: false)))
        {
            File.Delete(deletedEmptySourcePath);
            LogOutputExporter.SaveSearchResults(source, deletedEmptyOutputPath);
        }

        AssertEqual(
            "empty search export skips deleted source",
            File.ReadAllText(deletedEmptyOutputPath, Encoding.UTF8),
            "Text");
        AssertEqual(
            "output export leaves no temporary files",
            Directory.GetFiles(tempRoot, ".*.tmp").Length,
            0);
    }

    private static void AssertUtf8Bom(string name, string path)
    {
        byte[] content = File.ReadAllBytes(path);
        bool hasBom = content.Length >= 3 && content[0] == 0xEF && content[1] == 0xBB && content[2] == 0xBF;
        AssertEqual(name, hasBom, true);
    }

    private static void RunCombinedParserProjection(string tempRoot)
    {
        string firstLine = "a[0]: {\"Level\":\"Inf\r\n";
        string path = WriteLog(
            tempRoot,
            "combined-parser.log",
            firstLine +
            "a[1]: o\",\"Message\":\"run\r\n" +
            "a[2]: ning\"}\r\n" +
            "plain\r\n");
        DisplayParserRule parser = new()
        {
            Name = "combined",
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.Regex,
                    Rule = @": (?<json>.*)",
                    Template = "${json}"
                },
                new()
                {
                    Mode = DisplayParserMode.Json,
                    Rule = "${upper:Level} - ${Message}"
                }
            }
        };

        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0, parser), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 4);
        AssertSequence("combined parser records", viewport.CurrentRows, "INFO - running", "plain");

        viewport.ReadFromOffset(Encoding.UTF8.GetByteCount(firstLine), 2);
        AssertSequence(
            "combined parser does not backscan from continuation",
            viewport.CurrentRows,
            "o\",\"Message\":\"run",
            "ning\"}");

        viewport.ReadPrevious(1);
        AssertSequence(
            "combined parser reparses when start scrolls into view",
            viewport.CurrentRows,
            "INFO - running",
            "plain");

        string firstFragment = "a[0]: {\"Level\":\"Inf\r\n";
        string secondFragment = "a[1]: o\",\"Message\":\"run\r\n";
        string thirdFragment = "a[2]: ning \r\n";
        string fourthFragment = "a[3]: done\"}\r\n";
        string splitPath = WriteLog(
            tempRoot,
            "combined-parser-group-start.log",
            firstFragment +
            secondFragment +
            thirdFragment +
            fourthFragment +
            "plain\r\n");
        long fourthOffset =
            Encoding.UTF8.GetByteCount(firstFragment) +
            Encoding.UTF8.GetByteCount(secondFragment) +
            Encoding.UTF8.GetByteCount(thirdFragment);
        using var splitViewport = new ProjectedViewport(new LogRecordSource(splitPath, Encoding.UTF8, 0, parser), wrapLongLines: true);
        splitViewport.ReadFromOffset(fourthOffset, 2);
        AssertSequence(
            "combined parser starts on final continuation",
            splitViewport.CurrentRows,
            "done\"}",
            "plain");

        splitViewport.ReadPrevious(2);
        AssertSequence(
            "combined parser reparses from group start",
            splitViewport.CurrentRows,
            "INFO - running done",
            "plain");
    }

    private static void RunMainProjection(string tempRoot)
    {
        string first = new('a', ProjectedViewport.VisibleSegmentChars + 3);
        string parsed = first + "\r\n\nend";
        string path = WriteLog(tempRoot, "main-projection.log", "{\"First\":\"" + first + "\",\"Last\":\"end\"}\r\n");
        DisplayParserRule parser = JsonParser("${First}\r\n\n${Last}");

        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0, parser), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 10);

        AssertEqual("main projection is not a grid", viewport is IColumnViewportReader, false);
        using IViewportReader mainWorker = viewport.CloneForWorker();
        AssertEqual("main worker is not a grid", mainWorker is IColumnViewportReader, false);
        AssertEqual("main projected row count", viewport.CurrentRows.Count, 4);
        AssertEqual("main first segment length", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("main second segment", viewport.CurrentRows[1], "aaa");
        AssertEqual("main empty explicit row", viewport.CurrentRows[2], string.Empty);
        AssertEqual("main final explicit row", viewport.CurrentRows[3], "end");

        IReadOnlyList<ViewportHighlightGroup> groups = viewport.ReadCurrentHighlightGroups();
        AssertEqual("main highlight group count", groups.Count, 1);
        AssertEqual("main highlight logical text", groups[0].Text, parsed);
        AssertEqual("main shared highlight key", viewport.CurrentHighlightGroupKeys[0], viewport.CurrentHighlightGroupKeys[3]);

        ViewportTextSegmentKey secondKey = viewport.CurrentTextSegmentKeys[1];
        AssertEqual("main second text segment index", secondKey.SegmentIndex, 1);
        AssertEqual("main text context available", viewport.TryReadTextSelectionContext(secondKey, out ViewportTextSelectionContext context), true);
        AssertEqual("main text context", context.Text, parsed);
        AssertEqual("main text segment count", context.Segments.Count, 4);
        AssertEqual("main second text start", context.Segments[1].Start, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("main empty text start", context.Segments[2].Start, first.Length + 2);

        IReadOnlyList<ViewportSelectedRow> copied = viewport.ReadSelectedRows(
            selectAll: true,
            Array.Empty<ViewportRowSelectionRange>(),
            Array.Empty<ViewportRowSelectionKey>());
        AssertEqual("main copy record count", copied.Count, 1);
        AssertEqual("main copy preserves parser newlines", copied[0].Text, parsed);
    }

    private static void RunMemoryProjection()
    {
        string longValue = new('m', ProjectedViewport.VisibleSegmentChars + 5);
        const string secondLine = "match ç";
        string text = longValue + "\r\n" + secondLine + "\r\n";
        LogContentSource content = LogContentSource.FromMemory("Pasted text", CreateUtf8BomContent(text));
        DetectedEncodingInfo detected = LogEncodingDetector.DetectEncoding(content);

        using (var viewport = new ProjectedViewport(
            new LogRecordSource(content, detected.Encoding, detected.DataOffset),
            wrapLongLines: true))
        {
            viewport.ReadFromPercentage(0d, 4);
            AssertEqual("memory projection first segment", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
            AssertEqual("memory projection wrapped tail", viewport.CurrentRows[1], "mmmmm");
            AssertEqual("memory projection unicode", viewport.CurrentRows[2], secondLine);
        }

        using FilteredLogRecordSource filtered = LogSearchBuilder.BuildFilteredReader(
            content,
            detected.Encoding,
            detected.DataOffset,
            new SearchOptions("match", UseRegex: false, IgnoreCase: false));
        using var searchViewport = new FilteredProjectedViewport(filtered.CloneForWorker());
        searchViewport.ReadFromPercentage(0d, 2);
        AssertSequence("memory search projection", searchViewport.CurrentRows, secondLine);
    }

    private static void RunMemoryContentEditing()
    {
        LogContentSource empty = LogContentSource.FromMemory("Untitled", Array.Empty<byte>());
        DetectedEncodingInfo emptyDetected = LogEncodingDetector.DetectEncoding(empty);
        byte[] initialized = MemoryContentEditor.Append(empty, emptyDetected, "início");
        LogContentSource initializedSource = LogContentSource.FromMemory("Untitled", initialized);
        DetectedEncodingInfo initializedDetected = LogEncodingDetector.DetectEncoding(initializedSource);
        AssertEqual("empty append initializes UTF-8", initializedDetected.Kind, LogEncodingKind.Utf8);
        AssertEqual("empty append preserves Unicode", DecodeContent(initialized, initializedDetected), "início");

        LogContentSource noTerminator = LogContentSource.FromMemory("Pasted text", CreateUtf8BomContent("alpha"));
        DetectedEncodingInfo utf8 = LogEncodingDetector.DetectEncoding(noTerminator);
        byte[] separated = MemoryContentEditor.Append(noTerminator, utf8, "beta");
        AssertEqual("append adds separator", DecodeContent(separated, utf8), "alpha\r\nbeta");
        AssertByteSequence(
            "append preserves BOM",
            separated[..Encoding.UTF8.GetPreamble().Length],
            Encoding.UTF8.GetPreamble());
        AssertMemoryEditUndo("undo append restores original without separator",
            noTerminator, separated, viewportOffset: 3, CreateUtf8BomContent("alpha"));
        AssertMemoryEditUndo("undo first append restores buffer without BOM",
            empty, initialized, viewportOffset: null, Array.Empty<byte>());

        LogContentSource trailingBreak = LogContentSource.FromMemory("Pasted text", CreateUtf8BomContent("alpha\n"));
        byte[] afterTrailingBreak = MemoryContentEditor.Append(
            trailingBreak,
            LogEncodingDetector.DetectEncoding(trailingBreak),
            "beta");
        AssertEqual("append reuses trailing break", DecodeContent(afterTrailingBreak, utf8), "alpha\nbeta");

        LogContentSource leadingBreak = LogContentSource.FromMemory("Pasted text", CreateUtf8BomContent("alpha"));
        byte[] beforeLeadingBreak = MemoryContentEditor.Append(
            leadingBreak,
            LogEncodingDetector.DetectEncoding(leadingBreak),
            "\nbeta");
        AssertEqual("append reuses leading break", DecodeContent(beforeLeadingBreak, utf8), "alpha\nbeta");

        const string mixedLines = "one\r\ntwo\nthree\rfour";
        LogContentSource mixedSource = LogContentSource.FromMemory("Pasted text", CreateUtf8BomContent(mixedLines));
        DetectedEncodingInfo mixedDetected = LogEncodingDetector.DetectEncoding(mixedSource);
        ViewportRowSelectionKey two = new(8, 11, 0);
        ViewportRowSelectionKey duplicateTwo = new(8, 11, 1);
        ViewportRowSelectionKey three = new(12, 17, 0);
        MemoryContentEditResult middleDeleted = MemoryContentEditor.DeleteRows(
            mixedSource,
            mixedDetected,
            new[] { three, duplicateTwo, two },
            viewportOffset: 3);
        AssertEqual("delete merges records and terminators", DecodeContent(middleDeleted.Content, mixedDetected), "one\r\nfour");
        AssertEqual("delete anchor", middleDeleted.AnchorOffset, 8L);
        AssertEqual("delete preserves visible row", middleDeleted.ViewportOffset, 3L);
        AssertMemoryEditUndo("undo some deleted rows restores mixed line endings",
            mixedSource, middleDeleted.Content, viewportOffset: 18, CreateUtf8BomContent(mixedLines));

        LogContentSource reducedSource = LogContentSource.FromMemory(mixedSource.DisplayName, middleDeleted.Content);
        byte[] appendedAfterDelete = MemoryContentEditor.Append(reducedSource, mixedDetected, "added");
        AssertMemoryEditUndo("undo append after delete restores only the reduced content",
            reducedSource, appendedAfterDelete, viewportOffset: middleDeleted.ViewportOffset, middleDeleted.Content);

        byte[] unchanged = MemoryContentEditor.DeleteRows(
            mixedSource, mixedDetected, Array.Empty<ViewportRowSelectionKey>()).Content;
        AssertEqual("no-op deletion does not create an undo point",
            MemoryContentUndoPoint.Capture(mixedSource, unchanged, viewportOffset: null), null);
        AssertEqual("file-backed source cannot create an undo point",
            MemoryContentUndoPoint.Capture(LogContentSource.FromFile("unused.log"), unchanged, viewportOffset: null), null);

        MemoryContentEditResult removedBeforeViewport = MemoryContentEditor.DeleteRows(
            mixedSource,
            mixedDetected,
            new[] { new ViewportRowSelectionKey(3, 6, 0) },
            viewportOffset: 18);
        AssertEqual("delete remaps visible row after earlier removal", removedBeforeViewport.ViewportOffset, 13L);

        MemoryContentEditResult removedViewport = MemoryContentEditor.DeleteRows(
            mixedSource,
            mixedDetected,
            new[]
            {
                new ViewportRowSelectionKey(3, 6, 0),
                three
            },
            viewportOffset: 12);
        AssertEqual("delete falls back when visible row is removed", removedViewport.ViewportOffset, 3L);

        MemoryContentEditResult edgesDeleted = MemoryContentEditor.DeleteRows(
            mixedSource,
            mixedDetected,
            new[]
            {
                new ViewportRowSelectionKey(3, 6, 0),
                new ViewportRowSelectionKey(18, 22, 0)
            });
        AssertEqual("delete noncontiguous first and last", DecodeContent(edgesDeleted.Content, mixedDetected), "two\nthree\r");

        MemoryContentEditResult allDeleted = MemoryContentEditor.DeleteRows(
            mixedSource,
            mixedDetected,
            new[]
            {
                new ViewportRowSelectionKey(3, 6, 0),
                two,
                three,
                new ViewportRowSelectionKey(18, 22, 0)
            });
        AssertEqual("delete all keeps only BOM", allDeleted.Content.Length, Encoding.UTF8.GetPreamble().Length);
        AssertEqual("delete all has no text", DecodeContent(allDeleted.Content, mixedDetected), string.Empty);
        AssertMemoryEditUndo("undo delete all restores BOM, empty boundaries and final line",
            mixedSource, allDeleted.Content, viewportOffset: 8, CreateUtf8BomContent(mixedLines));

        Encoding utf16 = Encoding.Unicode;
        byte[] utf16Preamble = utf16.GetPreamble();
        byte[] utf16Payload = utf16.GetBytes("first\r\nsecond");
        byte[] utf16Content = new byte[utf16Preamble.Length + utf16Payload.Length];
        Buffer.BlockCopy(utf16Preamble, 0, utf16Content, 0, utf16Preamble.Length);
        Buffer.BlockCopy(utf16Payload, 0, utf16Content, utf16Preamble.Length, utf16Payload.Length);
        LogContentSource utf16Source = LogContentSource.FromMemory("Pasted text", utf16Content);
        DetectedEncodingInfo utf16Detected = LogEncodingDetector.DetectEncoding(utf16Source);
        long firstEnd = utf16Detected.DataOffset + utf16.GetByteCount("first");
        MemoryContentEditResult utf16Deleted = MemoryContentEditor.DeleteRows(
            utf16Source,
            utf16Detected,
            new[] { new ViewportRowSelectionKey(utf16Detected.DataOffset, firstEnd, 0) });
        AssertEqual("delete UTF-16 row", DecodeContent(utf16Deleted.Content, utf16Detected), "second");
        AssertMemoryEditUndo("undo restores UTF-16 bytes",
            utf16Source, utf16Deleted.Content, viewportOffset: utf16Detected.DataOffset, utf16Content);

        LogContentSource parsedSource = LogContentSource.FromMemory(
            "Pasted text",
            CreateUtf8BomContent("alpha|beta\r\nkeep\r\n"));
        DetectedEncodingInfo parsedDetected = LogEncodingDetector.DetectEncoding(parsedSource);
        var multilineParser = new DisplayParserRule
        {
            Name = "multiline-output",
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.RegexReplace,
                    Rule = "\\|",
                    Template = "\\n"
                }
            }
        };
        using (var parsedViewport = new ProjectedViewport(
            new LogRecordSource(parsedSource, parsedDetected.Encoding, parsedDetected.DataOffset, multilineParser),
            wrapLongLines: true))
        {
            parsedViewport.ReadFromPercentage(0d, 3);
            AssertSequence("parser output rows before delete", parsedViewport.CurrentRows, "alpha", "beta", "keep");
            ViewportRowSelectionKey generatedRow = parsedViewport.CurrentRowSelectionKeys[1];
            IReadOnlyList<ViewportRowSelectionKey> sourceRows = parsedViewport.ReadSelectedRowKeys(
                selectAll: false,
                new[] { new ViewportRowSelectionRange(generatedRow, generatedRow) },
                Array.Empty<ViewportRowSelectionKey>());
            MemoryContentEditResult parsedDeleted = MemoryContentEditor.DeleteRows(
                parsedSource,
                parsedDetected,
                sourceRows);
            AssertEqual("delete parser-generated row removes source record", DecodeContent(parsedDeleted.Content, parsedDetected), "keep\r\n");
            AssertMemoryEditUndo("undo restores the entire record behind a parser-generated row",
                parsedSource, parsedDeleted.Content, viewportOffset: parsedDetected.DataOffset, CreateUtf8BomContent("alpha|beta\r\nkeep\r\n"));
        }

        LogContentSource jsonSource = LogContentSource.FromMemory(
            "Pasted text",
            CreateUtf8BomContent("{\r\n\"value\":\"joined\"\r\n}\r\nkeep\r\n"));
        DetectedEncodingInfo jsonDetected = LogEncodingDetector.DetectEncoding(jsonSource);
        using var jsonViewport = new ProjectedViewport(
            new LogRecordSource(jsonSource, jsonDetected.Encoding, jsonDetected.DataOffset, JsonParser("${value}")),
            wrapLongLines: true);
        jsonViewport.ReadFromPercentage(0d, 2);
        AssertSequence("combined JSON rows before delete", jsonViewport.CurrentRows, "joined", "keep");
        ViewportRowSelectionKey combinedRecord = jsonViewport.CurrentRowSelectionKeys[0];
        MemoryContentEditResult jsonDeleted = MemoryContentEditor.DeleteRows(
            jsonSource,
            jsonDetected,
            new[] { combinedRecord });
        AssertEqual("delete combined JSON removes physical group", DecodeContent(jsonDeleted.Content, jsonDetected), "keep\r\n");
    }

    private static void AssertMemoryEditUndo(
        string label, LogContentSource source, byte[] editedContent, long? viewportOffset, byte[] expected)
    {
        MemoryContentUndoPoint undo = MemoryContentUndoPoint.Capture(source, editedContent, viewportOffset)
            ?? throw new InvalidOperationException(label + ": expected a memory undo point.");
        AssertEqual(label + " by reference", ReferenceEquals(undo.Source, source), true);
        AssertEqual(label + " at previous viewport offset", undo.ViewportOffset, viewportOffset);
        byte[] restored = new byte[checked((int)undo.Source.Length)];
        using Stream stream = undo.Source.OpenRead();
        stream.ReadExactly(restored);
        AssertByteSequence(label, restored, expected);
    }

    private static void RunPastedTextSerialization()
    {
        string[] samples =
        {
            string.Empty,
            "line-1\r\nlinha-ç\n終わり",
            new string('x', 1024 * 1024)
        };
        foreach (string sample in samples)
        {
            using var output = new MemoryStream();
            PastedTextWindowLauncher.WriteUtf8Async(output, sample, CancellationToken.None).GetAwaiter().GetResult();
            byte[] expected = CreateUtf8BomContent(sample);
            byte[] actual = output.ToArray();
            AssertByteSequence("pasted serialization", actual, expected);
        }

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        bool cancelled = false;
        try
        {
            using var output = new MemoryStream();
            PastedTextWindowLauncher.WriteUtf8Async(output, "cancel", cancellation.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        AssertEqual("pasted serialization cancellation", cancelled, true);
    }

    private static void RunPastedTextLaunchFailure()
    {
        string missingExecutable = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".exe");
        PastedTextLaunchResult failure = PastedTextWindowLauncher.LaunchAsync(
            missingExecutable,
            "--unused",
            "content",
            CancellationToken.None).GetAwaiter().GetResult();
        AssertEqual("pasted missing executable fails", failure.Success, false);
        AssertEqual("pasted missing executable is not cancellation", failure.Cancelled, false);
        AssertEqual("pasted missing executable has error", string.IsNullOrEmpty(failure.ErrorMessage), false);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        PastedTextLaunchResult cancelled = PastedTextWindowLauncher.LaunchAsync(
            missingExecutable,
            "--unused",
            "content",
            cancellation.Token).GetAwaiter().GetResult();
        AssertEqual("pasted cancelled launch", cancelled.Cancelled, true);
        AssertEqual("pasted cancelled launch has no process", cancelled.ProcessId, 0);
    }

    private static void RunPastedTextTransferState()
    {
        var beforeState = new PastedTextTransferState();
        using (var cancellation = new CancellationTokenSource())
        {
            bool terminated = false;
            bool inputClosed = false;
            using CancellationTokenRegistration registration = cancellation.Token.Register(() =>
                beforeState.Cancel(() => terminated = true));
            cancellation.Cancel();
            AssertThrowsCancellation(
                "paste cancellation before close",
                () => beforeState.Complete(() => inputClosed = true, cancellation.Token));
            AssertEqual("paste before close terminates", terminated, true);
            AssertEqual("paste before close keeps input open", inputClosed, false);
            AssertEqual("paste before close is incomplete", beforeState.IsCompleted, false);
        }

        var duringState = new PastedTextTransferState();
        using (var cancellation = new CancellationTokenSource())
        {
            bool terminated = false;
            bool inputClosed = false;
            using CancellationTokenRegistration registration = cancellation.Token.Register(() =>
                duringState.Cancel(() => terminated = true));
            AssertThrowsCancellation(
                "paste cancellation during close",
                () => duringState.Complete(
                    () =>
                    {
                        inputClosed = true;
                        cancellation.Cancel();
                    },
                    cancellation.Token));
            AssertEqual("paste during close closes input", inputClosed, true);
            AssertEqual("paste during close terminates", terminated, true);
            AssertEqual("paste during close is incomplete", duringState.IsCompleted, false);
        }

        var afterState = new PastedTextTransferState();
        using (var cancellation = new CancellationTokenSource())
        {
            bool terminated = false;
            using CancellationTokenRegistration registration = cancellation.Token.Register(() =>
                afterState.Cancel(() => terminated = true));
            afterState.Complete(() => { }, cancellation.Token);
            cancellation.Cancel();
            AssertEqual("paste after close is complete", afterState.IsCompleted, true);
            AssertEqual("paste after close does not terminate", terminated, false);
        }
    }

    private static void RunDroppedFileOpening(string tempRoot)
    {
        string dropRoot = Path.Combine(tempRoot, "dropped files ç");
        string directoryPath = Path.Combine(dropRoot, "directory");
        string firstPath = Path.Combine(dropRoot, "first file.log");
        string secondPath = Path.Combine(dropRoot, "segundo 終わり.log");
        string thirdPath = Path.Combine(dropRoot, "third.log");
        string missingPath = Path.Combine(dropRoot, "missing.log");
        Directory.CreateDirectory(directoryPath);
        File.WriteAllText(firstPath, "first");
        File.WriteAllText(secondPath, "second");
        File.WriteAllText(thirdPath, "third");

        var actions = new List<string>();
        IReadOnlyList<DroppedFileOpenFailure> noFileFailures = DroppedFileOpening.Open(
            Array.Empty<string>(),
            path =>
            {
                actions.Add("current:" + path);
                return null;
            },
            path =>
            {
                actions.Add("new:" + path);
                return null;
            });
        AssertEqual("empty drop has no actions", actions.Count, 0);
        AssertEqual("empty drop has no failures", noFileFailures.Count, 0);

        IReadOnlyList<DroppedFileOpenFailure> singleFileFailures = DroppedFileOpening.Open(
            new[] { firstPath },
            path =>
            {
                actions.Add("current:" + path);
                return null;
            },
            path =>
            {
                actions.Add("new:" + path);
                return null;
            });
        AssertSequence("single drop action", actions, "current:" + firstPath);
        AssertEqual("single drop has no failures", singleFileFailures.Count, 0);

        actions.Clear();
        IReadOnlyList<DroppedFileOpenFailure> multipleFileFailures = DroppedFileOpening.Open(
            new[] { missingPath, directoryPath, firstPath, secondPath, thirdPath },
            path =>
            {
                actions.Add("current:" + path);
                return null;
            },
            path =>
            {
                actions.Add("new:" + path);
                return null;
            });
        AssertSequence(
            "multiple drop actions",
            actions,
            "current:" + firstPath,
            "new:" + secondPath,
            "new:" + thirdPath);
        AssertEqual("multiple drop failure count", multipleFileFailures.Count, 2);
        AssertEqual("missing drop path", multipleFileFailures[0].Path, missingPath);
        AssertEqual("missing drop target", multipleFileFailures[0].Target, null);
        AssertEqual("missing drop error", multipleFileFailures[0].Message, "File not found.");
        AssertEqual("directory drop path", multipleFileFailures[1].Path, directoryPath);
        AssertEqual("directory drop target", multipleFileFailures[1].Target, null);
        AssertEqual("directory drop error", multipleFileFailures[1].Message, "Directories are not supported.");

        actions.Clear();
        IReadOnlyList<DroppedFileOpenFailure> actionFailures = DroppedFileOpening.Open(
            new[] { firstPath, secondPath, thirdPath },
            path =>
            {
                actions.Add("current:" + path);
                return "current failure";
            },
            path =>
            {
                actions.Add("new:" + path);
                return path == secondPath ? "new failure" : null;
            });
        AssertSequence(
            "failed drop continues",
            actions,
            "current:" + firstPath,
            "new:" + secondPath,
            "new:" + thirdPath);
        AssertEqual("drop action failure count", actionFailures.Count, 2);
        AssertEqual("current drop failure target", actionFailures[0].Target, DroppedFileOpenTarget.CurrentWindow);
        AssertEqual("new drop failure target", actionFailures[1].Target, DroppedFileOpenTarget.NewWindow);

        var startInfo = FileWindowLauncher.CreateStartInfo("C:\\Program Files\\LogBlade\\LogBlade.exe", secondPath);
        AssertEqual("drop launch executable", startInfo.FileName, "C:\\Program Files\\LogBlade\\LogBlade.exe");
        AssertEqual("drop launch shell execution", startInfo.UseShellExecute, false);
        AssertEqual("drop launch argument count", startInfo.ArgumentList.Count, 1);
        AssertEqual("drop launch preserves path", startInfo.ArgumentList[0], secondPath);

        string missingExecutable = Path.Combine(dropRoot, "missing-logblade.exe");
        FileWindowLaunchResult launchFailure = FileWindowLauncher.Launch(missingExecutable, firstPath);
        AssertEqual("drop missing executable fails", launchFailure.Success, false);
        AssertEqual("drop missing executable has no process", launchFailure.ProcessId, 0);
        AssertEqual("drop missing executable has error", string.IsNullOrEmpty(launchFailure.ErrorMessage), false);
    }

    private static void RunSearchProjection(string tempRoot)
    {
        string longValue = new('x', ProjectedViewport.VisibleSegmentChars + 100);
        string path = WriteLog(
            tempRoot,
            "search-projection.log",
            "{\"First\":\"" + longValue + "\",\"Second\":\"match\"}\r\n");
        DisplayParserRule parser = JsonParser("${First}\n${Second}");

        using FilteredLogRecordSource source = LogSearchBuilder.BuildFilteredReader(
            path,
            Encoding.UTF8,
            0,
            new SearchOptions("match", UseRegex: false, IgnoreCase: false),
            parser);
        using var viewport = new FilteredProjectedViewport(source.CloneForWorker());
        viewport.ReadFromPercentage(0d, 5);

        AssertEqual("search projection is a grid", viewport is IColumnViewportReader, true);
        using IViewportReader searchWorker = viewport.CloneForWorker();
        AssertEqual("search worker remains a grid", searchWorker is IColumnViewportReader, true);
        AssertEqual("search projected row count", viewport.CurrentRows.Count, 1);
        AssertEqual("search projected text", viewport.CurrentRows[0], "match");
        AssertEqual("search explicit selection index", viewport.CurrentRowSelectionKeys[0].SegmentIndex, 1);
        AssertEqual("search explicit text index", viewport.CurrentTextSegmentKeys[0].SegmentIndex, 1);
        AssertEqual(
            "search text context available",
            viewport.TryReadTextSelectionContext(viewport.CurrentTextSegmentKeys[0], out ViewportTextSelectionContext context),
            true);
        AssertEqual("search text context uses logical record", context.Text, longValue + "\nmatch");
        AssertEqual("search text context explicit rows", context.Segments.Count, 2);
        AssertEqual("search text context matching row", context.Segments[1].Key, viewport.CurrentTextSegmentKeys[0]);

        IReadOnlyList<ViewportHighlightGroup> groups = viewport.ReadCurrentHighlightGroups();
        AssertEqual("search highlight uses full logical text", groups[0].Text, longValue + "\nmatch");

        IReadOnlyList<ViewportSelectedRow> copied = viewport.ReadSelectedRows(
            selectAll: true,
            Array.Empty<ViewportRowSelectionRange>(),
            Array.Empty<ViewportRowSelectionKey>());
        AssertEqual("search copy only matched explicit row", copied[0].Text, "match");

        string rawLong = new string('q', ProjectedViewport.VisibleSegmentChars + 500) + "needle";
        string rawPath = WriteLog(tempRoot, "search-long-row.log", rawLong + "\r\n");
        using FilteredLogRecordSource rawSource = LogSearchBuilder.BuildFilteredReader(
            rawPath,
            Encoding.UTF8,
            0,
            new SearchOptions("needle", UseRegex: false, IgnoreCase: false));
        using var rawViewport = new FilteredProjectedViewport(rawSource.CloneForWorker());
        rawViewport.ReadFromPercentage(0d, 3);
        AssertEqual("search long row is not wrapped", rawViewport.CurrentRows.Count, 1);
        AssertEqual("search long row remains complete", rawViewport.CurrentRows[0], rawLong);

        string endPath = WriteLog(tempRoot, "search-end.log", "match-0\r\nmatch-1\r\nmatch-2\r\nmatch-3\r\n");
        using FilteredLogRecordSource endSource = LogSearchBuilder.BuildFilteredReader(
            endPath,
            Encoding.UTF8,
            0,
            new SearchOptions("match", UseRegex: false, IgnoreCase: false));
        using var endViewport = new FilteredProjectedViewport(endSource.CloneForWorker());
        endViewport.ReadFromPercentage(100d, 2);
        AssertSequence("search end includes final records", endViewport.CurrentRows, "match-2", "match-3");

        var percentageContent = new StringBuilder();
        for (int i = 0; i < 100; i++)
        {
            percentageContent.Append("match-").Append(i).Append("\r\n");
        }

        string percentagePath = WriteLog(tempRoot, "search-percentage.log", percentageContent.ToString());
        using FilteredLogRecordSource percentageSource = LogSearchBuilder.BuildFilteredReader(
            percentagePath,
            Encoding.UTF8,
            0,
            new SearchOptions("match", UseRegex: false, IgnoreCase: false));
        using var percentageViewport = new FilteredProjectedViewport(percentageSource.CloneForWorker());
        percentageViewport.ReadFromPercentage(50d, 20);
        AssertEqual("search percentage uses max top", percentageViewport.TopRowOrdinal, 40L);
        AssertNear("search percentage round trip", percentageViewport.ScrollPercentage, 50d, 0.0001d);
    }

    private static void RunRecordNavigation(string tempRoot)
    {
        string longLine = new('z', (ProjectedViewport.VisibleSegmentChars * 2) + 8);
        string path = WriteLog(tempRoot, "navigation.log", longLine + "\r\nlast\r\n");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0), wrapLongLines: true);

        viewport.ReadFromPercentage(0d, 2);
        AssertEqual("navigation initial first length", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation initial second length", viewport.CurrentRows[1].Length, ProjectedViewport.VisibleSegmentChars);

        viewport.ReadNext(1);
        AssertEqual("navigation inside record first length", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation inside record second tail", viewport.CurrentRows[1], "zzzzzzzz");

        viewport.ReadNext(1);
        AssertEqual("navigation crosses record first", viewport.CurrentRows[0], "zzzzzzzz");
        AssertEqual("navigation crosses record second", viewport.CurrentRows[1], "last");

        viewport.ReadPrevious(1);
        AssertEqual("navigation previous stays in logical record", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);

        viewport.ReadFromOffset(ProjectedViewport.VisibleSegmentChars + 20, 2);
        AssertEqual("navigation offset starts in middle segment", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation offset follows with tail", viewport.CurrentRows[1], "zzzzzzzz");

        viewport.ReadFromOffset(ProjectedViewport.VisibleSegmentChars, 2);
        AssertEqual("navigation exact boundary starts next segment", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation exact boundary follows with tail", viewport.CurrentRows[1], "zzzzzzzz");

        viewport.ReadFromPercentage(50d, 2);
        AssertEqual("navigation percentage starts in middle segment", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation percentage follows with tail", viewport.CurrentRows[1], "zzzzzzzz");

        viewport.ReadNext(2);
        viewport.ReadPrevious(3);
        AssertEqual("navigation page up clamps to first segment", viewport.CurrentRows[0].Length, ProjectedViewport.VisibleSegmentChars);
        AssertEqual("navigation page up keeps second segment", viewport.CurrentRows[1].Length, ProjectedViewport.VisibleSegmentChars);
    }

    private static void RunSelectionAcrossRecords(string tempRoot)
    {
        string wrapped = new string('w', ProjectedViewport.VisibleSegmentChars) + "tail";
        string path = WriteLog(tempRoot, "selection.log", wrapped + "\r\nline-1\r\nline-2\r\n");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 3);
        ViewportRowSelectionKey wrappedSegment = viewport.CurrentRowSelectionKeys[1];
        ViewportRowSelectionKey secondLine = viewport.CurrentRowSelectionKeys[2];

        IReadOnlyList<ViewportSelectedRow> wrappedRange = viewport.ReadSelectedRows(
            selectAll: false,
            new[] { new ViewportRowSelectionRange(wrappedSegment, secondLine) },
            Array.Empty<ViewportRowSelectionKey>());
        AssertSelectedRows("selection joins wrapped row", wrappedRange, wrapped, "line-1");

        viewport.ReadFromPercentage(100d, 2);
        ViewportRowSelectionKey last = viewport.CurrentRowSelectionKeys[1];
        IReadOnlyList<ViewportSelectedRow> fullRange = viewport.ReadSelectedRows(
            selectAll: false,
            new[] { new ViewportRowSelectionRange(wrappedSegment, last) },
            Array.Empty<ViewportRowSelectionKey>());
        AssertSelectedRows("selection spans unloaded records", fullRange, wrapped, "line-1", "line-2");

        IReadOnlyList<ViewportSelectedRow> excluded = viewport.ReadSelectedRows(
            selectAll: true,
            Array.Empty<ViewportRowSelectionRange>(),
            new[] { wrappedSegment });
        AssertSelectedRows("selection exclusion removes logical record", excluded, "line-1", "line-2");

        IReadOnlyList<ViewportRowSelectionKey> selectedKeys = viewport.ReadSelectedRowKeys(
            selectAll: false,
            new[] { new ViewportRowSelectionRange(wrappedSegment, last) },
            Array.Empty<ViewportRowSelectionKey>());
        AssertEqual("selection key count", selectedKeys.Count, 3);
        AssertEqual("selection key preserves first record", selectedKeys[0].StartOffset, wrappedSegment.StartOffset);
        AssertEqual("selection key preserves last record", selectedKeys[^1].StartOffset, last.StartOffset);

        string capturePath = WriteLog(tempRoot, "selection-captures.log", "aaabccc xx aabcc\r\nplain\r\n");
        using FilteredLogRecordSource captureSource = LogSearchBuilder.BuildFilteredReader(
            capturePath,
            Encoding.UTF8,
            0,
            new SearchOptions("(a+)b(c+)", UseRegex: true, IgnoreCase: false));
        using var captureViewport = new FilteredProjectedViewport(captureSource.CloneForWorker());
        IReadOnlyList<ViewportSelectedRow> captured = captureViewport.ReadSelectedRows(
            selectAll: true,
            Array.Empty<ViewportRowSelectionRange>(),
            Array.Empty<ViewportRowSelectionKey>());
        AssertEqual("selection capture row count", captured.Count, 1);
        AssertSequence(
            "selection capture cells",
            captured[0].Cells ?? Array.Empty<string>(),
            "aaabccc xx aabcc",
            "aaa",
            "ccc");
    }

    private static void RunLargeLineScrollbar(string tempRoot)
    {
        string longLine = new('x', ProjectedViewport.VisibleSegmentChars * 1000);
        string path = WriteLog(tempRoot, "large-line-scrollbar.log", longLine + "\r\nnext\r\n");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 20);
        AssertNear("large line initial percentage", viewport.ScrollPercentage, 0d, 0.0001d);

        viewport.ReadNext(1);
        double firstMovement = viewport.ScrollPercentage;
        AssertEqual("large line first movement advances percentage", firstMovement > 0d, true);
        AssertEqual("large line first movement keeps physical offset", viewport.TopOffset, 0L);

        viewport.ReadNext(499);
        int segmentIndex = viewport.CurrentTextSegmentKeys[0].SegmentIndex;
        double middlePercentage = viewport.ScrollPercentage;
        AssertEqual("large line middle segment", segmentIndex, 500);
        AssertEqual("large line middle percentage", middlePercentage > 49d && middlePercentage < 51d, true);

        viewport.ReadFromPercentage(middlePercentage, 20);
        AssertEqual("large line percentage round trip segment", viewport.CurrentTextSegmentKeys[0].SegmentIndex, segmentIndex);
        AssertNear("large line percentage round trip value", viewport.ScrollPercentage, middlePercentage, 0.0001d);

        viewport.ReadFromPercentage(100d, 20);
        AssertNear("large line end percentage", viewport.ScrollPercentage, 100d, 0.0001d);
        viewport.ReadNext(19);
        AssertEqual("large line transitions to next record", viewport.CurrentRows[0], "next");

        var resizeContent = new StringBuilder();
        for (int i = 0; i < 50; i++)
        {
            resizeContent.Append("line-").Append(i).Append("\r\n");
        }

        string resizePath = WriteLog(tempRoot, "viewport-resize.log", resizeContent.ToString());
        using var resizeViewport = new ProjectedViewport(
            new LogRecordSource(resizePath, Encoding.UTF8, 0),
            wrapLongLines: true);
        resizeViewport.ReadFromPercentage(0d, 10);
        AssertEqual("viewport initial height", resizeViewport.CurrentRows.Count, 10);
        resizeViewport.ReadFromPercentage(0d, 30);
        AssertEqual("viewport grows loaded window", resizeViewport.CurrentRows.Count, 30);
        AssertEqual("viewport grown final row", resizeViewport.CurrentRows[29], "line-29");
    }

    private static void RunParsedScrollbar(string tempRoot)
    {
        string generated = new('p', ProjectedViewport.VisibleSegmentChars * 100);
        string path = WriteLog(tempRoot, "parsed-scrollbar.log", "{\"Value\":\"x\"}\r\nnext\r\n");
        DisplayParserRule parser = JsonParser(generated + "${Value}");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0, parser), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 10);
        viewport.ReadNext(50);

        int segmentIndex = viewport.CurrentTextSegmentKeys[0].SegmentIndex;
        double percentage = viewport.ScrollPercentage;
        AssertEqual("parsed scrollbar segment", segmentIndex, 50);
        AssertEqual("parsed scrollbar percentage advances", percentage > 0d, true);
        viewport.ReadFromPercentage(percentage, 10);
        AssertEqual("parsed scrollbar round trip", viewport.CurrentTextSegmentKeys[0].SegmentIndex, segmentIndex);

        string fragment = new('j', ProjectedViewport.VisibleSegmentChars * 3);
        string firstHalf = fragment.Substring(0, fragment.Length / 2);
        string secondHalf = fragment.Substring(fragment.Length / 2);
        string combinedPath = WriteLog(
            tempRoot,
            "combined-parsed-scrollbar.log",
            "a[0]: {\"Value\":\"" + firstHalf + "\r\n" +
            "a[1]: " + secondHalf + "\"}\r\nnext\r\n");
        DisplayParserRule combinedParser = new()
        {
            Name = "combined-scroll",
            Stages = new List<DisplayParserStage>
            {
                new()
                {
                    Mode = DisplayParserMode.Regex,
                    Rule = @": (?<json>.*)",
                    Template = "${json}"
                },
                new()
                {
                    Mode = DisplayParserMode.Json,
                    Rule = "${Value}"
                }
            }
        };
        using var combinedViewport = new ProjectedViewport(
            new LogRecordSource(combinedPath, Encoding.UTF8, 0, combinedParser),
            wrapLongLines: true);
        combinedViewport.ReadFromPercentage(0d, 2);
        combinedViewport.ReadNext(1);
        int combinedSegment = combinedViewport.CurrentTextSegmentKeys[0].SegmentIndex;
        double combinedPercentage = combinedViewport.ScrollPercentage;
        combinedViewport.ReadFromPercentage(combinedPercentage, 2);
        AssertEqual("combined parser scrollbar round trip", combinedViewport.CurrentTextSegmentKeys[0].SegmentIndex, combinedSegment);
    }

    private static void RunEncodedScrollbarOffsets(string tempRoot)
    {
        string line = new string('a', ProjectedViewport.VisibleSegmentChars - 1) + "á" + new string('b', ProjectedViewport.VisibleSegmentChars);

        string utf8Path = Path.Combine(tempRoot, "scrollbar-utf8.log");
        File.WriteAllText(utf8Path, line + "\r\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        using (var utf8Viewport = new ProjectedViewport(
            new LogRecordSource(utf8Path, Encoding.UTF8, Encoding.UTF8.GetPreamble().Length),
            wrapLongLines: true))
        {
            long middleOfMultibyteCharacter = Encoding.UTF8.GetPreamble().Length + ProjectedViewport.VisibleSegmentChars;
            utf8Viewport.ReadFromOffset(middleOfMultibyteCharacter, 1);
            AssertEqual("utf8 partial character stays in prior segment", utf8Viewport.CurrentTextSegmentKeys[0].SegmentIndex, 0);

            long secondSegmentOffset = Encoding.UTF8.GetPreamble().Length + Encoding.UTF8.GetByteCount(line.AsSpan(0, ProjectedViewport.VisibleSegmentChars));
            utf8Viewport.ReadFromOffset(secondSegmentOffset, 1);
            AssertEqual("utf8 exact segment offset", utf8Viewport.CurrentTextSegmentKeys[0].SegmentIndex, 1);
            double percentage = utf8Viewport.ScrollPercentage;
            utf8Viewport.ReadFromPercentage(percentage, 1);
            AssertEqual("utf8 exact percentage round trip", utf8Viewport.CurrentTextSegmentKeys[0].SegmentIndex, 1);
        }

        string utf16Path = Path.Combine(tempRoot, "scrollbar-utf16.log");
        File.WriteAllText(utf16Path, line + "\r\n", new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        using var utf16Viewport = new ProjectedViewport(
            new LogRecordSource(utf16Path, Encoding.Unicode, Encoding.Unicode.GetPreamble().Length),
            wrapLongLines: true);
        long utf16SecondSegmentOffset = Encoding.Unicode.GetPreamble().Length + Encoding.Unicode.GetByteCount(line.AsSpan(0, ProjectedViewport.VisibleSegmentChars));
        utf16Viewport.ReadFromOffset(utf16SecondSegmentOffset, 1);
        AssertEqual("utf16 exact segment offset", utf16Viewport.CurrentTextSegmentKeys[0].SegmentIndex, 1);
        double utf16Percentage = utf16Viewport.ScrollPercentage;
        utf16Viewport.ReadFromPercentage(utf16Percentage, 1);
        AssertEqual("utf16 exact percentage round trip", utf16Viewport.CurrentTextSegmentKeys[0].SegmentIndex, 1);
    }

    private static void RunBatchedNavigation()
    {
        var records = new List<LogViewportRecord>();
        for (int i = 0; i < 40; i++)
        {
            records.Add(new LogViewportRecord(
                new LogRecordKey(i * 10, (i * 10) + 5),
                (i * 10) + 10,
                "row-" + i,
                "row-" + i));
        }

        var source = new CountingRecordSource(records);
        using var viewport = new ProjectedViewport(source, wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 10);

        source.ResetCalls();
        viewport.ReadNext(3);
        AssertEqual("batched wheel source calls", source.NextCalls, 1);
        AssertEqual("batched wheel source count", source.LastNextCount, 3);
        AssertEqual("batched wheel target", viewport.CurrentRows[0], "row-3");

        source.ResetCalls();
        viewport.ReadNext(10);
        AssertEqual("batched page down source calls", source.NextCalls, 1);
        AssertEqual("batched page down source count", source.LastNextCount, 10);
        AssertEqual("batched page down target", viewport.CurrentRows[0], "row-13");

        source.ResetCalls();
        viewport.ReadPrevious(10);
        AssertEqual("batched page up previous calls", source.PreviousCalls, 1);
        AssertEqual("batched page up total calls", source.PreviousCalls + source.NextCalls <= 2, true);
        AssertEqual("batched page up target", viewport.CurrentRows[0], "row-3");

        var searchSource = new CountingRecordSource(records);
        using var searchViewport = new ProjectedViewport(searchSource, wrapLongLines: false);
        searchViewport.ReadFromPercentage(0d, 10);
        searchSource.ResetCalls();
        searchViewport.ReadNext(10);
        AssertEqual("batched search page down calls", searchSource.NextCalls, 1);
        AssertEqual("batched search page down count", searchSource.LastNextCount, 10);

        string wrappedText = new('x', (ProjectedViewport.VisibleSegmentChars * 3) + 1);
        var wrappedSource = new CountingRecordSource(new[]
        {
            new LogViewportRecord(new LogRecordKey(0, wrappedText.Length), wrappedText.Length, wrappedText, wrappedText)
        });
        using var wrappedViewport = new ProjectedViewport(wrappedSource, wrapLongLines: true);
        wrappedViewport.ReadFromPercentage(0d, 2);
        wrappedSource.ResetCalls();
        wrappedViewport.ReadNext(1);
        AssertEqual("wrapped movement stays in projection", wrappedSource.NextCalls, 0);
        wrappedSource.ResetCalls();
        wrappedViewport.ReadPrevious(1);
        AssertEqual("wrapped reverse movement stays in projection", wrappedSource.PreviousCalls, 0);
    }

    private static void RunMixedWrappedBatchedNavigation()
    {
        int[] segmentCounts = { 3, 1, 4, 2, 3, 1, 4, 2, 3, 1, 4, 2 };
        const string labels = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var records = new List<LogViewportRecord>(segmentCounts.Length);
        int labelIndex = 0;
        for (int i = 0; i < segmentCounts.Length; i++)
        {
            records.Add(CreateSegmentedRecord(i, segmentCounts[i], labels, ref labelIndex));
        }

        var source = new CountingRecordSource(records);
        using var viewport = new ProjectedViewport(source, wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 3);
        viewport.ReadNext(1);
        AssertEqual("mixed wrapped setup starts on second segment", viewport.CurrentRows[0][0], 'B');

        source.ResetCalls();
        viewport.ReadNext(5);
        AssertEqual("mixed wrapped page down target", viewport.CurrentRows[0][0], 'G');
        AssertEqual("mixed wrapped page down source calls", source.NextCalls, 1);

        source.ResetCalls();
        viewport.ReadPrevious(5);
        AssertEqual("mixed wrapped page up target", viewport.CurrentRows[0][0], 'B');
        AssertEqual("mixed wrapped page up source calls", source.PreviousCalls, 1);
        AssertEqual("mixed wrapped page up forward corrections", source.NextCalls, 0);

        viewport.ReadFromPercentage(0d, 3);
        source.ResetCalls();
        viewport.ReadNext(22);
        AssertEqual("mixed wrapped multi-batch page down target", viewport.CurrentRows[0][0], 'W');
        AssertEqual("mixed wrapped multi-batch page down source calls", source.NextCalls, 2);
        AssertEqual("mixed wrapped multi-batch avoids per-row calls", source.NextCalls < 22, true);

        source.ResetCalls();
        viewport.ReadPrevious(22);
        AssertEqual("mixed wrapped multi-batch page up target", viewport.CurrentRows[0][0], 'A');
        AssertEqual("mixed wrapped multi-batch page up source calls", source.PreviousCalls, 3);
        AssertEqual("mixed wrapped multi-batch page up forward corrections", source.NextCalls, 0);
        AssertEqual("mixed wrapped reverse avoids per-row calls", source.PreviousCalls < 22, true);
    }

    private static LogViewportRecord CreateSegmentedRecord(
        int recordIndex,
        int segmentCount,
        string labels,
        ref int labelIndex)
    {
        var text = new StringBuilder(segmentCount * ProjectedViewport.VisibleSegmentChars);
        for (int i = 0; i < segmentCount; i++)
        {
            text.Append(labels[labelIndex++], ProjectedViewport.VisibleSegmentChars);
        }

        long startOffset = recordIndex * 100_000L;
        long endOffset = startOffset + text.Length;
        string value = text.ToString();
        return new LogViewportRecord(
            new LogRecordKey(startOffset, endOffset),
            endOffset + 2,
            value,
            value);
    }

    private static void RunZeroProjection(string tempRoot)
    {
        string path = WriteLog(tempRoot, "zero.log", "one\r\ntwo\r\n");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 2);
        AssertEqual("zero setup rows", viewport.CurrentRows.Count, 2);

        viewport.MarkObservedZeroFileSize();
        AssertEqual("zero visual file size", viewport.FileSize, 0L);
        AssertEqual("zero visual rows", viewport.CurrentRows.Count, 0);

        viewport.ClearObservedZeroFileSize();
        AssertEqual("zero restored rows", viewport.CurrentRows.Count, 2);
        AssertEqual("zero restored first", viewport.CurrentRows[0], "one");
    }

    private static void RunWordAcrossSegmentBoundary(string tempRoot)
    {
        string text = new string(' ', ProjectedViewport.VisibleSegmentChars - 3) + "hello world";
        string path = WriteLog(tempRoot, "word-boundary.log", text + "\r\n");
        using var viewport = new ProjectedViewport(new LogRecordSource(path, Encoding.UTF8, 0), wrapLongLines: true);
        viewport.ReadFromPercentage(0d, 3);

        ViewportTextSegmentKey key = viewport.CurrentTextSegmentKeys[1];
        AssertEqual("word context available", viewport.TryReadTextSelectionContext(key, out ViewportTextSelectionContext context), true);
        int characterIndex = ProjectedViewport.VisibleSegmentChars;
        int start = characterIndex;
        while (start > 0 && !char.IsWhiteSpace(context.Text[start - 1]))
        {
            start--;
        }

        int end = characterIndex;
        while (end < context.Text.Length && !char.IsWhiteSpace(context.Text[end]))
        {
            end++;
        }

        AssertEqual("word crosses segment boundary", context.Text.Substring(start, end - start), "hello");
    }

    private static void RunWordTokenSelection()
    {
        AssertWordSelection(
            "word token dotted namespace",
            "Category=ATG.PricingEngine.Services.SecurityMaster, Level=Info",
            "PricingEngine",
            "ATG.PricingEngine.Services.SecurityMaster");
        AssertWordSelection(
            "word token job id",
            "Message=Strategy task JT67_48_250912145048_00064 is running",
            "250912",
            "JT67_48_250912145048_00064");
        AssertWordSelection(
            "word token date",
            "Timestamp=2026-06-09 05:50:02.3399",
            "06-09",
            "2026-06-09");
        AssertWordSelection(
            "word token time",
            "Timestamp=2026-06-09 05:50:02.3399",
            "50:02",
            "05:50:02.3399");
        AssertWordSelection(
            "word token json key",
            "{\"Level\":\"Info\"}",
            "Level",
            "Level");
        AssertWordSelection(
            "word token json value",
            "{\"Level\":\"Info\"}",
            "Info",
            "Info");
        AssertWordSelection(
            "word token equals key",
            "user=ana",
            "user",
            "user");
        AssertWordSelection(
            "word token equals value",
            "user=ana",
            "ana",
            "ana");
        AssertWordSelection(
            "word token url",
            "GET /api/orders/123 trace=user@example.com",
            "orders",
            "/api/orders/123");
        AssertEqual(
            "word token delimiter",
            ViewportPaneWindow.TryGetWordSelection("user=ana", "user=ana".IndexOf('=', StringComparison.Ordinal), out _, out _),
            false);
    }

    private static void RunWordDragSnapping()
    {
        AssertWordDragSelection(
            "word drag right",
            "hello world test",
            "hello",
            "or",
            "hello world");
        AssertWordDragSelection(
            "word drag left",
            "hello world test",
            "world",
            "ell",
            "hello world");
        AssertWordDragSelection(
            "word drag delimiter right",
            "hello world,test",
            "hello",
            ",",
            "hello world,");
        AssertWordDragSelection(
            "word drag immediate space right",
            "hello world",
            "hello",
            " ",
            "hello ");
        AssertWordDragSelection(
            "word drag log token",
            "Category=ATG.PricingEngine.Services.SecurityMaster Level=Info",
            "ATG",
            "SecurityMaster",
            "ATG.PricingEngine.Services.SecurityMaster");
        AssertWordDragSelection(
            "word drag inside original",
            "hello world",
            "hello",
            "ell",
            "hello");
        AssertNonWordDragSelection(
            "non-word drag right",
            "user=ana",
            "=",
            "ana",
            "=ana");
        AssertNonWordDragSelection(
            "non-word drag left",
            "user=ana",
            "=",
            "ser",
            "user=");
        AssertNonWordDragSelection(
            "non-word space drag right",
            "hello world",
            " ",
            "or",
            " world");
        AssertNonWordDragSelection(
            "non-word drag delimiter right",
            "user=ana,bob",
            "=",
            ",",
            "=ana,");
    }

    private static void RunNonWordDoubleClickSelection()
    {
        AssertSingleCharacterSelection("non-word equals", "user=ana", "=", "=");
        AssertSingleCharacterSelection("non-word space", "hello world", " ", " ");
        AssertSingleCharacterSelection("non-word quote", "{\"Level\":\"Info\"}", "\"", "\"");
        AssertSingleCharacterSelection("non-word comma", "a,b", ",", ",");
        AssertSingleCharacterSelectionAtIndex("non-word end clamps previous", "abc", 3, "c");
        AssertEqual(
            "non-word empty",
            ViewportPaneWindow.TryGetSingleCharacterSelection(string.Empty, 0, out _, out _),
            false);
    }

    private static void RunDisplayTextNormalization()
    {
        AssertEqual("display normalization valid text", ViewportPaneWindow.NormalizeDisplayText("abc-123"), "abc-123");
        AssertEqual("display normalization tab", ViewportPaneWindow.NormalizeDisplayText("a\tb"), "a b");
        AssertEqual("display normalization replacement", ViewportPaneWindow.NormalizeDisplayText("a\uFFFDb"), "a□b");
        AssertEqual("display normalization nul", ViewportPaneWindow.NormalizeDisplayText("a\0b"), "a□b");
        AssertEqual("display normalization control", ViewportPaneWindow.NormalizeDisplayText("a\u0001b"), "a□b");
        AssertEqual("display normalization high surrogate", ViewportPaneWindow.NormalizeDisplayText("a\uD800b"), "a□b");
        AssertEqual("display normalization low surrogate", ViewportPaneWindow.NormalizeDisplayText("a\uDC00b"), "a□b");
        string validSurrogatePair = "a\uD83D\uDE00b";
        string normalizedPair = ViewportPaneWindow.NormalizeDisplayText(validSurrogatePair);
        AssertEqual("display normalization valid surrogate pair", normalizedPair, validSurrogatePair);
        AssertEqual("display normalization length", ViewportPaneWindow.NormalizeDisplayText("a\t\uFFFD\u0001\uD800b").Length, 6);
    }

    private static void RunMultilineEditNormalization()
    {
        AssertEqual("multiline edit lf", MultilineEditText.Normalize("a\nb"), "a\r\nb");
        AssertEqual("multiline edit cr", MultilineEditText.Normalize("a\rb"), "a\r\nb");
        AssertEqual("multiline edit crlf", MultilineEditText.Normalize("a\r\nb"), "a\r\nb");
        AssertEqual(
            "multiline edit mixed",
            MultilineEditText.Normalize("a\rb\nc\r\nd"),
            "a\r\nb\r\nc\r\nd");

        DisplayParserStage replacement = new()
        {
            Mode = DisplayParserMode.RegexReplace,
            Rule = "x",
            Template = @"\n"
        };
        string replacementOutput = ParserStageEditorWindow.EvaluateStagePreview(
            "x",
            [],
            replacement);
        AssertEqual("replacement keeps parser lf", replacementOutput, "\n");
        AssertEqual("replacement preview renders crlf", MultilineEditText.Normalize(replacementOutput), "\r\n");

        DisplayParserStage display = new()
        {
            Mode = DisplayParserMode.Regex,
            Rule = "(.*)",
            Template = @"$0\n"
        };
        string displayOutput = ParserStageEditorWindow.EvaluateStagePreview(
            "x",
            [],
            display);
        AssertEqual("regex display keeps parser lf", displayOutput, "x\n");
        AssertEqual("regex display preview renders crlf", MultilineEditText.Normalize(displayOutput), "x\r\n");

        DisplayParserStage json = new()
        {
            Mode = DisplayParserMode.Json,
            Rule = @"${Value}\nnext"
        };
        string jsonOutput = ParserStageEditorWindow.EvaluateStagePreview(
            "{\"Value\":\"value\"}",
            [],
            json);
        AssertEqual("json template keeps parser lf", jsonOutput, "value\nnext");
        AssertEqual("json template preview renders crlf", MultilineEditText.Normalize(jsonOutput), "value\r\nnext");

        DisplayParserStage table = new()
        {
            Mode = DisplayParserMode.Table,
            Rule = @"(?<Key>\d+)=(?<Value>.*?)\|",
            Template = "55, 35"
        };
        AssertEqual("table preview shows the columns",
            ParserStageEditorWindow.EvaluateStagePreview("35=D|55=PETR4|", [], table),
            "55 | 35\r\nPETR4 | D");
    }

    private static void RunClipboardHeaders()
    {
        string[] headers = ["#", "Text", "Value"];
        AssertEqual(
            "clipboard all headers",
            ViewportPaneWindow.FormatClipboardHeader(headers),
            "#\tText\tValue");
        AssertEqual(
            "clipboard selected headers",
            ViewportPaneWindow.FormatClipboardHeader(headers, [1, 2]),
            "Text\tValue");
        AssertEqual(
            "clipboard ignores invalid header columns",
            ViewportPaneWindow.FormatClipboardHeader(headers, [-1, 2, 9]),
            "Value");
        AssertEqual(
            "clipboard preserves empty header position",
            ViewportPaneWindow.FormatClipboardHeader(["", "Text"]),
            "\tText");
        AssertEqual(
            "clipboard normalizes header tabs",
            ViewportPaneWindow.FormatClipboardHeader(["Header\tName"]),
            "Header Name");
    }

    private static void RunWindowStateTests(string tempRoot)
    {
        Run("window state replacement under a file lock", () => RunWindowStateReplacement(tempRoot));
        Run("window state that cannot be read", () => RunUnreadableWindowState(tempRoot));
        Run("window state store", () => RunWindowStateStore(tempRoot));
    }

    private static void RunWindowStateReplacement(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "locked-window-state.json");
        WindowStateStore.Save(path, new WindowStateSettings { LastOpenedFilePath = "before.log" });
        byte[] original = File.ReadAllBytes(path);
        var updated = new WindowStateSettings { LastOpenedFilePath = "after.log" };
        using var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var delays = new List<int>();
        string pattern = Path.GetFileName(path) + ".tmp-*";
        string? temporary = null;
        try
        {
            WindowStateStore.Save(path, updated, delay =>
            {
                delays.Add(delay);
                string current = Directory.GetFiles(tempRoot, pattern).Single();
                temporary ??= current;
                AssertEqual("window state retries the same temporary file", current, temporary);
            });
            throw new InvalidOperationException("Window state replacement succeeded despite a persistent lock.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            AssertEqual("window state delay sequence before reporting a persistent lock",
                string.Join(",", delays), "10,20,40,80");
        }

        AssertEqual("persistent lock preserves original bytes", File.ReadAllBytes(path).SequenceEqual(original), true);
        AssertEqual("failed replacement removes the temporary file", Directory.GetFiles(tempRoot, pattern).Length, 0);

        // Release only after a real failed move, without racing the test thread against a timer.
        delays.Clear();
        WindowStateStore.Save(path, updated, delay =>
        {
            delays.Add(delay);
            blocker.Dispose();
            Thread.Sleep(delay);
        });
        AssertEqual("transient lock triggers a retry", delays.First(), 10);
        AssertEqual("window state replaced after releasing lock",
            WindowStateStore.LoadLastOpenedFileState(path)?.FilePath, "after.log");
        AssertEqual("successful replacement leaves no temporary file", Directory.GetFiles(tempRoot, pattern).Length, 0);
    }

    // A window without a file reads the last opened log only to write it back.
    private static void RunUnreadableWindowState(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "unreadable-window-state.json");
        var last = new LastOpenedFileState(@"C:\logs\last.log", "Parser", "session");
        WindowStateStore.SavePreservingLastOpenedFileState(path, new WindowStateSettings(), last);
        byte[] original = File.ReadAllBytes(path);

        // The first retry releases the file, so a save that ignored the failed read would succeed.
        using (var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            AssertThrows<IOException>("a window without a file reports the failed read", () =>
                WindowStateStore.SavePreservingLastOpenedFileState(path, new WindowStateSettings(), null, _ => blocker.Dispose()));
        }

        AssertEqual("a failed read keeps the last opened log", File.ReadAllBytes(path).SequenceEqual(original), true);

        using (var blocker = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            WindowStateStore.SavePreservingLastOpenedFileState(path, new WindowStateSettings(),
                last with { FilePath = @"C:\logs\newer.log" }, _ => blocker.Dispose());
        }

        AssertEqual("a window with a file does not depend on the read",
            WindowStateStore.LoadLastOpenedFileState(path)?.FilePath, @"C:\logs\newer.log");

        File.WriteAllText(path, "{not-json");
        WindowStateStore.SavePreservingLastOpenedFileState(path, new WindowStateSettings { Width = 800, Height = 600 }, null);
        AssertEqual("an invalid state file is replaced", WindowStateStore.Load(path, _ => true)?.Width, 800);

        File.Delete(path);
        WindowStateStore.SavePreservingLastOpenedFileState(path, new WindowStateSettings { Width = 900, Height = 600 }, null);
        AssertEqual("a missing state file is created", WindowStateStore.Load(path, _ => true)?.Width, 900);
    }

    private static void RunWindowStateStore(string tempRoot)
    {
        string path = Path.Combine(tempRoot, "window-state.json");
        WindowStateSettings settings = new()
        {
            Left = 12,
            Top = 34,
            Width = 1024,
            Height = 768,
            WindowState = WindowStateStore.MaximizedState,
            LastOpenedFilePath = Path.GetFullPath(Path.Combine(tempRoot, "last-opened.log")),
            LastOpenedParserRuleName = "Saved Parser"
        };

        WindowStateStore.Save(path, settings);
        byte[] savedBytes = File.ReadAllBytes(path);
        AssertEqual("window state no bom", savedBytes.Length >= 3 && savedBytes[0] == 0xEF && savedBytes[1] == 0xBB && savedBytes[2] == 0xBF, false);

        WindowStateSettings? loaded = WindowStateStore.Load(path, _ => true);
        AssertEqual("window state loaded", loaded is not null, true);
        AssertEqual("window state left", loaded!.Left, settings.Left);
        AssertEqual("window state top", loaded.Top, settings.Top);
        AssertEqual("window state width", loaded.Width, settings.Width);
        AssertEqual("window state height", loaded.Height, settings.Height);
        AssertEqual("window state state", loaded.WindowState, settings.WindowState);
        AssertEqual("window state last opened file", loaded.LastOpenedFilePath, settings.LastOpenedFilePath);
        AssertEqual("window state last opened parser", loaded.LastOpenedParserRuleName, settings.LastOpenedParserRuleName);
        LastOpenedFileState? loadedFileState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state path loads independently",
            loadedFileState?.FilePath,
            settings.LastOpenedFilePath);
        AssertEqual(
            "window state parser loads with path",
            loadedFileState?.ParserRuleName,
            settings.LastOpenedParserRuleName);

        AssertEqual(
            "window state monitor reject",
            WindowStateStore.Load(path, _ => false) is null,
            true);

        settings.Width = 20;
        WindowStateStore.Save(path, settings);
        AssertEqual("window state rejects small width", WindowStateStore.Load(path, _ => true) is null, true);
        LastOpenedFileState? invalidGeometryFileState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state invalid geometry preserves file path",
            invalidGeometryFileState?.FilePath,
            settings.LastOpenedFilePath);
        AssertEqual(
            "window state invalid geometry preserves parser",
            invalidGeometryFileState?.ParserRuleName,
            settings.LastOpenedParserRuleName);

        settings.Width = 1024;
        settings.WindowState = "Minimized";
        WindowStateStore.Save(path, settings);
        AssertEqual("window state rejects unsupported state", WindowStateStore.Load(path, _ => true) is null, true);

        settings.Left = int.MaxValue;
        settings.WindowState = WindowStateStore.NormalState;
        WindowStateStore.Save(path, settings);
        AssertEqual("window state rejects overflow", WindowStateStore.Load(path, _ => true) is null, true);

        settings.Left = 12;
        settings.LastOpenedFilePath = null;
        settings.LastOpenedParserRuleName = null;
        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, successfullyOpenedFileState: null);
        LastOpenedFileState? preservedFileState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state memory session preserves path",
            preservedFileState?.FilePath,
            Path.GetFullPath(Path.Combine(tempRoot, "last-opened.log")));
        AssertEqual(
            "window state memory session preserves parser",
            preservedFileState?.ParserRuleName,
            "Saved Parser");

        string replacementPath = Path.Combine(tempRoot, "replacement.log");
        LastOpenedFileState replacementState = new(replacementPath, "Replacement Parser");
        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, replacementState);
        LastOpenedFileState? loadedReplacementState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state successful file replaces path",
            loadedReplacementState?.FilePath,
            Path.GetFullPath(replacementPath));
        AssertEqual(
            "window state successful file replaces parser",
            loadedReplacementState?.ParserRuleName,
            replacementState.ParserRuleName);

        string supersedingPath = Path.Combine(tempRoot, "superseding.log");
        LastOpenedFileState supersedingState = new(supersedingPath, "Superseding Parser");
        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, supersedingState);
        AssertEqual(
            "window state does not consume superseded path",
            WindowStateStore.ClearLastOpenedFileStateIfMatches(path, replacementState),
            false);
        LastOpenedFileState? loadedSupersedingState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state preserves superseding path",
            loadedSupersedingState?.FilePath,
            Path.GetFullPath(supersedingPath));
        AssertEqual(
            "window state does not consume same path with different parser",
            WindowStateStore.ClearLastOpenedFileStateIfMatches(
                path,
                new LastOpenedFileState(supersedingPath, "Different Parser")),
            false);

        WindowStateSettings memoryWindowSettings = new()
        {
            Left = 20,
            Top = 30,
            Width = 800,
            Height = 600,
            WindowState = WindowStateStore.NormalState
        };
        WindowStateStore.SavePreservingLastOpenedFileState(
            path,
            memoryWindowSettings,
            successfullyOpenedFileState: null);
        LastOpenedFileState? preservedSupersedingState = WindowStateStore.LoadLastOpenedFileState(path);
        AssertEqual(
            "window state restored memory window preserves newer path",
            preservedSupersedingState?.FilePath,
            Path.GetFullPath(supersedingPath));
        AssertEqual(
            "window state restored memory window preserves newer parser",
            preservedSupersedingState?.ParserRuleName,
            supersedingState.ParserRuleName);
        AssertEqual(
            "window state consumes matching file state",
            WindowStateStore.ClearLastOpenedFileStateIfMatches(path, supersedingState),
            true);
        AssertEqual(
            "window state consumed path is empty",
            WindowStateStore.LoadLastOpenedFileState(path),
            null);

        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, supersedingState);
        AssertEqual(
            "window state restored file close saves path again",
            WindowStateStore.LoadLastOpenedFileState(path),
            new LastOpenedFileState(Path.GetFullPath(supersedingPath), supersedingState.ParserRuleName));

        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, replacementState);
        AssertEqual(
            "window state last file window closed wins",
            WindowStateStore.LoadLastOpenedFileState(path),
            new LastOpenedFileState(Path.GetFullPath(replacementPath), replacementState.ParserRuleName));

        LastOpenedFileState noParserState = new(replacementPath, ParserRuleName: null);
        WindowStateStore.SavePreservingLastOpenedFileState(path, settings, noParserState);
        AssertEqual(
            "window state preserves explicit no parser",
            WindowStateStore.LoadLastOpenedFileState(path),
            new LastOpenedFileState(Path.GetFullPath(replacementPath), ParserRuleName: null));

        AssertEqual(
            "failed open preserves previous file and parser",
            ViewerWindow.ResolveLastOpenedFileStateToSave(
                replacementState,
                supersedingPath,
                currentContentLoadedSuccessfully: false,
                selectedParser: new ParserSelection("Superseding Parser")),
            replacementState);
        AssertEqual(
            "successful open captures current parser",
            ViewerWindow.ResolveLastOpenedFileStateToSave(
                replacementState,
                supersedingPath,
                currentContentLoadedSuccessfully: true,
                selectedParser: new ParserSelection("Superseding Parser")),
            supersedingState);

        AssertEqual("window state clears missing file", WindowStateStore.ClearLastOpenedFileStateIfMatches(path, noParserState), true);
        WindowStateSettings? cleared = WindowStateStore.Load(path, _ => true);
        AssertEqual("window state removes the candidate", WindowStateStore.LoadLastOpenedFileState(path), null);
        AssertEqual("window state clears parser with file", cleared!.LastOpenedParserRuleName, null);

        const string legacyJson = """
            {
              "Left": 12,
              "Top": 34,
              "Width": 1024,
              "Height": 768,
              "WindowState": "Normal",
              "LastOpenedFilePath": "C:\\logs\\legacy.log"
            }
            """;
        File.WriteAllText(path, legacyJson, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        WindowStateSettings? legacy = WindowStateStore.Load(path, _ => true);
        AssertEqual("window state legacy json loads", legacy is not null, true);
        AssertEqual("window state legacy path loads", legacy!.LastOpenedFilePath, @"C:\logs\legacy.log");
        AssertEqual("window state legacy parser defaults null", legacy.LastOpenedParserRuleName, null);

        File.WriteAllText(path, "{not-json", Encoding.UTF8);
        AssertEqual("window state corrupt json", WindowStateStore.Load(path, _ => true) is null, true);
    }

    private static void RunSavedFileSession(string tempRoot)
    {
        string statePath = Path.Combine(tempRoot, "file-session.json");
        const string initialContent = "match-first\r\nmatch-second\r\nmatch-last\r\n";
        string logPath = WriteLog(tempRoot, "file-session.log", initialContent);
        SearchOptions matching = new("match", UseRegex: false, IgnoreCase: false);
        ViewportRowSelectionKey savedKey;
        using (var viewport = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0, matching)))
        {
            viewport.ReadFromRowOrdinal(1, 1);
            savedKey = viewport.CurrentRowSelectionKeys[0];
        }

        var filter = new SavedFilterLevel
        {
            Query = "match",
            UseRegex = false,
            IgnoreCase = true,
            InvertMatch = true,
            ShowInputPane = false,
            ResultRatio = 0.3,
            View = new SavedViewportState
            {
                TopResult = savedKey,
                HorizontalOffset = 20,
                ColumnHeaders = ["#", "Text"],
                ColumnWidths = [8, 125]
            }
        };
        var mainWindow = new WindowStateSettings { Left = 40, Top = 70, Width = 1100, Height = 720 };
        using JsonDocument invalidBranch = JsonDocument.Parse("""{"Number": 8, "ParentNumber": 0, "ParentManualPrefixCount": 0, "Filters": "invalid"}""");
        using JsonDocument incompleteBranch = JsonDocument.Parse("""{"Number": 10, "ParentNumber": 0, "Filters": []}""");
        var snapshot = new SavedFileSession
        {
            Version = SavedFileSession.CurrentVersion,
            MainWindow = mainWindow,
            MainView = new SavedViewportState { SourceOffset = savedKey.StartOffset, HorizontalOffset = 7 },
            SearchAreaRatio = 0.6,
            ParserFilters = [new SavedFilterLevel { Query = "locked" }],
            ManualFilters = [filter],
            EmptyFilter = new SavedFilterLevel { Query = string.Empty, UseRegex = false },
            DetachedBranches =
            [
                Branch(1, 6, 1).ToJson(),
                Branch(2, 0, 2).ToJson(),
                Branch(3, 2, 0).ToJson(),
                Branch(4, 0, 0).ToJson(),
                Branch(5, 7, 0).ToJson(),
                Branch(6, 0, 1).ToJson(),
                Branch(7, 5, 0).ToJson(),
                invalidBranch.RootElement,
                Branch(9, 8, 0).ToJson(),
                incompleteBranch.RootElement
            ]
        };

        LastOpenedFileState older = ViewerWindow.ResolveLastOpenedFileStateToSave(
            null, logPath, currentContentLoadedSuccessfully: true, new ParserSelection("Parser"), snapshot)!.Value;
        WindowStateStore.SavePreservingLastOpenedFileState(statePath, mainWindow, older);
        LastOpenedFileState loaded = WindowStateStore.LoadLastOpenedFileState(statePath)!.Value;
        SavedFileSession restored = SavedFileSession.FromJson(loaded.Session)!;
        AssertEqual("session main window width", restored.MainWindow!.Width, 1100);
        AssertEqual("session viewer scroll", restored.MainView!.SourceOffset, savedKey.StartOffset);
        AssertEqual("session viewer horizontal scroll", restored.MainView.HorizontalOffset, 7);
        AssertEqual("session divider", restored.SearchAreaRatio, 0.6);
        AssertEqual("locked filter view is separate from manual filters", restored.ParserFilters![0].Query, "locked");
        AssertEqual("session filter options", restored.ManualFilters![0].Options, filter.Options);
        AssertEqual("session pane visibility", restored.ManualFilters[0].ShowInputPane, false);
        AssertEqual("session result divider", restored.ManualFilters[0].ResultRatio, 0.3);
        AssertEqual("session empty filter options", restored.EmptyFilter!.UseRegex, false);
        AssertEqual("valid siblings and nested branches are restored parent first", string.Join(",", restored.GetRestorableBranches(1).Select(branch => branch.Number)), "4,6,1");
        AssertEqual("nested branch keeps its prefix count", restored.GetRestorableBranches(1)[^1].ParentManualPrefixCount, 1);
        AssertEqual("Detached placement survives round trip", restored.GetRestorableBranches(1)[0].Window!.Left, 240);
        AssertEqual("session file does not contain result text", File.ReadAllText(statePath).Contains("match-second", StringComparison.Ordinal), false);
        AssertEqual("failed open preserves the entire candidate",
            ViewerWindow.ResolveLastOpenedFileStateToSave(loaded, "unreadable.log", false, default),
            loaded);

        SavedViewportState restoredView = restored.ManualFilters[0].View!;
        AssertEqual("matching column widths restored", string.Join(",", restoredView.GetMatchingColumnWidths(["#", "Text"], 1000)!), "8,125");
        AssertEqual("different column names discard widths", restoredView.GetMatchingColumnWidths(["#", "Changed"], 1000), null);
        AssertEqual("out of range widths are ignored", restoredView.GetMatchingColumnWidths(["#", "Text"], 100), null);

        File.AppendAllText(logPath, "match-append\r\n", Encoding.UTF8);
        using (var viewport = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0, matching)))
        {
            AssertEqual("saved result resolves after append", restoredView.GetResultOrdinal(viewport), 1L);
        }

        File.WriteAllText(logPath, "x\r\n", Encoding.UTF8);
        using (var viewport = new FilteredProjectedViewport(LogSearchBuilder.BuildFilteredReader(logPath, Encoding.UTF8, 0, matching)))
        {
            AssertEqual("missing result starts at the top", restoredView.GetResultOrdinal(viewport), 0L);
        }
        AssertEqual("out of range file offset is ignored", restored.MainView.GetMainOffset(new FileInfo(logPath).Length), null);

        WindowStateStore.SavePreservingLastOpenedFileState(
            statePath,
            new WindowStateSettings { Width = 440, Height = 420 },
            successfullyOpenedFileState: null);
        AssertEqual("closing a memory window preserves the candidate id", WindowStateStore.LoadLastOpenedFileState(statePath)!.Value.SessionId, older.SessionId);
        AssertEqual("memory window geometry does not replace the saved file geometry",
            SavedFileSession.FromJson(WindowStateStore.LoadLastOpenedFileState(statePath)!.Value.Session)!.MainWindow!.Width, 1100);

        LastOpenedFileState newer = ViewerWindow.ResolveLastOpenedFileStateToSave(
            null, logPath, currentContentLoadedSuccessfully: true, new ParserSelection("Parser"), snapshot)!.Value;
        Task.WaitAll(
            Task.Run(() => WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, older)),
            Task.Run(() => WindowStateStore.SavePreservingLastOpenedFileState(statePath, mainWindow, newer)));
        AssertEqual("same path and parser with a newer snapshot cannot be consumed", WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, older), false);
        AssertEqual("the newer snapshot is preserved", WindowStateStore.LoadLastOpenedFileState(statePath)!.Value.SessionId, newer.SessionId);
        AssertEqual("explicit file argument never consumes the saved session",
            StartupContentSelector.Select([logPath], newer, _ => true).ConsumeSavedFileState, false);
        AssertEqual("the reopened snapshot is consumed", WindowStateStore.ClearLastOpenedFileStateIfMatches(statePath, newer), true);
        AssertEqual("consume clears the saved payload as well", WindowStateStore.Load(statePath, _ => true)!.LastOpenedSession, null);

        using JsonDocument malformed = JsonDocument.Parse("""{"Version": 1, "ManualFilters": false}""");
        using JsonDocument malformedId = JsonDocument.Parse("1234");
        mainWindow.LastOpenedFilePath = logPath;
        mainWindow.LastOpenedParserRuleName = "Parser";
        mainWindow.LastOpenedSessionId = malformedId.RootElement;
        mainWindow.LastOpenedSession = malformed.RootElement;
        WindowStateStore.Save(statePath, mainWindow);
        LastOpenedFileState malformedState = WindowStateStore.LoadLastOpenedFileState(statePath)!.Value;
        AssertEqual("malformed session does not hide the file path", malformedState.FilePath, logPath);
        AssertEqual("malformed session falls back to file and parser", SavedFileSession.FromJson(malformedState.Session), null);
        AssertEqual("unknown session version is ignored", SavedFileSession.FromJson(new SavedFileSession { Version = -1 }.ToJson()), null);

        SavedDetachedBranch Branch(int number, int parent, int prefix) => new()
        {
            Number = number,
            ParentNumber = parent,
            ParentManualPrefixCount = prefix,
            Window = new SavedWindowPlacement { Left = 240, Top = 160, Width = 800, Height = 540 },
            Filters = [filter]
        };
    }

    private static void RunStartupContentSelection()
    {
        const string savedPath = @"C:\logs\saved.log";
        LastOpenedFileState savedState = new(savedPath, "Saved Parser");
        StartupContentSelection restored = StartupContentSelector.Select(
            Array.Empty<string>(),
            savedState,
            path => string.Equals(path, savedPath, StringComparison.Ordinal));
        AssertEqual("startup restores saved file kind", restored.Kind, StartupContentKind.File);
        AssertEqual("startup restores saved file path", restored.FilePath, savedPath);
        AssertEqual("startup restores saved parser", restored.RestoredParserRuleName, savedState.ParserRuleName);
        AssertEqual("startup restored file is not cleared before load", restored.ClearSavedFileState, false);
        AssertEqual("startup restored file is consumed after load", restored.ConsumeSavedFileState, true);

        StartupContentSelection restoredWithoutParser = StartupContentSelector.Select(
            Array.Empty<string>(),
            new LastOpenedFileState(savedPath, ParserRuleName: null),
            _ => true);
        AssertEqual("startup preserves explicit no parser", restoredWithoutParser.RestoredParserRuleName, null);
        AssertEqual("startup consumes explicit no parser state", restoredWithoutParser.ConsumeSavedFileState, true);

        StartupContentSelection missing = StartupContentSelector.Select(
            Array.Empty<string>(),
            savedState,
            _ => false);
        AssertEqual("startup missing saved file uses untitled", missing.Kind, StartupContentKind.Untitled);
        AssertEqual("startup missing saved file clears state", missing.ClearSavedFileState, true);
        AssertEqual("startup missing saved file is not consumed", missing.ConsumeSavedFileState, false);

        StartupContentSelection empty = StartupContentSelector.Select(
            Array.Empty<string>(),
            savedFileState: null,
            _ => true);
        AssertEqual("startup without saved file uses untitled", empty.Kind, StartupContentKind.Untitled);
        AssertEqual("startup without saved file does not clear", empty.ClearSavedFileState, false);
        AssertEqual("startup without saved file does not consume", empty.ConsumeSavedFileState, false);

        const string explicitPath = @"C:\logs\explicit.log";
        StartupContentSelection explicitFile = StartupContentSelector.Select(
            new[] { explicitPath },
            savedState,
            _ => false);
        AssertEqual("startup explicit file has priority", explicitFile.Kind, StartupContentKind.File);
        AssertEqual("startup explicit file path", explicitFile.FilePath, explicitPath);
        AssertEqual("startup explicit file ignores saved parser", explicitFile.RestoredParserRuleName, null);
        AssertEqual("startup explicit file does not clear saved", explicitFile.ClearSavedFileState, false);
        AssertEqual("startup explicit file does not consume saved", explicitFile.ConsumeSavedFileState, false);

        StartupContentSelection pasted = StartupContentSelector.Select(
            new[] { StartupContentSelector.PastedStdinArgument },
            savedState,
            _ => false);
        AssertEqual("startup pasted stdin has priority", pasted.Kind, StartupContentKind.PastedStdin);
        AssertEqual("startup pasted stdin has no file", pasted.FilePath, null);
        AssertEqual("startup pasted stdin ignores saved parser", pasted.RestoredParserRuleName, null);
        AssertEqual("startup pasted stdin does not clear saved", pasted.ClearSavedFileState, false);
        AssertEqual("startup pasted stdin does not consume saved", pasted.ConsumeSavedFileState, false);
    }

    private static void RunApplicationSettingsStore(string tempRoot)
    {
        string settingsRoot = Path.Combine(tempRoot, "application-settings");
        string path = Path.Combine(settingsRoot, "app-settings.json");

        ApplicationSettings created = ApplicationSettingsStore.LoadOrCreate(path, out string? createError);
        AssertEqual("application settings create error", createError, null);
        AssertEqual(
            "application settings default regex limit",
            created.RegexNonBacktrackingMaxAutomataSize,
            ApplicationSettingsStore.DefaultRegexNonBacktrackingMaxAutomataSize);
        AssertEqual("application settings default theme", created.Theme, ThemeSettingsStore.DefaultThemeName);
        AssertEqual("application settings file created", File.Exists(path), true);

        byte[] savedBytes = File.ReadAllBytes(path);
        AssertEqual(
            "application settings no bom",
            savedBytes.Length >= 3 && savedBytes[0] == 0xEF && savedBytes[1] == 0xBB && savedBytes[2] == 0xBF,
            false);

        File.WriteAllText(
            path,
            "{\"RegexNonBacktrackingMaxAutomataSize\":25000}",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ApplicationSettings custom = ApplicationSettingsStore.LoadOrCreate(path, out string? customError);
        AssertEqual("application settings custom error", customError, null);
        AssertEqual("application settings custom regex limit", custom.RegexNonBacktrackingMaxAutomataSize, 25_000);
        AssertEqual("application settings migrated theme", custom.Theme, ThemeSettingsStore.DefaultThemeName);
        ApplicationSettings? migrated = JsonSerializer.Deserialize(
            File.ReadAllText(path),
            LogBladeJsonSerializerContext.Default.ApplicationSettings);
        AssertEqual("application settings migration persisted regex limit", migrated?.RegexNonBacktrackingMaxAutomataSize, 25_000);
        AssertEqual("application settings migration persisted theme", migrated?.Theme, ThemeSettingsStore.DefaultThemeName);

        migrated!.Theme = ThemeSettingsStore.LightThemeName;
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(migrated, LogBladeJsonSerializerContext.Default.ApplicationSettings),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ApplicationSettings lightThemeSettings = ApplicationSettingsStore.LoadOrCreate(
            path,
            out string? lightThemeError);
        AssertEqual("application settings light theme error", lightThemeError, null);
        AssertEqual("application settings light theme selected", lightThemeSettings.Theme, ThemeSettingsStore.LightThemeName);
        AssertEqual("application settings light theme preserves regex limit", lightThemeSettings.RegexNonBacktrackingMaxAutomataSize, 25_000);

        AssertEqual(
            "application settings toolbar selects dark theme",
            ApplicationSettingsStore.TrySetTheme(path, ThemeSettingsStore.DefaultThemeName, out string? darkSaveError),
            true);
        AssertEqual("application settings toolbar dark save error", darkSaveError, null);
        ApplicationSettings darkThemeSettings = ApplicationSettingsStore.LoadOrCreate(path, out string? darkLoadError);
        AssertEqual("application settings toolbar dark load error", darkLoadError, null);
        AssertEqual("application settings toolbar saved dark theme", darkThemeSettings.Theme, ThemeSettingsStore.DefaultThemeName);
        AssertEqual("application settings toolbar preserved regex limit", darkThemeSettings.RegexNonBacktrackingMaxAutomataSize, 25_000);
        AssertEqual("application settings toolbar save has no bom", HasUtf8Bom(File.ReadAllBytes(path)), false);

        AssertEqual(
            "application settings toolbar selects light theme",
            ApplicationSettingsStore.TrySetTheme(path, ThemeSettingsStore.LightThemeName, out string? lightSaveError),
            true);
        AssertEqual("application settings toolbar light save error", lightSaveError, null);
        ApplicationSettings reopenedLightThemeSettings = ApplicationSettingsStore.LoadOrCreate(
            path,
            out string? reopenedLightError);
        AssertEqual("application settings toolbar reopened light error", reopenedLightError, null);
        AssertEqual(
            "application settings toolbar reopened light stays selected",
            reopenedLightThemeSettings.Theme,
            ThemeSettingsStore.LightThemeName);
        AssertEqual(
            "application settings toolbar reopened light selects menu item",
            ViewerWindow.GetThemeMenuCommand(reopenedLightThemeSettings.Theme),
            2U);

        AssertEqual(
            "application settings toolbar selects high contrast theme",
            ApplicationSettingsStore.TrySetTheme(
                path,
                ThemeSettingsStore.HighContrastThemeName,
                out string? highContrastSaveError),
            true);
        AssertEqual("application settings toolbar high contrast save error", highContrastSaveError, null);
        ApplicationSettings highContrastThemeSettings = ApplicationSettingsStore.LoadOrCreate(
            path,
            out string? highContrastLoadError);
        AssertEqual("application settings toolbar high contrast load error", highContrastLoadError, null);
        AssertEqual(
            "application settings toolbar saved high contrast theme",
            highContrastThemeSettings.Theme,
            ThemeSettingsStore.HighContrastThemeName);
        AssertEqual(
            "application settings toolbar high contrast selects menu item",
            ViewerWindow.GetThemeMenuCommand(highContrastThemeSettings.Theme),
            3U);
        AssertEqual(
            "application settings toolbar high contrast preserves regex limit",
            highContrastThemeSettings.RegexNonBacktrackingMaxAutomataSize,
            25_000);

        byte[] beforeInvalidTheme = File.ReadAllBytes(path);
        AssertEqual(
            "application settings rejects missing custom theme",
            ApplicationSettingsStore.TrySetTheme(path, "custom-theme", out string? invalidThemeError),
            false);
        AssertEqual("application settings toolbar invalid theme reports error", invalidThemeError is not null, true);
        AssertByteSequence("application settings toolbar invalid theme preserves file", File.ReadAllBytes(path), beforeInvalidTheme);

        byte[] beforeLockedSave = File.ReadAllBytes(path);
        using (var lockedSettings = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual(
                "application settings toolbar reports locked save",
                ApplicationSettingsStore.TrySetTheme(path, ThemeSettingsStore.DefaultThemeName, out string? lockedSaveError),
                false);
            AssertEqual("application settings toolbar locked save error", lockedSaveError is not null, true);
        }

        AssertByteSequence("application settings toolbar locked save preserves file", File.ReadAllBytes(path), beforeLockedSave);

        AssertInvalidApplicationSettings(path, "{not-json", "invalid json");
        AssertInvalidApplicationSettings(path, "{}", "missing regex limit");
        AssertInvalidApplicationSettings(
            path,
            "{\"RegexNonBacktrackingMaxAutomataSize\":0}",
            "zero regex limit");
        AssertInvalidApplicationSettings(
            path,
            "{\"RegexNonBacktrackingMaxAutomataSize\":-1}",
            "negative regex limit");

        object? previousLimit = AppContext.GetData(RegexRuntimeConfiguration.MaxAutomataSizeKey);
        try
        {
            string longLiteralPattern = new('a', 1006);
            RegexRuntimeConfiguration.Apply(1000);
            bool rejectedAtRuntimeDefault = false;
            try
            {
                LogSearchBuilder.ValidateOptions(
                    new SearchOptions(longLiteralPattern, UseRegex: true, IgnoreCase: false));
            }
            catch (ArgumentException)
            {
                rejectedAtRuntimeDefault = true;
            }

            AssertEqual(
                "application settings long regex rejected at runtime default",
                rejectedAtRuntimeDefault,
                true);

            RegexRuntimeConfiguration.Apply(ApplicationSettingsStore.DefaultRegexNonBacktrackingMaxAutomataSize);
            AssertEqual(
                "application settings runtime regex limit",
                AppContext.GetData(RegexRuntimeConfiguration.MaxAutomataSizeKey),
                ApplicationSettingsStore.DefaultRegexNonBacktrackingMaxAutomataSize);

            LogSearchBuilder.ValidateOptions(
                new SearchOptions(longLiteralPattern, UseRegex: true, IgnoreCase: false));
        }
        finally
        {
            AppContext.SetData(RegexRuntimeConfiguration.MaxAutomataSizeKey, previousLimit);
        }
    }

    private static void AssertInvalidApplicationSettings(string path, string json, string label)
    {
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        ApplicationSettings settings = ApplicationSettingsStore.LoadOrCreate(path, out string? error);
        AssertEqual("application settings " + label + " reports error", error is not null, true);
        AssertEqual(
            "application settings " + label + " uses default",
            settings.RegexNonBacktrackingMaxAutomataSize,
            ApplicationSettingsStore.DefaultRegexNonBacktrackingMaxAutomataSize);
        AssertEqual(
            "application settings " + label + " uses default theme",
            settings.Theme,
            ThemeSettingsStore.DefaultThemeName);
        AssertEqual("application settings " + label + " preserves file", File.ReadAllText(path), json);
    }

    private static void RunCustomThemeEditing(string tempRoot)
    {
        string root = Path.Combine(tempRoot, "theme-editor");
        ThemeSettingsStore.EnsureBuiltInThemeFiles(root, out string? error);
        AssertEqual("theme editor creates presets", error, null);
        string preset = PortableConfigurationPaths.ResolveThemeSettingsPath(root, ThemeSettingsStore.LightThemeName);
        byte[] presetBytes = File.ReadAllBytes(preset);
        string appSettings = PortableConfigurationPaths.ResolveApplicationSettingsPath(root);
        const string initialAppSettings = """{"Theme":"light-theme","RegexNonBacktrackingMaxAutomataSize":25000}""";
        File.WriteAllText(appSettings, initialAppSettings);

        string invalidFile = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "broken");
        File.WriteAllText(invalidFile, "{");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(invalidFile)!, "dark-theme.backup-123.lbt"), "{");
        AssertEqual("editor displays errors without recovering files",
            ThemeSettingsStore.TryReadThemeFile("broken", invalidFile, out _, out _, out error), false);
        AssertEqual("invalid editor theme left alone", File.ReadAllText(invalidFile), "{");

        ThemeSettings custom = ThemeSettingsStore.CreateLightSettings();
        custom.Background = "#050607";
        custom.Link = "System:HotLight";
        AssertEqual("create and select custom theme",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "Zulu", custom, originalSettings: null, out error), true);
        AssertEqual("create custom theme error", error, null);
        string[] beforeSecondTheme = ThemeSettingsStore.GetCustomThemeNames(root);
        uint zuluCommand = ViewerWindow.GetThemeMenuCommand("Zulu", beforeSecondTheme);
        AssertEqual("new custom theme is immediately available in menu",
            ViewerWindow.GetThemeName(zuluCommand, beforeSecondTheme), "Zulu");

        AssertEqual("create another custom theme",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "alpha", custom, originalSettings: null, out error), true);
        string[] menuThemes = ThemeSettingsStore.GetCustomThemeNames(root);
        AssertEqual("quick menu custom names sorted without presets or backup files",
            string.Join(",", menuThemes), "alpha,broken,Zulu");
        AssertEqual("first custom theme appears after reserved menu commands",
            ViewerWindow.GetThemeMenuCommand("alpha", menuThemes), 5U);
        uint checkedCommand = ViewerWindow.GetThemeMenuCommand("ZULU", menuThemes);
        AssertEqual("custom theme menu check ignores case", checkedCommand, 7U);
        AssertEqual("custom menu command resolves saved name",
            ViewerWindow.GetThemeName(checkedCommand, menuThemes), "Zulu");
        AssertEqual("menu uses names from when it was opened",
            ViewerWindow.GetThemeName(zuluCommand, beforeSecondTheme), "Zulu");
        AssertEqual("out of range custom command is ignored", ViewerWindow.GetThemeName(8, menuThemes), null);
        AssertEqual("built-in check remains available with custom themes",
            ViewerWindow.GetThemeMenuCommand("LIGHT-THEME", menuThemes), 2U);

        AssertEqual("discover presets first and sort custom names",
            string.Join(",", ThemeSettingsStore.GetEditorThemeNames(root)),
            "dark-theme,light-theme,high-contrast-theme,alpha,broken,Zulu");
        AssertEqual("reject case-insensitive duplicates",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "zulu", custom, originalSettings: null, out error), false);
        AssertEqual("reject reserved built-in names",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "LIGHT-THEME", custom, originalSettings: custom, out error), false);
        AssertEqual("reject device names",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "CON", custom, originalSettings: null, out error), false);
        AssertEqual("reject invalid color",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "invalid_color", custom with { Text = "#123" },
                originalSettings: null, out error), false);
        AssertEqual("cannot overwrite invalid custom theme",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "broken", custom, originalSettings: custom, out error), false);

        string customFile = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "alpha");
        AssertEqual("new custom theme is UTF-8 without BOM", HasUtf8Bom(File.ReadAllBytes(customFile)), false);
        AssertEqual("custom theme loaded on startup",
            ThemeSettingsStore.TryReadThemeFile("alpha", customFile, out ThemeSettings loaded,
                out ThemeDefinition definition, out error), true);
        AssertEqual("store preserves color and System token", loaded, custom);
        AssertEqual("custom theme contains the expected preview color", definition.Background.Value, NativeMethods.RGB(5, 6, 7));

        ThemeSettings edited = custom with { Background = "#123456" };
        AssertEqual("persist edits to custom theme",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "alpha", edited, originalSettings: loaded, out error), true);
        ApplicationSettings persisted = ApplicationSettingsStore.LoadOrCreate(appSettings, out error);
        AssertEqual("custom theme remains selected on reload", persisted.Theme, "alpha");
        AssertEqual("theme settings preserve custom regex size", persisted.RegexNonBacktrackingMaxAutomataSize, 25000);
        AssertEqual("theme settings load cleanly", error, null);
        AssertEqual("presets are unchanged", File.ReadAllBytes(preset).SequenceEqual(presetBytes), true);
        AssertEqual("apply an existing custom theme",
            ApplicationSettingsStore.TrySetTheme(appSettings, "Zulu", out error), true);
        ApplicationSettings selectedCustom = ApplicationSettingsStore.LoadOrCreate(appSettings, out error);
        AssertEqual("saved custom selection maps to its menu item",
            ViewerWindow.GetThemeMenuCommand(selectedCustom.Theme, menuThemes), checkedCommand);

        byte[] settingsBeforePaletteOnlySave = File.ReadAllBytes(appSettings);
        using (var locked = new FileStream(appSettings, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("palette-only save does not need write access to app settings",
                ThemeSettingsStore.TrySaveCustomTheme(root, "Zulu", edited, originalSettings: custom, out error), true);
            AssertEqual("palette-only save can create a copy",
                ThemeSettingsStore.TrySaveCustomTheme(root, "A-copy", custom, originalSettings: null, out error), true);
        }

        AssertEqual("palette-only save preserves app settings exactly",
            File.ReadAllBytes(appSettings).SequenceEqual(settingsBeforePaletteOnlySave), true);
        string zuluFile = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "Zulu");
        AssertEqual("palette-only save writes the active theme edit",
            ThemeSettingsStore.TryReadThemeFile("Zulu", zuluFile, out ThemeSettings savedZulu, out _, out error), true);
        AssertEqual("active theme file contains the edit", savedZulu, edited);

        string[] updatedNames = ThemeSettingsStore.AddEditorThemeName(
            [ThemeSettingsStore.DefaultThemeName, ThemeSettingsStore.LightThemeName,
                ThemeSettingsStore.HighContrastThemeName, .. menuThemes],
            "A-copy");
        AssertEqual("new copy joins the editor list without changing an existing destination name",
            string.Join(",", updatedNames), "dark-theme,light-theme,high-contrast-theme,A-copy,alpha,broken,Zulu");

        AssertEqual("palette-only save rejects invalid palette",
            ThemeSettingsStore.TrySaveCustomTheme(root, "Zulu", edited with { Text = "#123" },
                originalSettings: edited, out error), false);
        byte[] previousZulu = File.ReadAllBytes(zuluFile);
        using (var locked = new FileStream(zuluFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("palette-only save fails when the theme cannot be replaced",
                ThemeSettingsStore.TrySaveCustomTheme(root, "Zulu", custom, originalSettings: edited, out error), false);
            AssertEqual("failed palette-only save preserves the original theme",
                File.ReadAllBytes(zuluFile).SequenceEqual(previousZulu), true);
        }

        File.WriteAllText(customFile, File.ReadAllText(customFile), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        byte[] original = File.ReadAllBytes(customFile);
        byte[] savedSelection = File.ReadAllBytes(appSettings);
        using (var locked = new FileStream(appSettings, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("failed selection removes only the newly created theme",
                ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "not_saved", custom, originalSettings: null, out error), false);
            AssertEqual("failed new theme removed",
                File.Exists(PortableConfigurationPaths.ResolveThemeSettingsPath(root, "not_saved")), false);
            AssertEqual("failed selection rolls back edited theme",
                ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "alpha", custom, originalSettings: edited, out error), false);
            AssertEqual("rollback restores original bytes including BOM", File.ReadAllBytes(customFile).SequenceEqual(original), true);
            AssertEqual("failed save leaves active theme settings unchanged", File.ReadAllBytes(appSettings).SequenceEqual(savedSelection), true);
        }

        foreach (bool windowsHighContrastEnabled in new[] { false, true })
        {
            ThemePalette visible = ThemeSettingsStore.HighContrastDefinition.ResolveEffectivePalette(
                windowsHighContrastEnabled, index => NativeMethods.RGB((byte)index, 50, 90));
            ThemeSettings copy = ThemeColorField.FromPalette(visible);
            AssertEqual("high contrast copy has complete valid fields",
                ThemeSettingsStore.TryCreateDefinition(copy, out ThemeDefinition clone, out error), true);
            AssertEqual("high contrast copy uses fixed colors", clone.UsesSystemColors, false);
            AssertEqual("high contrast copy opts out of Windows fallback", clone.FollowsWindowsHighContrast, false);
            AssertEqual("high contrast copy matches effective palette", clone.ResolveEffectivePalette(false), visible);
        }
    }

    private static void RunCustomThemeExternalEdits(string tempRoot)
    {
        string root = Path.Combine(tempRoot, "external-theme-edit");
        const string name = "custom";
        string path = PortableConfigurationPaths.ResolveThemeSettingsPath(root, name);
        string appSettingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(root);
        ThemeSettings initial = ThemeSettingsStore.CreateLightSettings();
        AssertEqual("create shared custom theme",
            ThemeSettingsStore.TrySaveCustomTheme(root, name, initial, originalSettings: null, out string? error), true);
        File.WriteAllText(appSettingsPath, """{"Theme":"dark-theme","RegexNonBacktrackingMaxAutomataSize":25000}""");
        byte[] originalAppSettings = File.ReadAllBytes(appSettingsPath);

        AssertEqual("first editor reads theme",
            ThemeSettingsStore.TryReadThemeFile(name, path, out ThemeSettings firstOriginal, out _, out error), true);
        AssertEqual("second editor reads same theme",
            ThemeSettingsStore.TryReadThemeFile(name, path, out ThemeSettings secondOriginal, out _, out error), true);
        ThemeSettings firstDraft = firstOriginal with { Background = "#123456" };
        ThemeSettings secondDraft = secondOriginal with { Text = "#654321" };
        AssertEqual("first editor saves a change",
            ThemeSettingsStore.TrySaveCustomTheme(root, name, firstDraft, firstOriginal, out error), true);
        byte[] firstSaved = File.ReadAllBytes(path);

        AssertEqual("stale save is rejected",
            ThemeSettingsStore.TrySaveCustomTheme(root, name, secondDraft, secondOriginal, out error), false);
        AssertContentContains("stale save explains the conflict", error!, "changed or removed outside the editor");
        AssertEqual("stale save and select is rejected",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, name, secondDraft, secondOriginal, out error), false);
        AssertEqual("stale rename and select is rejected",
            ThemeSettingsStore.TryRenameCustomTheme(root, name, "new-name", secondOriginal, secondDraft,
                select: true, out bool selectionChanged, out error), false);
        AssertEqual("conflicting rename does not select the draft", selectionChanged, false);
        AssertContentContains("stale rename explains the conflict", error!, "changed or removed outside the editor");
        AssertEqual("stale case-only rename is rejected",
            ThemeSettingsStore.TryRenameCustomTheme(root, name, "CUSTOM", secondOriginal, null,
                select: false, out _, out error), false);
        AssertEqual("conflicts leave the saved palette intact", File.ReadAllBytes(path).SequenceEqual(firstSaved), true);
        AssertEqual("conflicts leave app settings intact", File.ReadAllBytes(appSettingsPath).SequenceEqual(originalAppSettings), true);
        AssertEqual("conflicts leave only the original name",
            string.Join(",", ThemeSettingsStore.GetCustomThemeNames(root)), name);

        File.WriteAllText(path, Environment.NewLine + File.ReadAllText(path), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        ThemeSettings updated = firstDraft with { Text = secondDraft.Text };
        AssertEqual("formatting-only changes do not block save",
            ThemeSettingsStore.TrySaveCustomTheme(root, name, updated, firstDraft, out error), true);

        File.WriteAllText(path, Environment.NewLine + File.ReadAllText(path), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        byte[] reformatted = File.ReadAllBytes(path);
        AssertEqual("formatting-only changes do not block rename",
            ThemeSettingsStore.TryRenameCustomTheme(root, name, "new-name", updated, null, select: false, out _, out error), true);
        string renamedPath = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "new-name");
        AssertEqual("rename preserves reformatted bytes", File.ReadAllBytes(renamedPath).SequenceEqual(reformatted), true);
    }

    private static void RunThemeEditorFieldColor()
    {
        ThemeColorField background = ThemeColorField.All.Single(field => field.PropertyName == nameof(ThemeSettings.Background));
        ThemeSettings draft = ThemeSettingsStore.CreateLightSettings() with { Text = "#", Background = "#123456" };
        AssertEqual("an incomplete field prevents applying the palette",
            ThemeSettingsStore.TryCreateDefinition(draft, out _, out _), false);
        ThemePalette applied = ThemeSettingsStore.LightPalette;
        static int FakeSystemColor(int index) => 1_000 + index;

        AssertEqual("editor uses typed color even if the preview is stale",
            background.ResolveEditorColor(draft, applied, FakeSystemColor), (NativeMethods.RGB(0x12, 0x34, 0x56), true));
        draft.Background = "System:Window";
        AssertEqual("editor resolves a system color independently of the preview",
            background.ResolveEditorColor(draft, applied, FakeSystemColor), (1_000 + NativeMethods.COLOR_WINDOW, true));
        draft.Background = "#12";
        AssertEqual("editor falls back only when the requested field is incomplete",
            background.ResolveEditorColor(draft, applied, FakeSystemColor), (applied.Background, false));
    }

    private static void RunCustomThemeDuplication(string tempRoot)
    {
        string root = Path.Combine(tempRoot, "theme-duplication");
        ThemeSettingsStore.EnsureBuiltInThemeFiles(root, out string? error);
        AssertEqual("duplication fixture presets", error, null);
        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(root);
        File.WriteAllText(settingsPath, """{"Theme":"high-contrast-theme","RegexNonBacktrackingMaxAutomataSize":25000}""");
        byte[] originalAppSettings = File.ReadAllBytes(settingsPath);

        const string sourceName = ThemeSettingsStore.HighContrastThemeName;
        ThemePalette visible = ThemeSettingsStore.HighContrastDefinition.ResolveEffectivePalette(windowsHighContrastEnabled: false);
        ThemeSettings snapshot = ThemeColorField.FromPalette(visible);
        string[] names = ThemeSettingsStore.GetEditorThemeNames(root);
        using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("suggest a name for a copy",
                ThemeSettingsStore.TrySuggestThemeCopyName(root, sourceName, names, out string firstCopy, out error), true);
            AssertEqual("first duplication uses the base copy suffix", firstCopy, "high-contrast-theme-copy");
            string firstCopyPath = PortableConfigurationPaths.ResolveThemeSettingsPath(root, firstCopy);
            AssertEqual("suggesting a duplicate does not create a file", File.Exists(firstCopyPath), false);
            AssertEqual("unsaved draft is absent from quick menu", ThemeSettingsStore.GetCustomThemeNames(root).Length, 0);
            AssertEqual("another draft after discard can reuse the same name",
                ThemeSettingsStore.TrySuggestThemeCopyName(root, sourceName, names, out string nextDraft, out error), true);
            AssertEqual("discarded draft did not reserve the name", nextDraft, firstCopy);

            AssertEqual("save the duplicate without write access to app settings",
                ThemeSettingsStore.TrySaveCustomTheme(root, firstCopy, snapshot, originalSettings: null, out error), true);
            AssertEqual("saved copy contains the visible palette",
                ThemeSettingsStore.TryReadThemeFile(firstCopy, firstCopyPath,
                    out ThemeSettings saved, out ThemeDefinition definition, out error), true);
            AssertEqual("saved copy keeps fixed values", saved, snapshot);
            AssertEqual("saved copy matches the visible palette", definition.ResolveEffectivePalette(false), visible);

            AssertEqual("another instance saves the next name with different casing",
                ThemeSettingsStore.TrySaveCustomTheme(root, "HIGH-CONTRAST-THEME-COPY-2", snapshot, originalSettings: null, out error), true);
            AssertEqual("copy name skips disk names and names still visible in the editor",
                ThemeSettingsStore.TrySuggestThemeCopyName(root, sourceName, [.. names, "High-Contrast-Theme-Copy-3"],
                    out string secondCopy, out error), true);
            AssertEqual("suffix search is case-insensitive", secondCopy, "high-contrast-theme-copy-4");
            AssertEqual("saving a copy rejects a name claimed since the draft was created",
                ThemeSettingsStore.TrySaveCustomTheme(root, "high-contrast-theme-copy-2", snapshot, originalSettings: null, out error), false);
            AssertEqual("saving a copy with a renamed draft uses the name entered",
                ThemeSettingsStore.TrySaveCustomTheme(root, "new-name", snapshot, originalSettings: null, out error), true);

            AssertEqual("cannot save and select the draft while app settings are locked",
                ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, secondCopy, snapshot, originalSettings: null, out error), false);
            AssertEqual("failed save and select leaves no copy on disk",
                File.Exists(PortableConfigurationPaths.ResolveThemeSettingsPath(root, secondCopy)), false);
        }

        string[] beforeFailure = ThemeSettingsStore.GetCustomThemeNames(root);
        AssertEqual("fresh menu lists only copies that were saved",
            string.Join(",", beforeFailure), "high-contrast-theme-copy,HIGH-CONTRAST-THEME-COPY-2,new-name");
        string blockedCopy = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "light-theme-copy");
        Directory.CreateDirectory(blockedCopy);
        AssertEqual("saving the copy fails when the destination is unavailable",
            ThemeSettingsStore.TrySaveCustomTheme(root, "light-theme-copy", snapshot, originalSettings: null, out error), false);
        AssertEqual("failed copy leaves theme list unchanged",
            ThemeSettingsStore.GetCustomThemeNames(root).SequenceEqual(beforeFailure), true);
        AssertEqual("saving just the copy does not rewrite app settings",
            File.ReadAllBytes(settingsPath).SequenceEqual(originalAppSettings), true);

        AssertEqual("save and select a duplicate when closing the editor",
            ThemeSettingsStore.TrySaveCustomThemeAndSelect(root, "selected-copy", snapshot, originalSettings: null, out error), true);
        ApplicationSettings persisted = ApplicationSettingsStore.LoadOrCreate(settingsPath, out error);
        AssertEqual("closing with Save remembers the new theme", persisted.Theme, "selected-copy");
        AssertEqual("closing with Save preserves the Regex limit", persisted.RegexNonBacktrackingMaxAutomataSize, 25000);
    }

    private static void RunCustomThemeDeletion(string tempRoot)
    {
        string root = Path.Combine(tempRoot, "theme-deletion");
        ThemeSettingsStore.EnsureBuiltInThemeFiles(root, out string? error);
        AssertEqual("deletion fixture presets", error, null);
        ThemeSettings palette = ThemeSettingsStore.CreateLightSettings();
        AssertEqual("create theme to delete",
            ThemeSettingsStore.TrySaveCustomTheme(root, "alpha", palette, originalSettings: null, out error), true);
        AssertEqual("create next valid theme",
            ThemeSettingsStore.TrySaveCustomTheme(root, "Zulu", palette, originalSettings: null, out error), true);

        string alphaFile = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "alpha");
        string brokenFile = PortableConfigurationPaths.ResolveThemeSettingsPath(root, "broken");
        File.WriteAllText(brokenFile, "{");
        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(root);
        File.WriteAllText(settingsPath, """{"Theme":"alpha","RegexNonBacktrackingMaxAutomataSize":25000}""");

        string[] names = ThemeSettingsStore.GetEditorThemeNames(root);
        var next = ThemeSettingsStore.FindThemeAfterRemoval(root, names, Array.IndexOf(names, "alpha"));
        AssertEqual("next valid theme skips invalid JSON", names[next.Index], "Zulu");
        AssertEqual("next theme settings are loaded", next.Settings, palette);
        var previous = ThemeSettingsStore.FindThemeAfterRemoval(root, names, Array.IndexOf(names, "Zulu"));
        AssertEqual("last theme chooses previous valid theme", names[previous.Index], "alpha");

        AssertEqual("built-in cannot be deleted",
            ThemeSettingsStore.TryDeleteCustomTheme(root, "LIGHT-THEME", "Zulu", out _, out error), false);
        AssertEqual("built-in file is preserved",
            File.Exists(PortableConfigurationPaths.ResolveThemeSettingsPath(root, ThemeSettingsStore.LightThemeName)), true);
        AssertEqual("theme deletion rejects traversal",
            ThemeSettingsStore.TryDeleteCustomTheme(root, "../alpha", "Zulu", out _, out error), false);
        AssertEqual("replacement cannot be the deleted theme",
            ThemeSettingsStore.TryDeleteCustomTheme(root, "alpha", "ALPHA", out _, out error), false);

        using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("failed selection write prevents active deletion",
                ThemeSettingsStore.TryDeleteCustomTheme(root, "alpha", "Zulu", out bool replaced, out error), false);
            AssertEqual("failed selection write does not replace the selection", replaced, false);
            AssertEqual("active file survives failed selection write", File.Exists(alphaFile), true);
        }

        byte[] originalTheme = File.ReadAllBytes(alphaFile);
        using (var locked = new FileStream(alphaFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("locked theme cannot be deleted",
                ThemeSettingsStore.TryDeleteCustomTheme(root, "alpha", "Zulu", out bool replaced, out error), false);
            AssertEqual("failed delete rolls back the selection", replaced, false);
            AssertEqual("rollback restores persisted selection",
                ApplicationSettingsStore.LoadOrCreate(settingsPath, out _).Theme, "alpha");
            AssertEqual("failed delete leaves palette bytes unchanged", File.ReadAllBytes(alphaFile).SequenceEqual(originalTheme), true);
        }

        AssertEqual("delete persisted active theme",
            ThemeSettingsStore.TryDeleteCustomTheme(root, "ALPHA", "Zulu", out bool selectionReplaced, out error), true);
        AssertEqual("active deletion updates persisted selection", selectionReplaced, true);
        AssertEqual("active deletion removes the file", File.Exists(alphaFile), false);
        ApplicationSettings persisted = ApplicationSettingsStore.LoadOrCreate(settingsPath, out error);
        AssertEqual("replacement survives reload", persisted.Theme, "Zulu");
        AssertEqual("deleting active theme preserves regex limit", persisted.RegexNonBacktrackingMaxAutomataSize, 25000);

        byte[] settingsBeforeInactiveDelete = File.ReadAllBytes(settingsPath);
        using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("invalid inactive theme can be deleted without writing app settings",
                ThemeSettingsStore.TryDeleteCustomTheme(root, "broken", "Zulu", out bool replaced, out error), true);
            AssertEqual("deleting inactive theme does not replace the selection", replaced, false);
        }

        AssertEqual("invalid inactive file was deleted", File.Exists(brokenFile), false);
        AssertEqual("inactive deletion preserves settings bytes", File.ReadAllBytes(settingsPath).SequenceEqual(settingsBeforeInactiveDelete), true);
        AssertEqual("next quick menu omits deleted themes", string.Join(",", ThemeSettingsStore.GetCustomThemeNames(root)), "Zulu");

        string fallbackRoot = Path.Combine(tempRoot, "theme-deletion-fallback");
        AssertEqual("create only saved custom theme without preset files",
            ThemeSettingsStore.TrySaveCustomTheme(fallbackRoot, "only", palette, originalSettings: null, out error), true);
        string[] fallbackNames = ThemeSettingsStore.GetEditorThemeNames(fallbackRoot);
        var fallback = ThemeSettingsStore.FindThemeAfterRemoval(fallbackRoot, fallbackNames, Array.IndexOf(fallbackNames, "only"));
        AssertEqual("no readable neighbors selects Dark", fallbackNames[fallback.Index], ThemeSettingsStore.DefaultThemeName);
        AssertEqual("fallback uses the embedded definition", fallback.Definition, ThemeSettingsStore.DefaultDefinition);
        AssertEqual("fallback does not read or create a theme file", fallback.Settings, null);
    }

    private static void RunCustomThemeRename(string tempRoot)
    {
        string root = Path.Combine(tempRoot, "theme-rename");
        string settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(root);
        string ThemePath(string name) => PortableConfigurationPaths.ResolveThemeSettingsPath(root, name);
        ThemeSettings palette = ThemeSettingsStore.CreateLightSettings();
        AssertEqual("create rename fixture",
            ThemeSettingsStore.TrySaveCustomTheme(root, "Zulu", palette, originalSettings: null, out string? error), true);
        AssertEqual("create another custom theme",
            ThemeSettingsStore.TrySaveCustomTheme(root, "alpha", palette, originalSettings: null, out error), true);
        File.WriteAllText(settingsPath, """{"Theme":"Zulu","RegexNonBacktrackingMaxAutomataSize":25000}""");
        File.WriteAllText(ThemePath("alpha"), File.ReadAllText(ThemePath("alpha")) + Environment.NewLine,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        byte[] original = File.ReadAllBytes(ThemePath("alpha"));
        byte[] settingsBeforeRename = File.ReadAllBytes(settingsPath);

        foreach (string rejected in new[] { "", "alpha", "ZULU", "LIGHT-THEME", "../unsafe", "CON", "bad name" })
        {
            AssertEqual("rename rejects invalid or conflicting name " + rejected,
                ThemeSettingsStore.TryRenameCustomTheme(root, "alpha", rejected, palette, null, select: false, out _, out error), false);
        }
        AssertEqual("rename rejects preset source",
            ThemeSettingsStore.TryRenameCustomTheme(root, "dark-theme", "not-allowed", palette, null, select: false, out _, out error), false);
        AssertEqual("rename rejects invalid palette",
            ThemeSettingsStore.TryRenameCustomTheme(root, "alpha", "beta", palette, palette with { Text = "#1" },
                select: false, out _, out error), false);

        using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("rename an inactive theme without writing settings",
                ThemeSettingsStore.TryRenameCustomTheme(root, "alpha", "beta", palette, null, select: false, out bool replaced, out error), true);
            AssertEqual("inactive rename does not change selection", replaced, false);
        }
        AssertEqual("rename preserves exact bytes including BOM and whitespace",
            File.ReadAllBytes(ThemePath("beta")).SequenceEqual(original), true);
        AssertEqual("rename removes old file", File.Exists(ThemePath("alpha")), false);
        AssertEqual("inactive rename leaves app settings byte-for-byte unchanged",
            File.ReadAllBytes(settingsPath).SequenceEqual(settingsBeforeRename), true);

        using (var locked = new FileStream(settingsPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("failed active case-only rename restores original spelling",
                ThemeSettingsStore.TryRenameCustomTheme(root, "Zulu", "zulu", palette, null, select: false, out _, out error), false);
            AssertEqual("failed rename and select rolls back edited palette",
                ThemeSettingsStore.TryRenameCustomTheme(root, "beta", "gamma", palette, palette with { Background = "#123456" },
                    select: true, out _, out error), false);
        }
        AssertEqual("failed renames retain the original names",
            string.Join(",", ThemeSettingsStore.GetCustomThemeNames(root)), "beta,Zulu");
        AssertEqual("failed rename retains the original bytes", File.ReadAllBytes(ThemePath("beta")).SequenceEqual(original), true);

        using (var locked = new FileStream(ThemePath("Zulu"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            AssertEqual("locked original rolls back published file and selection",
                ThemeSettingsStore.TryRenameCustomTheme(root, "Zulu", "delta", palette, null, select: false, out bool replaced, out error), false);
            AssertEqual("failed rename reports no committed settings change", replaced, false);
        }
        AssertEqual("file deletion failure restores active theme", ApplicationSettingsStore.LoadOrCreate(settingsPath, out _).Theme, "Zulu");
        AssertEqual("file deletion failure removes published file", File.Exists(ThemePath("delta")), false);

        AssertEqual("allow case-only rename of persisted theme",
            ThemeSettingsStore.TryRenameCustomTheme(root, "Zulu", "zulu", palette, null, select: false,
                out bool selectionChanged, out error), true);
        AssertEqual("case-only rename updates the persisted spelling", selectionChanged, true);
        AssertEqual("renamed theme survives reload", ApplicationSettingsStore.LoadOrCreate(settingsPath, out _).Theme, "zulu");
        AssertEqual("quick menu uses new spelling", string.Join(",", ThemeSettingsStore.GetCustomThemeNames(root)), "beta,zulu");

        ThemeSettings edited = palette with { Background = "#123456" };
        AssertEqual("rename, edit and select together on close",
            ThemeSettingsStore.TryRenameCustomTheme(root, "beta", "omega", palette, edited, select: true, out selectionChanged, out error), true);
        AssertEqual("rename and select reports changed settings", selectionChanged, true);
        AssertEqual("edited palette valid at new name",
            ThemeSettingsStore.TryReadThemeFile("omega", ThemePath("omega"), out ThemeSettings actual, out _, out error), true);
        AssertEqual("rename persists edited palette", actual, edited);
        ApplicationSettings persisted = ApplicationSettingsStore.LoadOrCreate(settingsPath, out error);
        AssertEqual("close selects the renamed theme", persisted.Theme, "omega");
        AssertEqual("renaming preserves the Regex limit", persisted.RegexNonBacktrackingMaxAutomataSize, 25000);
        AssertEqual("rename cleans temporary files", Directory.EnumerateFiles(Path.GetDirectoryName(settingsPath)!, "*.rename-*").Any(), false);
    }

    private static void RunThemeSettingsStore(string tempRoot)
    {
        string themeRoot = Path.Combine(tempRoot, "theme-settings");
        string path = Path.Combine(themeRoot, "dark-theme.lbt");

        ThemePalette created = ThemeSettingsStore.LoadOrCreate(
            ThemeSettingsStore.DefaultThemeName,
            path,
            out string? createError);
        AssertEqual("theme settings create error", createError, null);
        AssertEqual("theme settings default palette", created, ThemeSettingsStore.DefaultPalette);
        AssertEqual("theme settings file created", File.Exists(path), true);
        byte[] createdBytes = File.ReadAllBytes(path);
        AssertEqual(
            "theme settings no bom",
            createdBytes.Length >= 3 && createdBytes[0] == 0xEF && createdBytes[1] == 0xBB && createdBytes[2] == 0xBF,
            false);

        string lightPath = Path.Combine(themeRoot, "built-in-light-theme.lbt");
        ThemePalette createdLight = ThemeSettingsStore.LoadOrCreate(
            ThemeSettingsStore.LightThemeName,
            lightPath,
            out string? lightCreateError);
        AssertEqual("light theme create error", lightCreateError, null);
        AssertEqual("light theme default palette", createdLight, ThemeSettingsStore.LightPalette);
        AssertEqual("light theme native mode", createdLight.NativeMode, ThemeNativeMode.Light);
        AssertEqual("light theme button", createdLight.Button, NativeMethods.RGB(240, 240, 240));
        AssertEqual("light theme grid line", createdLight.GridLine, NativeMethods.RGB(227, 227, 227));
        AssertEqual("light theme disabled text", createdLight.DisabledText, NativeMethods.RGB(109, 109, 109));
        AssertEqual("light theme secondary text", createdLight.SecondaryText, NativeMethods.RGB(96, 96, 96));
        AssertEqual("light theme tooltip background", createdLight.TooltipBackground, NativeMethods.RGB(255, 255, 225));
        AssertEqual("light theme tooltip text", createdLight.TooltipText, NativeMethods.RGB(0, 0, 0));
        AssertEqual("light theme selection text", createdLight.SelectionText, NativeMethods.RGB(255, 255, 255));
        AssertEqual("light theme inactive selection", createdLight.InactiveSelection, NativeMethods.RGB(232, 240, 250));
        AssertEqual("light theme link", createdLight.Link, NativeMethods.RGB(0, 82, 155));
        AssertEqual("light theme focused link", createdLight.LinkFocus, NativeMethods.RGB(0, 45, 100));
        AssertEqual("light theme accent", createdLight.Accent, NativeMethods.RGB(0, 120, 215));
        AssertEqual("light theme progress", createdLight.Progress, NativeMethods.RGB(128, 196, 244));
        AssertEqual("light theme interactive border", createdLight.InteractiveBorder, NativeMethods.RGB(0, 0, 0));
        AssertEqual("light theme pressed control", createdLight.Pressed, NativeMethods.RGB(218, 218, 218));
        AssertEqual("light theme file created", File.Exists(lightPath), true);

        string highContrastPath = Path.Combine(themeRoot, "built-in-high-contrast-theme.lbt");
        ThemeDefinition createdHighContrast = ThemeSettingsStore.LoadDefinitionOrCreate(
            ThemeSettingsStore.HighContrastThemeName,
            highContrastPath,
            out string? highContrastCreateError);
        AssertEqual("high contrast theme create error", highContrastCreateError, null);
        AssertEqual("high contrast theme native mode", createdHighContrast.NativeMode, ThemeNativeMode.System);
        AssertEqual("high contrast theme uses system colors", createdHighContrast.UsesSystemColors, true);
        AssertEqual("created high contrast theme opts into fallback", createdHighContrast.FollowsWindowsHighContrast, true);
        AssertEqual("high contrast theme file created", File.Exists(highContrastPath), true);
        AssertEqual("high contrast theme no bom", HasUtf8Bom(File.ReadAllBytes(highContrastPath)), false);

        ThemeDefinition loadedHighContrast = ThemeSettingsStore.LoadDefinitionOrCreate(
            ThemeSettingsStore.HighContrastThemeName,
            highContrastPath,
            out string? highContrastLoadError);
        AssertEqual("high contrast definition round trip", loadedHighContrast, createdHighContrast);
        AssertEqual("high contrast reload error", highContrastLoadError, null);
        ThemePalette deterministicHighContrast = loadedHighContrast.ResolveEffectivePalette(true, index => 1_000 + index);
        AssertEqual(
            "high contrast background resolves Window",
            deterministicHighContrast.Background,
            1_000 + NativeMethods.COLOR_WINDOW);
        AssertEqual(
            "high contrast text resolves WindowText",
            deterministicHighContrast.Text,
            1_000 + NativeMethods.COLOR_WINDOWTEXT);
        AssertEqual(
            "high contrast selection resolves Highlight",
            deterministicHighContrast.Selection,
            1_000 + NativeMethods.COLOR_HIGHLIGHT);
        AssertEqual(
            "high contrast selection text resolves HighlightText",
            deterministicHighContrast.SelectionText,
            1_000 + NativeMethods.COLOR_HIGHLIGHTTEXT);
        AssertEqual(
            "high contrast links resolve HotLight",
            deterministicHighContrast.Link,
            1_000 + NativeMethods.COLOR_HOTLIGHT);

        string builtInRoot = Path.Combine(themeRoot, "built-ins");
        ThemeSettingsStore.EnsureBuiltInThemeFiles(builtInRoot, out string? builtInCreateError);
        string builtInDarkPath = PortableConfigurationPaths.ResolveThemeSettingsPath(
            builtInRoot,
            ThemeSettingsStore.DefaultThemeName);
        string builtInLightPath = PortableConfigurationPaths.ResolveThemeSettingsPath(
            builtInRoot,
            ThemeSettingsStore.LightThemeName);
        string builtInHighContrastPath = PortableConfigurationPaths.ResolveThemeSettingsPath(
            builtInRoot,
            ThemeSettingsStore.HighContrastThemeName);
        AssertEqual("built-in themes create error", builtInCreateError, null);
        AssertEqual("built-in dark theme created", File.Exists(builtInDarkPath), true);
        AssertEqual("built-in light theme created", File.Exists(builtInLightPath), true);
        AssertEqual("built-in high contrast theme created", File.Exists(builtInHighContrastPath), true);
        AssertEqual(
            "built-in light theme no bom",
            HasUtf8Bom(File.ReadAllBytes(builtInLightPath)),
            false);
        AssertEqual(
            "built-in high contrast theme no bom",
            HasUtf8Bom(File.ReadAllBytes(builtInHighContrastPath)),
            false);

        ThemeSettings customizedBuiltInLight = ThemeSettingsStore.CreateLightSettings();
        customizedBuiltInLight.Background = "#010203";
        WriteThemeSettings(builtInLightPath, customizedBuiltInLight);
        ThemeSettingsStore.EnsureBuiltInThemeFiles(builtInRoot, out string? recreateError);
        ThemePalette preservedBuiltInLight = ThemeSettingsStore.LoadOrCreate(
            ThemeSettingsStore.LightThemeName,
            builtInLightPath,
            out string? preservedError);
        AssertEqual("built-in themes recreate error", recreateError, null);
        AssertEqual("existing light theme load error", preservedError, null);
        AssertEqual(
            "existing light theme is not overwritten",
            preservedBuiltInLight.Background,
            NativeMethods.RGB(1, 2, 3));

        ThemeSettings customSettings = ThemeSettingsStore.CreateDefaultSettings();
        customSettings.NativeMode = "Light";
        customSettings.Background = "#010203";
        customSettings.Focus = "#A1B2C3";
        string customPath = Path.Combine(themeRoot, "light-theme.lbt");
        WriteThemeSettings(customPath, customSettings);
        ThemePalette custom = ThemeSettingsStore.LoadOrCreate(
            "light-theme",
            customPath,
            out string? customError);
        AssertEqual("theme settings custom error", customError, null);
        AssertEqual("theme settings custom native mode", custom.NativeMode, ThemeNativeMode.Light);
        AssertEqual("theme settings custom background", custom.Background, NativeMethods.RGB(1, 2, 3));
        AssertEqual("theme settings custom focus", custom.Focus, NativeMethods.RGB(0xA1, 0xB2, 0xC3));

        ThemeSettings mixedSettings = ThemeSettingsStore.CreateDefaultSettings();
        mixedSettings.NativeMode = "System";
        mixedSettings.Background = "system:window";
        AssertEqual(
            "theme settings accept mixed fixed and system colors",
            ThemeSettingsStore.TryCreateDefinition(
                mixedSettings,
                out ThemeDefinition mixedDefinition,
                out string? mixedError),
            true);
        AssertEqual("theme settings mixed palette error", mixedError, null);
        AssertEqual("theme settings mixed palette uses system colors", mixedDefinition.UsesSystemColors, true);
        ThemePalette resolvedMixed = mixedDefinition.ResolvePalette(index => 2_000 + index);
        AssertEqual(
            "theme settings resolve case-insensitive system color",
            resolvedMixed.Background,
            2_000 + NativeMethods.COLOR_WINDOW);
        AssertEqual(
            "theme settings preserve fixed color beside system color",
            resolvedMixed.Text,
            NativeMethods.RGB(241, 241, 241));
        AssertEqual(
            "custom system colors are not replaced by high contrast fallback",
            mixedDefinition.ResolveEffectivePalette(false, index => 2_000 + index),
            mixedDefinition.ResolvePalette(index => 2_000 + index));

        AssertInvalidThemeSettings(path, "{not-json", "invalid json");
        AssertInvalidThemeSettings(path, "{}", "missing palette");

        ThemeSettings invalidColor = ThemeSettingsStore.CreateDefaultSettings();
        invalidColor.Background = "#010203";
        invalidColor.Text = "white";
        AssertInvalidThemeSettings(
            path,
            JsonSerializer.Serialize(invalidColor, LogBladeJsonSerializerContext.Default.ThemeSettings),
            "invalid color");

        ThemeSettings invalidMode = ThemeSettingsStore.CreateDefaultSettings();
        invalidMode.NativeMode = "2";
        AssertInvalidThemeSettings(
            path,
            JsonSerializer.Serialize(invalidMode, LogBladeJsonSerializerContext.Default.ThemeSettings),
            "invalid native mode");

        ThemeSettings invalidSystemColor = ThemeSettingsStore.CreateDefaultSettings();
        invalidSystemColor.Background = "System:NotAColor";
        AssertInvalidThemeSettings(
            path,
            JsonSerializer.Serialize(invalidSystemColor, LogBladeJsonSerializerContext.Default.ThemeSettings),
            "invalid system color");

        string invalidLightPath = Path.Combine(themeRoot, "invalid-light-theme.lbt");
        ThemeSettings invalidLight = ThemeSettingsStore.CreateLightSettings();
        invalidLight.Button = null;
        AssertInvalidThemeSettings(
            "LIGHT-THEME",
            invalidLightPath,
            JsonSerializer.Serialize(invalidLight, LogBladeJsonSerializerContext.Default.ThemeSettings),
            "invalid light theme with uppercase name",
            ThemeSettingsStore.LightPalette);
        AssertEqual("uppercase preset resolves to the canonical file",
            Path.GetFileName(ThemeSettingsStore.GetStorePath("LIGHT-THEME")), "light-theme.lbt");
        AssertEqual("custom theme keeps its filename casing",
            Path.GetFileName(ThemeSettingsStore.GetStorePath("My-theme")), "My-theme.lbt");
        string? lightMenuName = ViewerWindow.GetThemeName(ViewerWindow.GetThemeMenuCommand("LIGHT-THEME", []), []);
        AssertEqual("checked menu item resolves to canonical preset", lightMenuName, ThemeSettingsStore.LightThemeName);
        AssertEqual("checked Light can load the repaired palette",
            ThemeSettingsStore.LoadOrCreate(lightMenuName!, invalidLightPath, out string? repairedLightError), ThemeSettingsStore.LightPalette);
        AssertEqual("checked Light loads without error after recovery", repairedLightError, null);

        string invalidHighContrastPath = Path.Combine(themeRoot, "invalid-high-contrast-theme.lbt");
        ThemeSettings invalidHighContrast = ThemeSettingsStore.CreateHighContrastSettings();
        invalidHighContrast.SelectionText = "System:UnknownSelectionText";
        AssertInvalidThemeSettings(
            ThemeSettingsStore.HighContrastThemeName,
            invalidHighContrastPath,
            JsonSerializer.Serialize(
                invalidHighContrast,
                LogBladeJsonSerializerContext.Default.ThemeSettings),
            "invalid high contrast theme",
            ThemeSettingsStore.HighContrastPalette);

        AssertThemeRecoveryFailures(themeRoot);

        string missingPath = Path.Combine(themeRoot, "missing-theme.lbt");
        ThemePalette missing = ThemeSettingsStore.LoadOrCreate("missing-theme", missingPath, out string? missingError);
        AssertEqual("missing named theme reports error", missingError is not null, true);
        AssertEqual("missing named theme uses default palette", missing, ThemeSettingsStore.DefaultPalette);
        AssertEqual("missing named theme is not created", File.Exists(missingPath), false);

        bool traversalRejected = false;
        try
        {
            PortableConfigurationPaths.ResolveThemeSettingsPath(themeRoot, "../outside");
        }
        catch (ArgumentException)
        {
            traversalRejected = true;
        }

        AssertEqual("theme path traversal rejected", traversalRejected, true);
        AssertEqual(
            "theme named app does not collide with application settings",
            PortableConfigurationPaths.ResolveThemeSettingsPath(themeRoot, "app"),
            Path.Combine(themeRoot, ".local", "app.lbt"));
    }

    private static bool HasUtf8Bom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    private static void AssertInvalidThemeSettings(string path, string json, string label)
        => AssertInvalidThemeSettings(
            ThemeSettingsStore.DefaultThemeName,
            path,
            json,
            label,
            ThemeSettingsStore.DefaultPalette);

    private static void AssertInvalidThemeSettings(
        string themeName,
        string path,
        string json,
        string label,
        ThemePalette restoredPalette)
    {
        string directory = Path.GetDirectoryName(path) ?? ".";
        string backupPattern = Path.GetFileNameWithoutExtension(path) + ".backup-*" + Path.GetExtension(path);
        HashSet<string> previousBackups = Directory.Exists(directory)
            ? Directory.GetFiles(directory, backupPattern).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        byte[] invalidBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(path, invalidBytes);
        ThemePalette palette = ThemeSettingsStore.LoadOrCreate(
            themeName,
            path,
            out string? error);
        AssertEqual("theme settings " + label + " reports error", error is not null, true);
        AssertEqual("theme settings " + label + " uses complete default palette", palette, ThemeSettingsStore.DefaultPalette);
        AssertContentContains("theme settings " + label, error!, "backed up to");

        string[] newBackups = Directory.GetFiles(directory, backupPattern)
            .Where(candidate => !previousBackups.Contains(candidate))
            .ToArray();
        AssertEqual("theme settings " + label + " backup count", newBackups.Length, 1);
        AssertByteSequence(
            "theme settings " + label + " backup content",
            File.ReadAllBytes(newBackups[0]),
            invalidBytes);

        ThemePalette reopened = ThemeSettingsStore.LoadOrCreate(themeName, path, out string? reopenedError);
        AssertEqual("theme settings " + label + " reopened error", reopenedError, null);
        AssertEqual("theme settings " + label + " restored palette", reopened, restoredPalette);
        AssertEqual("theme settings " + label + " restored without bom", HasUtf8Bom(File.ReadAllBytes(path)), false);
    }

    private static void AssertThemeRecoveryFailures(string themeRoot)
    {
        const string invalidJson = "{not-json";
        byte[] invalidBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(invalidJson);

        string backupFailurePath = Path.Combine(themeRoot, "backup-failure-theme.lbt");
        File.WriteAllBytes(backupFailurePath, invalidBytes);
        ThemePalette backupFailurePalette;
        string? backupFailureError;
        using (var locked = new FileStream(
            backupFailurePath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None))
        {
            backupFailurePalette = ThemeSettingsStore.LoadOrCreate(
                ThemeSettingsStore.DefaultThemeName,
                backupFailurePath,
                out backupFailureError);
        }

        AssertEqual("theme backup failure palette", backupFailurePalette, ThemeSettingsStore.DefaultPalette);
        AssertContentContains("theme backup failure", backupFailureError!, "Could not back up");
        AssertByteSequence("theme backup failure preserves original", File.ReadAllBytes(backupFailurePath), invalidBytes);
        AssertEqual(
            "theme backup failure creates no backup",
            Directory.GetFiles(themeRoot, "backup-failure-theme.backup-*.lbt").Length,
            0);

        string replaceFailurePath = Path.Combine(themeRoot, "replace-failure-theme.lbt");
        File.WriteAllBytes(replaceFailurePath, invalidBytes);
        ThemePalette replaceFailurePalette;
        string? replaceFailureError;
        using (var locked = new FileStream(
            replaceFailurePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read))
        {
            replaceFailurePalette = ThemeSettingsStore.LoadOrCreate(
                ThemeSettingsStore.DefaultThemeName,
                replaceFailurePath,
                out replaceFailureError);
        }

        AssertEqual("theme replace failure palette", replaceFailurePalette, ThemeSettingsStore.DefaultPalette);
        AssertContentContains("theme replace failure", replaceFailureError!, "could not be replaced");
        AssertByteSequence("theme replace failure preserves original", File.ReadAllBytes(replaceFailurePath), invalidBytes);
        string[] replaceBackups = Directory.GetFiles(themeRoot, "replace-failure-theme.backup-*.lbt");
        AssertEqual("theme replace failure backup count", replaceBackups.Length, 1);
        AssertByteSequence("theme replace failure backup content", File.ReadAllBytes(replaceBackups[0]), invalidBytes);
        AssertEqual(
            "theme replace failure removes temporary file",
            Directory.GetFiles(themeRoot, "replace-failure-theme.lbt.tmp-*").Length,
            0);
    }

    private static void WriteThemeSettings(string path, ThemeSettings settings)
    {
        string json = JsonSerializer.Serialize(settings, LogBladeJsonSerializerContext.Default.ThemeSettings);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void RunPortableConfigurationPaths(string tempRoot)
    {
        string portableParent = Path.Combine(tempRoot, "portable-parent");
        string portableRoot = Path.Combine(portableParent, "app");
        string logRoot = Path.Combine(tempRoot, "logs");
        string legacyDirectory = Path.Combine(logRoot, ".local");
        Directory.CreateDirectory(portableRoot);
        Directory.CreateDirectory(legacyDirectory);
        File.WriteAllText(Path.Combine(portableParent, "build.ps1"), string.Empty);
        File.WriteAllText(Path.Combine(legacyDirectory, "parser-rules.json"), "legacy");
        File.WriteAllText(Path.Combine(legacyDirectory, "highlighting-rules.json"), "legacy");

        string previousWorkingDirectory = Directory.GetCurrentDirectory();
        string settingsPath;
        string parserPath;
        string highlightPath;
        string themePath;
        try
        {
            Directory.SetCurrentDirectory(logRoot);
            settingsPath = PortableConfigurationPaths.ResolveApplicationSettingsPath(portableRoot);
            parserPath = PortableConfigurationPaths.ResolveParserRulesPath(portableRoot);
            highlightPath = PortableConfigurationPaths.ResolveHighlightRulesPath(portableRoot);
            themePath = PortableConfigurationPaths.ResolveThemeSettingsPath(portableRoot, "dark-theme");
        }
        finally
        {
            Directory.SetCurrentDirectory(previousWorkingDirectory);
        }

        string expectedPortableDirectory = Path.Combine(portableRoot, ".local");
        AssertEqual(
            "portable application settings path ignores log working directory",
            settingsPath,
            Path.Combine(expectedPortableDirectory, "app-settings.json"));
        AssertEqual(
            "portable parser path ignores log working directory",
            parserPath,
            Path.Combine(expectedPortableDirectory, "parser-rules.json"));
        AssertEqual(
            "portable highlighting path ignores log working directory",
            highlightPath,
            Path.Combine(expectedPortableDirectory, "highlighting-rules.json"));
        AssertEqual(
            "portable theme path ignores log working directory",
            themePath,
            Path.Combine(expectedPortableDirectory, "dark-theme.lbt"));
        AssertEqual(
            "portable configuration files share directory",
            Path.GetDirectoryName(settingsPath),
            Path.GetDirectoryName(parserPath));
        AssertEqual(
            "portable rule files share directory",
            Path.GetDirectoryName(parserPath),
            Path.GetDirectoryName(highlightPath));

        string repoRoot = Path.Combine(tempRoot, "repo");
        string developmentBase = Path.Combine(repoRoot, "artifacts", "build");
        Directory.CreateDirectory(developmentBase);
        File.WriteAllText(Path.Combine(repoRoot, "build.ps1"), string.Empty);

        AssertEqual(
            "development application settings path stays beside executable",
            PortableConfigurationPaths.ResolveApplicationSettingsPath(developmentBase),
            Path.Combine(developmentBase, ".local", "app-settings.json"));
        AssertEqual(
            "development parser path stays beside executable",
            PortableConfigurationPaths.ResolveParserRulesPath(developmentBase),
            Path.Combine(developmentBase, ".local", "parser-rules.json"));
        AssertEqual(
            "development highlighting path stays beside executable",
            PortableConfigurationPaths.ResolveHighlightRulesPath(developmentBase),
            Path.Combine(developmentBase, ".local", "highlighting-rules.json"));
        AssertEqual(
            "development theme path stays beside executable",
            PortableConfigurationPaths.ResolveThemeSettingsPath(developmentBase, "dark-theme"),
            Path.Combine(developmentBase, ".local", "dark-theme.lbt"));
    }

    private static void RunConfigurationRuleStores(string tempRoot)
    {
        string storeDirectory = Path.Combine(tempRoot, "configuration-rule-stores");
        Directory.CreateDirectory(storeDirectory);
        string parserPath = Path.Combine(storeDirectory, "parser-rules.json");
        string highlightPath = Path.Combine(storeDirectory, "highlighting-rules.json");

        AssertEqual(
            "missing parser rules load",
            DisplayParserRuleStore.TryLoad(parserPath, out List<DisplayParserRule> missingParserRules, out Exception? missingParserError),
            true);
        AssertEqual("missing parser rules are empty", missingParserRules.Count, 0);
        AssertEqual("missing parser rules have no error", missingParserError is null, true);

        var parserRules = new List<DisplayParserRule>
        {
            new()
            {
                Name = "Current",
                FileNameRegex = @"current-.*\.log",
                Stages = new List<DisplayParserStage>
                {
                    new()
                    {
                        Mode = DisplayParserMode.Regex,
                        Rule = "(.*)",
                        Template = "$0"
                    }
                }
            }
        };
        File.WriteAllText(
            parserPath,
            System.Text.Json.JsonSerializer.Serialize(
                parserRules,
                LogBladeJsonSerializerContext.Default.ListDisplayParserRule),
            new UTF8Encoding(false));
        AssertEqual(
            "valid parser rules load",
            DisplayParserRuleStore.TryLoad(parserPath, out List<DisplayParserRule> loadedParserRules, out Exception? parserError),
            true);
        AssertEqual("valid parser rule count", loadedParserRules.Count, 1);
        AssertEqual("valid parser rule name", loadedParserRules[0].Name, "Current");
        AssertEqual("valid parser rule file name regex", loadedParserRules[0].FileNameRegex, @"current-.*\.log");
        AssertEqual("valid parser rules have no error", parserError is null, true);

        File.WriteAllText(parserPath, "{broken", new UTF8Encoding(false));
        AssertEqual(
            "corrupt parser rules fail",
            DisplayParserRuleStore.TryLoad(parserPath, out _, out Exception? corruptParserError),
            false);
        AssertEqual("corrupt parser rules report error", corruptParserError is not null, true);

        var highlightRules = new List<HighlightRule>
        {
            new()
            {
                Pattern = "ERROR",
                Bold = true
            }
        };
        File.WriteAllText(
            highlightPath,
            System.Text.Json.JsonSerializer.Serialize(
                highlightRules,
                LogBladeJsonSerializerContext.Default.ListHighlightRule),
            new UTF8Encoding(false));
        AssertEqual(
            "valid highlighting rules load",
            HighlightRuleStore.TryLoad(highlightPath, out List<HighlightRule> loadedHighlightRules, out Exception? highlightError),
            true);
        AssertEqual("valid highlighting rule count", loadedHighlightRules.Count, 1);
        AssertEqual("valid highlighting pattern", loadedHighlightRules[0].Pattern, "ERROR");
        AssertEqual("valid highlighting rules have no error", highlightError is null, true);

        using (var locked = new FileStream(highlightPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            AssertEqual(
                "locked highlighting rules fail",
                HighlightRuleStore.TryLoad(highlightPath, out _, out Exception? lockedHighlightError),
                false);
            AssertEqual("locked highlighting rules report error", lockedHighlightError is IOException, true);
        }
    }

    private static void RunHighlightRulesSave(string tempRoot)
    {
        string directory = Path.Combine(tempRoot, "highlighting-save");
        string path = Path.Combine(directory, "highlighting.json");
        HighlightRuleStore.Save(path, [new HighlightRule { Pattern = "before" }]);
        ulong previousFile = FileId();
        HighlightRuleStore.Save(path, [new HighlightRule { Pattern = "after" }, new HighlightRule { Pattern = "added" }]);
        AssertEqual("saving highlighting rules replaces the file instead of writing over it", FileId() == previousFile, false);
        AssertEqual("saved highlighting rules load", HighlightRuleStore.TryLoad(path, out List<HighlightRule> rules, out _), true);
        AssertEqual("saved highlighting patterns", string.Join(",", rules.Select(rule => rule.Pattern)), "after,added");

        byte[] saved = File.ReadAllBytes(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Exception? error = null;
            try
            {
                HighlightRuleStore.Save(path, []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                error = ex;
            }

            AssertEqual("a locked highlighting file reports the error", error is not null, true);
        }

        AssertEqual("a failed save keeps the highlighting rules", File.ReadAllBytes(path).SequenceEqual(saved), true);
        AssertEqual("saves leave no temporary file", Directory.GetFiles(directory).Length, 1);

        ulong FileId() => RestoreFileVersion.Read(path)!.Value.FileId;
    }

    private static DisplayParserRule JsonParser(string template) => new()
    {
        Name = "smoke",
        Stages = new List<DisplayParserStage>
        {
            new()
            {
                Mode = DisplayParserMode.Json,
                Rule = template
            }
        }
    };

    private static string WriteLog(string tempRoot, string name, string content)
    {
        string path = Path.Combine(tempRoot, name);
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static byte[] CreateUtf8BomContent(string text)
    {
        byte[] preamble = Encoding.UTF8.GetPreamble();
        byte[] payload = Encoding.UTF8.GetBytes(text);
        byte[] content = new byte[preamble.Length + payload.Length];
        preamble.CopyTo(content, 0);
        payload.CopyTo(content, preamble.Length);
        return content;
    }

    private static string DecodeContent(byte[] content, DetectedEncodingInfo detectedEncoding) =>
        detectedEncoding.Encoding.GetString(
            content,
            checked((int)detectedEncoding.DataOffset),
            checked(content.Length - (int)detectedEncoding.DataOffset));

    private static void AssertByteSequence(string name, byte[] actual, byte[] expected)
    {
        AssertEqual(name + " length", actual.Length, expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            if (actual[i] != expected[i])
            {
                throw new InvalidOperationException($"{name} byte {i}: expected '{expected[i]}', got '{actual[i]}'.");
            }
        }
    }

    private static void AssertThrowsCancellation(string name, Action action)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new InvalidOperationException(name + ": expected cancellation.");
    }

    private static void AssertWordSelection(string name, string text, string clickNeedle, string expected)
    {
        int charIndex = text.IndexOf(clickNeedle, StringComparison.Ordinal);
        if (charIndex < 0)
        {
            throw new InvalidOperationException(name + ": click needle not found.");
        }

        AssertEqual(
            name + " selected",
            ViewportPaneWindow.TryGetWordSelection(text, charIndex, out int start, out int end),
            true);
        AssertEqual(name, text.Substring(start, end - start), expected);
    }

    private static void AssertWordDragSelection(string name, string text, string initialNeedle, string focusNeedle, string expected)
    {
        int initialIndex = text.IndexOf(initialNeedle, StringComparison.Ordinal);
        if (initialIndex < 0)
        {
            throw new InvalidOperationException(name + ": initial needle not found.");
        }

        int focusIndex = text.IndexOf(focusNeedle, StringComparison.Ordinal);
        if (focusIndex < 0)
        {
            throw new InvalidOperationException(name + ": focus needle not found.");
        }

        if (!ViewportPaneWindow.TryGetWordSelection(text, initialIndex, out int wordStart, out int wordEnd))
        {
            throw new InvalidOperationException(name + ": initial word not found.");
        }

        ViewportPaneWindow.SnapWordSelectionForDrag(text, wordStart, wordEnd, focusIndex, out int anchor, out int focus);
        int start = Math.Min(anchor, focus);
        int end = Math.Max(anchor, focus);
        AssertEqual(name, text.Substring(start, end - start), expected);
    }

    private static void AssertNonWordDragSelection(string name, string text, string initialNeedle, string focusNeedle, string expected)
    {
        int initialIndex = text.IndexOf(initialNeedle, StringComparison.Ordinal);
        if (initialIndex < 0)
        {
            throw new InvalidOperationException(name + ": initial needle not found.");
        }

        int focusIndex = text.IndexOf(focusNeedle, StringComparison.Ordinal);
        if (focusIndex < 0)
        {
            throw new InvalidOperationException(name + ": focus needle not found.");
        }

        if (!ViewportPaneWindow.TryGetSingleCharacterSelection(text, initialIndex, out int charStart, out int charEnd))
        {
            throw new InvalidOperationException(name + ": initial character not found.");
        }

        ViewportPaneWindow.SnapWordSelectionForDrag(text, charStart, charEnd, focusIndex, out int anchor, out int focus);
        int start = Math.Min(anchor, focus);
        int end = Math.Max(anchor, focus);
        AssertEqual(name, text.Substring(start, end - start), expected);
    }

    private static void AssertSingleCharacterSelection(string name, string text, string clickNeedle, string expected)
    {
        int charIndex = text.IndexOf(clickNeedle, StringComparison.Ordinal);
        if (charIndex < 0)
        {
            throw new InvalidOperationException(name + ": click needle not found.");
        }

        AssertSingleCharacterSelectionAtIndex(name, text, charIndex, expected);
    }

    private static void AssertSingleCharacterSelectionAtIndex(string name, string text, int charIndex, string expected)
    {
        AssertEqual(
            name + " selected",
            ViewportPaneWindow.TryGetSingleCharacterSelection(text, charIndex, out int start, out int end),
            true);
        AssertEqual(name, text.Substring(start, end - start), expected);
    }

    private static void AssertEqual<T>(string name, T actual, T expected)
    {
        if (!EqualityComparer<T>.Default.Equals(actual, expected))
        {
            throw new InvalidOperationException($"{name}: expected '{expected}', got '{actual}'.");
        }
    }

    private static void AssertThrows<TException>(string name, Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"{name}: expected exception {typeof(TException).Name}.");
    }

    private static void AssertNear(string name, double actual, double expected, double tolerance)
    {
        if (Math.Abs(actual - expected) > tolerance)
        {
            throw new InvalidOperationException($"{name}: expected '{expected}' +/- '{tolerance}', got '{actual}'.");
        }
    }

    private static void AssertSequence(string name, IReadOnlyList<string> actual, params string[] expected)
    {
        AssertEqual(name + " count", actual.Count, expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertEqual(name + " [" + i + "]", actual[i], expected[i]);
        }
    }

    private static void AssertSelectedRows(
        string name,
        IReadOnlyList<ViewportSelectedRow> actual,
        params string[] expected)
    {
        AssertEqual(name + " count", actual.Count, expected.Length);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertEqual(name + " [" + i + "]", actual[i].Text, expected[i]);
        }
    }
}

internal sealed class CountingRecordSource : ILogRecordSource
{
    private readonly IReadOnlyList<LogViewportRecord> _records;
    private readonly IReadOnlyList<string> _columnHeaders;
    private readonly List<LogViewportRecord> _current = new();
    private int _top;
    private int _windowCount;

    public CountingRecordSource(
        IReadOnlyList<LogViewportRecord> records,
        IReadOnlyList<string>? columnHeaders = null)
    {
        _records = records;
        _columnHeaders = columnHeaders ?? Array.Empty<string>();
    }

    public int NextCalls { get; private set; }
    public int PreviousCalls { get; private set; }
    public int LastNextCount { get; private set; }
    public string SourceName => "memory.log";
    public string EncodingName => "memory";
    public long DataOffset => 0;
    public long FileSize => _records.Count == 0 ? 0 : _records[^1].NextOffset;
    public long ConfirmedFileSize => FileSize;
    public long TopOffset => _current.Count == 0 ? 0 : _current[0].Key.StartOffset;
    public long ViewportBytes => _current.Count == 0 ? 0 : _current[^1].NextOffset - TopOffset;
    public double ScrollPercentage
    {
        get
        {
            int maxTop = Math.Max(0, _records.Count - Math.Max(1, _windowCount));
            return maxTop == 0 ? 0d : (_top * 100d) / maxTop;
        }
    }
    public bool HasContent => _records.Count > 0;
    public bool IsAtEnd => _top + _current.Count >= _records.Count;
    public int AnchorCharacterIndex => 0;
    public IReadOnlyList<string> ColumnHeaders => _columnHeaders;
    public IReadOnlyList<LogViewportRecord> CurrentRecords => _current;

    public IReadOnlyList<LogViewportRecord> ReadNextRecords(int count)
    {
        NextCalls++;
        LastNextCount = count;
        int maxTop = Math.Max(0, _records.Count - Math.Max(1, _windowCount));
        Load(Math.Min(maxTop, _top + Math.Max(1, count)), _windowCount);
        return CurrentRecords;
    }

    public IReadOnlyList<LogViewportRecord> ReadPreviousRecords(int count)
    {
        PreviousCalls++;
        Load(Math.Max(0, _top - Math.Max(1, count)), _windowCount);
        return CurrentRecords;
    }

    public IReadOnlyList<LogViewportRecord> ReadFromPercentage(double percentage, int count)
    {
        int windowCount = Math.Max(1, count);
        int maxTop = Math.Max(0, _records.Count - windowCount);
        int top = percentage >= 100d
            ? maxTop
            : (int)((Math.Clamp(percentage, 0d, 100d) / 100d) * maxTop);
        Load(top, windowCount);
        return CurrentRecords;
    }

    public IEnumerable<LogViewportRecord> EnumerateRecords(LogRecordKey? start, LogRecordKey? end)
    {
        for (int i = 0; i < _records.Count; i++)
        {
            LogViewportRecord record = _records[i];
            if (start.HasValue && record.Key.CompareTo(start.Value) < 0)
            {
                continue;
            }

            if (end.HasValue && record.Key.CompareTo(end.Value) > 0)
            {
                yield break;
            }

            yield return record;
        }
    }

    public ILogRecordSource CloneForWorker()
    {
        var clone = new CountingRecordSource(_records, _columnHeaders);
        clone.Load(_top, _windowCount);
        return clone;
    }

    public void ResetCalls()
    {
        NextCalls = 0;
        PreviousCalls = 0;
        LastNextCount = 0;
    }

    public void Dispose()
    {
        _current.Clear();
    }

    private void Load(int top, int count)
    {
        _top = Math.Clamp(top, 0, Math.Max(0, _records.Count - 1));
        _windowCount = Math.Max(1, count);
        _current.Clear();
        int end = Math.Min(_records.Count, _top + _windowCount);
        for (int i = _top; i < end; i++)
        {
            _current.Add(_records[i]);
        }
    }
}
