using System;
using System.Collections.Generic;

internal enum ConfigurationWindowCloseResult
{
    None,
    Closed,
    KeptOpen
}

internal static class AuxiliaryWindowRegistry
{
    private static readonly List<IntPtr> s_openWindows = new();
    private static readonly HashSet<IntPtr> s_hiddenByMainWindow = new();
    private static readonly Dictionary<IntPtr, (Func<bool>? TryClose, Func<bool>? HasUnsavedChanges)> s_configurationWindows = new();
    private static bool s_mainWindowMinimized;

    public static void Register(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || s_openWindows.Contains(hwnd))
        {
            return;
        }

        s_openWindows.Add(hwnd);
        if (s_mainWindowMinimized)
        {
            s_hiddenByMainWindow.Add(hwnd);
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
        }
    }

    // The parser manager and the row details participate in shortcuts but have no uncommitted draft to resolve.
    public static void RegisterConfigurationWindow(
        IntPtr hwnd, Func<bool>? tryClose = null, Func<bool>? hasUnsavedChanges = null)
    {
        Register(hwnd);
        if (hwnd != IntPtr.Zero)
        {
            s_configurationWindows[hwnd] = (tryClose, hasUnsavedChanges);
        }
    }

    // Answers without closing an editor or asking the user.
    public static bool HasUnsavedChanges()
    {
        foreach (IntPtr hwnd in GetOpenWindowsSnapshot())
        {
            if (s_configurationWindows.TryGetValue(hwnd, out var window) && window.HasUnsavedChanges?.Invoke() == true)
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsConfigurationControl(IntPtr document, IntPtr control)
    {
        IntPtr window = NativeMethods.GetAncestor(control, NativeMethods.GA_ROOT);
        // An editor's owner can be another top-level editor rather than its parent control.
        while (s_configurationWindows.ContainsKey(window))
        {
            window = NativeMethods.GetWindow(window, NativeMethods.GW_OWNER);
            if (window == document)
            {
                return true;
            }
        }

        return false;
    }

    public static void Unregister(IntPtr hwnd)
    {
        s_openWindows.Remove(hwnd);
        s_hiddenByMainWindow.Remove(hwnd);
        s_configurationWindows.Remove(hwnd);
    }

    public static IntPtr[] GetOpenWindowsSnapshot()
    {
        for (int i = s_openWindows.Count - 1; i >= 0; i--)
        {
            IntPtr hwnd = s_openWindows[i];
            if (NativeMethods.IsWindow(hwnd))
            {
                continue;
            }

            s_openWindows.RemoveAt(i);
            s_hiddenByMainWindow.Remove(hwnd);
            s_configurationWindows.Remove(hwnd);
        }

        return s_openWindows.ToArray();
    }

    public static ConfigurationWindowCloseResult TryCloseTopConfigurationWindow()
    {
        for (int i = s_openWindows.Count - 1; i >= 0; i--)
        {
            IntPtr hwnd = s_openWindows[i];
            if (!s_configurationWindows.TryGetValue(hwnd, out var window) || window.TryClose is not { } tryClose)
            {
                continue;
            }

            if (!NativeMethods.IsWindow(hwnd))
            {
                s_openWindows.RemoveAt(i);
                s_hiddenByMainWindow.Remove(hwnd);
                s_configurationWindows.Remove(hwnd);
                continue;
            }

            bool closeAccepted = tryClose();
            return closeAccepted && !NativeMethods.IsWindow(hwnd)
                ? ConfigurationWindowCloseResult.Closed
                : ConfigurationWindowCloseResult.KeptOpen;
        }

        return ConfigurationWindowCloseResult.None;
    }

    public static void CloseAll()
    {
        IntPtr[] openWindows = s_openWindows.ToArray();
        s_openWindows.Clear();
        s_hiddenByMainWindow.Clear();
        s_configurationWindows.Clear();
        s_mainWindowMinimized = false;

        for (int i = openWindows.Length - 1; i >= 0; i--)
        {
            if (openWindows[i] != IntPtr.Zero)
            {
                NativeMethods.DestroyWindow(openWindows[i]);
            }
        }
    }

    public static void SetMainWindowMinimized(bool minimized)
    {
        if (s_mainWindowMinimized == minimized)
        {
            return;
        }

        s_mainWindowMinimized = minimized;
        if (minimized)
        {
            s_hiddenByMainWindow.Clear();
            for (int i = s_openWindows.Count - 1; i >= 0; i--)
            {
                IntPtr hwnd = s_openWindows[i];
                s_hiddenByMainWindow.Add(hwnd);
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }

            return;
        }

        for (int i = 0; i < s_openWindows.Count; i++)
        {
            IntPtr hwnd = s_openWindows[i];
            if (s_hiddenByMainWindow.Contains(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
            }
        }

        s_hiddenByMainWindow.Clear();
    }
}
