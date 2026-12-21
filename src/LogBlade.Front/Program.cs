using System;
using System.Collections.Generic;
using System.IO;

internal enum StartupContentKind
{
    Untitled,
    File,
    PastedStdin
}

internal readonly record struct StartupContentSelection(
    StartupContentKind Kind,
    string? FilePath,
    string? RestoredParserRuleName,
    bool ClearSavedFileState,
    bool ConsumeSavedFileState);

internal static class StartupContentSelector
{
    internal const string PastedStdinArgument = "--pasted-stdin";

    internal static StartupContentSelection Select(
        IReadOnlyList<string> args,
        LastOpenedFileState? savedFileState,
        Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(fileExists);
        if (args.Count > 0)
        {
            return string.Equals(args[0], PastedStdinArgument, StringComparison.Ordinal)
                ? new StartupContentSelection(
                    StartupContentKind.PastedStdin,
                    null,
                    RestoredParserRuleName: null,
                    ClearSavedFileState: false,
                    ConsumeSavedFileState: false)
                : new StartupContentSelection(
                    StartupContentKind.File,
                    args[0],
                    RestoredParserRuleName: null,
                    ClearSavedFileState: false,
                    ConsumeSavedFileState: false);
        }

        if (savedFileState is not LastOpenedFileState savedState)
        {
            return new StartupContentSelection(
                StartupContentKind.Untitled,
                null,
                RestoredParserRuleName: null,
                ClearSavedFileState: false,
                ConsumeSavedFileState: false);
        }

        string savedFilePath = savedState.FilePath;
        if (string.IsNullOrWhiteSpace(savedFilePath))
        {
            return new StartupContentSelection(
                StartupContentKind.Untitled,
                null,
                RestoredParserRuleName: null,
                ClearSavedFileState: true,
                ConsumeSavedFileState: false);
        }

        return fileExists(savedFilePath)
            ? new StartupContentSelection(
                StartupContentKind.File,
                savedFilePath,
                savedState.ParserRuleName,
                ClearSavedFileState: false,
                ConsumeSavedFileState: true)
            : new StartupContentSelection(
                StartupContentKind.Untitled,
                null,
                RestoredParserRuleName: null,
                ClearSavedFileState: true,
                ConsumeSavedFileState: false);
    }
}

internal static class Program
{
    internal const string AppTitle = "LogBlade";
    internal const string PastedStdinArgument = StartupContentSelector.PastedStdinArgument;

    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        AppLog.Instance.Info("startup.begin", "begin", new LogField("argsCount", args.Length.ToString()));

        bool sessionRequested = args.Length > 0 && args[0] == DocumentSessionStartup.SessionArgument;
        if (sessionRequested ? args.Length < 2 : args.Length > 1)
        {
            AppLog.Instance.Error("startup.args_invalid", "invalid_arguments", new LogField("argsCount", args.Length.ToString()));
            ShowStartupError("Usage: LogBlade.exe [path]\r\n       LogBlade.exe --session path [path ...]");
            return 1;
        }

