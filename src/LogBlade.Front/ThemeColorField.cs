using System.Collections.Generic;
using System.Globalization;

internal enum ThemeColorGroup
{
    Surfaces,
    Text,
    Viewer,
    Selection,
    Progress
}

internal sealed record ThemeColorField(
    string Label,
    string PropertyName,
    ThemeColorGroup Group,
    System.Func<ThemeSettings, string?> Read,
    System.Action<ThemeSettings, string?> Write,
    System.Func<ThemePalette, int> PaletteColor)
{
    public string? HelpText => PropertyName switch
    {
        nameof(ThemeSettings.TrailingArea) => "Background of the empty space around log rows.",
        nameof(ThemeSettings.InactiveSelection) => "Selection color when the view loses focus.",
        _ => null
    };

    // This order also matches the color parameters of ThemeDefinition.
    public static IReadOnlyList<ThemeColorField> All { get; } =
    [
        new("Background", nameof(ThemeSettings.Background), ThemeColorGroup.Surfaces,
            s => s.Background, (s, value) => s.Background = value, p => p.Background),
        new("Surface", nameof(ThemeSettings.Surface), ThemeColorGroup.Surfaces,
            s => s.Surface, (s, value) => s.Surface = value, p => p.Surface),
        new("Control", nameof(ThemeSettings.Control), ThemeColorGroup.Surfaces,
            s => s.Control, (s, value) => s.Control = value, p => p.Control),
        new("Button", nameof(ThemeSettings.Button), ThemeColorGroup.Surfaces,
            s => s.Button, (s, value) => s.Button = value, p => p.Button),
        new("Border", nameof(ThemeSettings.Border), ThemeColorGroup.Surfaces,
            s => s.Border, (s, value) => s.Border = value, p => p.Border),
        new("Grid line", nameof(ThemeSettings.GridLine), ThemeColorGroup.Viewer,
            s => s.GridLine, (s, value) => s.GridLine = value, p => p.GridLine),
        new("Text", nameof(ThemeSettings.Text), ThemeColorGroup.Text,
            s => s.Text, (s, value) => s.Text = value, p => p.Text),
        new("Muted text", nameof(ThemeSettings.MutedText), ThemeColorGroup.Text,
            s => s.MutedText, (s, value) => s.MutedText = value, p => p.MutedText),
        new("Disabled text", nameof(ThemeSettings.DisabledText), ThemeColorGroup.Text,
            s => s.DisabledText, (s, value) => s.DisabledText = value, p => p.DisabledText),
        new("Secondary text", nameof(ThemeSettings.SecondaryText), ThemeColorGroup.Text,
            s => s.SecondaryText, (s, value) => s.SecondaryText = value, p => p.SecondaryText),
        new("Tooltip background", nameof(ThemeSettings.TooltipBackground), ThemeColorGroup.Surfaces,
            s => s.TooltipBackground, (s, value) => s.TooltipBackground = value, p => p.TooltipBackground),
        new("Tooltip text", nameof(ThemeSettings.TooltipText), ThemeColorGroup.Text,
            s => s.TooltipText, (s, value) => s.TooltipText = value, p => p.TooltipText),
        new("Trailing area", nameof(ThemeSettings.TrailingArea), ThemeColorGroup.Viewer,
            s => s.TrailingArea, (s, value) => s.TrailingArea = value, p => p.TrailingArea),
        new("Selection", nameof(ThemeSettings.Selection), ThemeColorGroup.Selection,
            s => s.Selection, (s, value) => s.Selection = value, p => p.Selection),
        new("Selection text", nameof(ThemeSettings.SelectionText), ThemeColorGroup.Selection,
            s => s.SelectionText, (s, value) => s.SelectionText = value, p => p.SelectionText),
        new("Inactive selection", nameof(ThemeSettings.InactiveSelection), ThemeColorGroup.Selection,
            s => s.InactiveSelection, (s, value) => s.InactiveSelection = value, p => p.InactiveSelection),
        new("Accent", nameof(ThemeSettings.Accent), ThemeColorGroup.Selection,
            s => s.Accent, (s, value) => s.Accent = value, p => p.Accent),
        new("Progress", nameof(ThemeSettings.Progress), ThemeColorGroup.Progress,
            s => s.Progress, (s, value) => s.Progress = value, p => p.Progress),
        new("Link", nameof(ThemeSettings.Link), ThemeColorGroup.Text,
            s => s.Link, (s, value) => s.Link = value, p => p.Link),
        new("Link focus", nameof(ThemeSettings.LinkFocus), ThemeColorGroup.Selection,
            s => s.LinkFocus, (s, value) => s.LinkFocus = value, p => p.LinkFocus),
        new("Hover", nameof(ThemeSettings.Hover), ThemeColorGroup.Surfaces,
            s => s.Hover, (s, value) => s.Hover = value, p => p.Hover),
        new("Interactive border", nameof(ThemeSettings.InteractiveBorder), ThemeColorGroup.Surfaces,
            s => s.InteractiveBorder, (s, value) => s.InteractiveBorder = value, p => p.InteractiveBorder),
        new("Data row", nameof(ThemeSettings.DataRow), ThemeColorGroup.Viewer,
            s => s.DataRow, (s, value) => s.DataRow = value, p => p.DataRow),
        new("Header", nameof(ThemeSettings.Header), ThemeColorGroup.Viewer,
            s => s.Header, (s, value) => s.Header = value, p => p.Header),
        new("Pressed", nameof(ThemeSettings.Pressed), ThemeColorGroup.Surfaces,
            s => s.Pressed, (s, value) => s.Pressed = value, p => p.Pressed),
        new("Focus", nameof(ThemeSettings.Focus), ThemeColorGroup.Selection,
            s => s.Focus, (s, value) => s.Focus = value, p => p.Focus),
    ];

    public static string FormatColor(int colorRef) =>
        "#" + ((colorRef & 0xFF) << 16 | (colorRef & 0xFF00) | ((colorRef >> 16) & 0xFF))
            .ToString("X6", CultureInfo.InvariantCulture);

    internal (int Color, bool FromDraft) ResolveEditorColor(
        ThemeSettings? draft, ThemePalette appliedPalette, System.Func<int, int> systemColorResolver) =>
        draft is not null && ThemeSettingsStore.TryParseColorSource(Read(draft), out ThemeColorSource source)
            ? (source.Resolve(systemColorResolver), true)
            : (PaletteColor(appliedPalette), false);

    public static ThemeSettings FromPalette(ThemePalette palette)
    {
        var settings = new ThemeSettings { NativeMode = palette.NativeMode.ToString() };
        foreach (ThemeColorField field in All)
        {
            field.Write(settings, FormatColor(field.PaletteColor(palette)));
        }

        return settings;
    }
}
