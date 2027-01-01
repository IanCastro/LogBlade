using System;
using System.Collections.Generic;

internal enum UnsavedConfigurationChoice
{
    Save,
    Discard,
    KeepEditing
}

internal static class UnsavedConfigurationPrompt
{
    public static UnsavedConfigurationChoice Show(IntPtr owner, string configurationName) =>
        ResolveChoice(ConfigurationChangesDialog.Show(owner, $"The {configurationName} has unsaved changes."));

    internal static UnsavedConfigurationChoice ResolveChoice(int result) =>
        result switch
        {
            NativeMethods.IDYES => UnsavedConfigurationChoice.Save,
            NativeMethods.IDNO => UnsavedConfigurationChoice.Discard,
            _ => UnsavedConfigurationChoice.KeepEditing
        };

    /// <summary>
    /// Esc closes an open drop-down list before it closes the window.
    /// The message loop of a window also receives the keys of the other windows, such as the guide.
    /// </summary>
    public static bool IsEscapeMessage(IntPtr window, NativeMethods.MSG message, params ReadOnlySpan<IntPtr> comboBoxes)
    {
        if (message.message != NativeMethods.WM_KEYDOWN || message.wParam.ToInt32() != NativeMethods.VK_ESCAPE ||
            (message.hwnd != window && !NativeMethods.IsChild(window, message.hwnd)))
        {
            return false;
        }

        foreach (IntPtr combo in comboBoxes)
        {
            if (NativeMethods.SendMessageW(combo, NativeMethods.CB_GETDROPPEDSTATE, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero)
            {
                return false;
            }
        }

        return true;
    }
}

internal static class ConfigurationSnapshotComparer
{
    public static bool AreEquivalent(
        IReadOnlyList<HighlightRule> left,
        IReadOnlyList<HighlightRule> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Count; i++)
        {
            HighlightRule leftRule = left[i];
            HighlightRule rightRule = right[i];
            if (leftRule.Enabled != rightRule.Enabled ||
                !TextEquals(leftRule.Pattern, rightRule.Pattern) ||
                leftRule.IgnoreCase != rightRule.IgnoreCase ||
                leftRule.InvertMatch != rightRule.InvertMatch ||
                leftRule.Bold != rightRule.Bold ||
                leftRule.Italic != rightRule.Italic ||
                !TextEquals(leftRule.BackgroundColor, rightRule.BackgroundColor) ||
                !TextEquals(leftRule.ForegroundColor, rightRule.ForegroundColor))
            {
                return false;
            }
        }

        return true;
    }

    public static bool AreEquivalent(DisplayParserRule? left, DisplayParserRule? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null ||
            !TextEquals(left.Name, right.Name) ||
            !TextEquals(left.FileNameRegex, right.FileNameRegex) ||
            !TextEquals(left.Sample, right.Sample) ||
            left.Stages.Count != right.Stages.Count)
        {
            return false;
        }

        for (int i = 0; i < left.Stages.Count; i++)
        {
            if (!AreEquivalent(left.Stages[i], right.Stages[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool AreEquivalent(DisplayParserStage? left, DisplayParserStage? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        return left is not null &&
            right is not null &&
            left.Mode == right.Mode &&
            TextEquals(left.Rule, right.Rule) &&
            TextEquals(left.Template, right.Template) &&
            TextEquals(left.ColumnListId, right.ColumnListId) &&
            left.UseRegex == right.UseRegex &&
            left.IgnoreCase == right.IgnoreCase &&
            left.InvertMatch == right.InvertMatch;
    }

    private static bool TextEquals(string? left, string? right) =>
        string.Equals(left, right, StringComparison.Ordinal);
}