        try
        {
            ApplicationSettings settings = ApplicationSettingsStore.LoadOrCreate(out string? settingsError);
            ThemeSettingsStore.EnsureBuiltInThemeFiles(out string? builtInThemeError);
            string themeName = settings.Theme ?? ThemeSettingsStore.DefaultThemeName;
            ThemeDefinition themeDefinition = ThemeSettingsStore.LoadDefinitionOrCreate(
                themeName,
                out string? themeError);
            AppTheme.Initialize(themeDefinition);
            RegexRuntimeConfiguration.Apply(settings.RegexNonBacktrackingMaxAutomataSize);
            if (settingsError is not null)
            {
                AppLog.Instance.Error(
                    "startup.settings_error",
                    "using_default_settings",
                    new LogField("path", ApplicationSettingsStore.StorePath),
                    new LogField("message", settingsError));
            }

            string? themeWarning = null;
            if (builtInThemeError is not null)
            {
                AppLog.Instance.Error(
                    "startup.builtin_theme_error",
                    "could_not_create_builtin_themes",
                    new LogField("message", builtInThemeError));
                themeWarning = "Could not create one or more built-in theme files:" +
                    Environment.NewLine + builtInThemeError;
            }

            if (themeError is not null)
            {
                AppLog.Instance.Error(
                    "startup.theme_error",
                    "using_default_theme",
                    new LogField("theme", themeName),
                    new LogField("message", themeError));
                string loadWarning = "Could not load theme '" + themeName + "': " + themeError +
                    Environment.NewLine + Environment.NewLine +
                    "The built-in dark theme will be used for this session.";
                themeWarning = themeWarning is null
                    ? loadWarning
                    : themeWarning + Environment.NewLine + Environment.NewLine + loadWarning;
            }

            if (themeWarning is not null)
            {
                ShowStartupWarning(themeWarning);
            }

            AppLog.Instance.Info(
                "startup.theme_config",
                "configured",
                new LogField("theme", themeName),
                new LogField("nativeMode", AppTheme.NativeMode.ToString()));

            AppLog.Instance.Info(
                "startup.regex_config",
                "configured",
                new LogField(
                    "maxAutomataSize",
                    settings.RegexNonBacktrackingMaxAutomataSize.ToString()));

            var sessionStore = new DocumentSessionStore(DocumentSessionStore.StorePath);
            if (sessionRequested)
            {
                LogContentSource first = DocumentSessionStartup.OpenFiles(args, ShowStartupWarning);
                new ViewerWindow(first, themeName, documentSessionStore: sessionStore).Run();
                return 0;
            }

            DocumentSessionStartup? startup = null;
            try
            {
                startup = DocumentSessionStartup.Begin(args, sessionStore);
            }
            catch (Exception ex) when (DocumentSessionStartup.IsSessionError(ex))
            {
                ShowStartupWarning("Could not read the document session: " + ex.Message);
            }

            if (startup is not null)
            {
                var host = new ViewerWindow(LogContentSource.FromMemory("Untitled", []), themeName);
                host.Run(startup);
                return 0;
            }

            if (DocumentSessionStartup.IsChildRequest(args))
            {
                // A sibling already claimed this entry or a newer session superseded it.
                return 0;
            }

            LastOpenedFileState? savedFileState = args.Length == 0 ? WindowStateStore.LoadLastOpenedFileState() : null;
            StartupContentSelection contentSelection = StartupContentSelector.Select(args, savedFileState, File.Exists);
            if (contentSelection.ClearSavedFileState && savedFileState is LastOpenedFileState missingState)
            {
                try
                {
                    WindowStateStore.ClearLastOpenedFileStateIfMatches(missingState);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    AppLog.Instance.Error(
                        "window.state.file_clear_failed",
                        "failed",
                        new LogField("path", WindowStateStore.StorePath),
                        new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
                        new LogField("reason", ex.Message));
                }
            }

            LogContentSource contentSource = contentSelection.Kind switch
            {
                StartupContentKind.File => LogContentSource.FromFile(contentSelection.FilePath!),
                StartupContentKind.PastedStdin => ReadPastedContent(),
                _ => LogContentSource.FromMemory("Untitled", Array.Empty<byte>())
            };
            var viewer = new ViewerWindow(
                contentSource,
                themeName,
                contentSelection.ConsumeSavedFileState ? savedFileState : null);
            viewer.Run();
            return 0;
        }
        catch (Exception ex)
        {
            AppLog.Instance.Fatal(
                "runtime.fatal",
                "main_exception",
                new LogField("type", ex.GetType().FullName ?? ex.GetType().Name),
                new LogField("message", ex.Message));
            ShowStartupError("Unexpected runtime fatal: " + ex.Message);
            return 3;
        }
        finally
        {
            AppTheme.Dispose();
            AppLog.Instance.Flush();
        }
    }

    private static LogContentSource ReadPastedContent()
    {
        using Stream input = Console.OpenStandardInput();
        using var content = new MemoryStream();
        input.CopyTo(content);
        if (!content.TryGetBuffer(out ArraySegment<byte> buffer) || buffer.Array is null)
        {
            throw new InvalidOperationException("Could not access pasted text buffer.");
        }

        return LogContentSource.FromMemory("Pasted text", buffer.Array, checked((int)content.Length));
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        Exception? ex = e.ExceptionObject as Exception;
        AppLog.Instance.Fatal(
            "runtime.fatal",
            "unhandled_exception",
            new LogField("type", ex?.GetType().FullName ?? e.ExceptionObject.GetType().FullName ?? "unknown"),
            new LogField("message", ex?.Message ?? e.ExceptionObject.ToString()),
            new LogField("terminating", e.IsTerminating.ToString()));
        AppLog.Instance.Flush();
    }

    private static void ShowStartupError(string message)
    {
        Console.Error.WriteLine(message);
        NativeMethods.MessageBoxW(IntPtr.Zero, message, AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONERROR);
    }

    private static void ShowStartupWarning(string message)
    {
        Console.Error.WriteLine(message);
        NativeMethods.MessageBoxW(IntPtr.Zero, message, AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONWARNING);
    }
}
