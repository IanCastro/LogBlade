using System.Collections.Generic;

internal static class LogBladeGuideContent
{
    internal const string PageTitle = "Key features";
    internal const string OpenFullGuideText = "Open full guide";

    internal static IReadOnlyList<LogBladeGuideFeature> Features { get; } =
    [
        new(
            "Build reusable parsers",
            "Chain Regex, Regex Replace, JSON and Filter stages to transform log entries.",
            """
PARSERS

Choose a saved parser from the top bar. Use Configure parsers... to create, edit, reorder, import or export parser rules.

Set File name Regex to select a parser automatically when a matching file opens.
The Regex matches the complete file name, including its extension, without regard to letter case. When several parsers match, the first one in the list is selected.

A parser runs its stages in order:
  Regex           Extracts and formats the first Regex match.
  Regex Replace   Replaces every Regex match using an output template.
  JSON            Formats JSON properties using an output template.
  Filter          Keeps only matching lines.
  Table           Shows chosen keys as columns. It must be the last stage and cannot be used with Filter.
                  Names can replace the keys and values with the text of a shared column list.

The Before and Preview fields show the input and output of the stage being edited.

Regex Display, Regex Replace and JSON share LogBlade output templates such as $0, ${name} and ${upper:name}. Use the .* button for the supported Regex and template syntax.
"""),
        new(
            "Filter in stages",
            "Refine results step by step with saved and temporary Filters.",
            """
FILTERING IN STAGES

Each Filter keeps matching lines and passes them to the next stage.

Filters saved in a parser run automatically and appear locked in the viewer.
Later parser stages receive only the lines kept by the previous Filter.

Filters added while viewing a log are temporary and editable. They refine the result immediately above them without changing the saved parser.

The view button at the start of an active Filter row shows or hides that Filter's input view. Hiding an input view does not discard its results.

The detach button moves a temporary Filter and every Filter below it to another window. In a detached window, the first branch button returns or swaps the branch; later Filter buttons can create nested branches from different earlier results.

The first branch button uses Reattach when the parent has no continuation. When both sides contain Filters, it changes to Swap with main or Swap with parent.
Closing a branch also closes its branches below it after confirmation.
Ctrl+W closes the entire document from the viewer, a Detached window, Row details or a configuration editor. Ctrl+Shift+W closes all LogBlade windows. Use the X or Alt+F4 on a Detached to close only that branch.
"""),
        new(
            "Navigate large and changing logs",
            "Start viewing large files quickly, follow changes and inspect very long lines.",
            """
LARGE AND CHANGING LOGS

Large files start displaying quickly. The view updates when a file grows, is cleared, reduced or replaced.

Very long lines stay intact when filtered, selected, copied or exported, even when they wrap across several rows on screen. Line breaks created by a parser are preserved in displayed, copied and exported output.
"""),
        new(
            "Highlight important records",
            "Apply colors and styles without changing parser output or Filter results.",
            """
HIGHLIGHTING

Highlighting applies visual rules to matching lines. Rules are evaluated in order; the first matching rule controls background, text color, bold and italic.

Highlighting changes only presentation. It does not alter parser output, Filter matches, copied text or exported data.
"""),
        new(
            "Select, synchronize and copy",
            "Synchronize views and copy rows, cells or selected text with optional headers.",
            """
NAVIGATION AND COPY

On the top toolbar, Left and Right move focus. Enter activates the focused button or opens the parser list.
From a pane, Ctrl+Tab advances through the main window and the Detached windows in number order, then wraps to the main window. Ctrl+Shift+Tab goes back.
The cycle skips hidden or disabled panes and minimized windows.
From a Filter row, Ctrl+Tab focuses that row's results or the next available results below.
Ctrl+Shift+Tab focuses the nearest available pane above the row.
If that direction has no available pane, the shortcut continues in the next or previous window.
From the top toolbar, Ctrl+Tab enters the first available pane. Ctrl+Shift+Tab goes to the last available pane in the last Detached, or to the last pane in the main window.
On a Filter row, Up and Down focus the same control on the previous or next available row. Ctrl+Up and Ctrl+Down also work.
Left and Right move across a Filter row. In the text field, press Left at the start or Right at the end to focus the neighboring control.
Press Enter or Space to activate the focused Filter button or checkbox.
Up and Down move between rows. Left and Right scroll the log or move between cells in a table or the results. Hold Alt with an arrow key to scroll without changing selection, or Alt+Ctrl with an arrow key to jump to that edge.
Arrow keys navigate from the selected row even when it is offscreen. The view scrolls only enough to bring the destination into view. In a table or the results, Left and Right can reveal the edge of a wide column before moving to the next cell.
Page Up and Page Down move the selection by one screenful of rows. Hold Shift to extend the selection by the same distance, or hold Alt alone to scroll without changing selection. Other modifier combinations have no effect.
Paging keeps the cursor at the same height when it starts on screen. If it starts offscreen, the pane scrolls only enough to show the destination.
Home and End, like Ctrl+Left and Ctrl+Right, jump to the log's horizontal edges or select the first and last data columns in a table or the results.
In a table or the results, Home and Ctrl+Left also show the start of the first data column. Add Shift to select from the original column to that edge, replacing the previous range when you reverse direction. These shortcuts scroll vertically only as far as needed to show the selected row.
Ctrl+Up and Ctrl+Down, like Ctrl+Home and Ctrl+End, select the first or last row. Add Shift to select from the original anchor to that edge. Reversing direction replaces the previous range.
Hold Alt with Home or End to scroll to a horizontal edge without changing selection, or add Ctrl to scroll to the start or end of the content.

Clicking a Filter result synchronizes the main viewer and the results above it.
A single click selects a row or cell. In a table or the results, click a header to select a column, or the first column to select a row. Double-click starts text selection, which can be dragged across wrapped or parser-generated lines.
In a table, double-click a parser column or press Enter to open Row details with every key of the row and its complete text. Double-click Text to select text. Row details follows the selected row. Press Enter again to move to it, Tab to move between its keys, the text button and its text, and Esc to close it. Click the text button, or press Enter or Space on it, to hide or show the text. Drag the bar beside it to resize the text. Double-click the right border to fit the window to its columns.

Ctrl+C copies the selection. Ctrl+Shift+C includes column headers when copying from a table or Filter results. For content kept in memory, Delete removes selected source lines.
"""),
        new(
            "Save and export output",
            "Save the active result directly or choose source, format and columns.",
            """
SAVING AND EXPORT

Ctrl+S saves the final filtered result, or the parsed viewer when no Filter is active.

Ctrl+Shift+S opens Export so you can choose the source, Text, TSV or CSV format, and the available columns.
""")
    ];

    internal static IReadOnlyList<string> FullGuideHeadings { get; } =
    [
        "LOGBLADE GUIDE",
        "OPENING DATA",
        "PARSERS",
        "FILTERING IN STAGES",
        "LARGE AND CHANGING LOGS",
        "HIGHLIGHTING",
        "NAVIGATION AND COPY",
        "SAVING AND EXPORT",
        "REGEX AND OUTPUT TEMPLATES"
    ];

    internal const string FullText = """
LOGBLADE GUIDE

OPENING DATA

Open... loads a log file in the current window.
Run LogBlade.exe --session A.log B.log to open a group of files. You can open the same log twice with different Filters.
Start LogBlade without arguments to restore what you closed last, with its parsers, Filters, Detached windows and reading positions. Each close replaces what the next start restores: Ctrl+W or X leaves only that window, and Ctrl+Shift+W leaves all the windows it closed.
While a session window is being restored, only Open... is available on its toolbar. You can open another file instead or close the window. The controls return once the log and Filters are in place, even if results are still loading.
Paste loads clipboard text into memory without creating a temporary file.
For content kept in memory, Ctrl+Shift+V appends clipboard lines. Files remain read-only.
Ctrl+W closes the current document and its Detached windows, even from a configuration editor. Unsaved changes are handled starting with the innermost editor. Cancel keeps the document open.
Ctrl+Shift+W closes all LogBlade windows and saves the ones with a loaded file as a session. Start LogBlade without arguments to restore them. Pasted text is not saved. If any window is busy or has unsaved configuration changes, no window closes and LogBlade shows the reason.

When you close an editor with unsaved changes, choose Save, Discard or Cancel. Cancel keeps the editor open and is the default. The Cancel button in the editor itself discards changes without asking.

PARSERS

Choose a saved parser from the top bar. Use Configure parsers... to create, edit, reorder, import or export parser rules.

File name Regex can select a parser automatically when a matching file opens. It matches the complete file name, including the extension, without regard to letter case. The first matching parser in the configured order is selected.

A parser runs its stages in order:
  Regex           Extracts and formats the first Regex match.
  Regex Replace   Replaces every Regex match using an output template.
  JSON            Formats JSON properties using an output template.
  Filter          Keeps only matching lines.
  Table           Shows chosen keys as columns. It must be the last stage and cannot be used with Filter.
                  Names can replace the keys and values with the text of a shared column list.

Regex Display, Regex Replace and JSON share LogBlade output templates such as $0, ${name} and ${upper:name}.

FILTERING IN STAGES

Each Filter keeps matching lines and passes them to the next stage.

Filters saved in a parser run automatically and appear locked in the viewer.
Later parser stages receive only the lines kept by the previous Filter.

Filters added while viewing a log are temporary and editable. They refine the result immediately above them without changing the saved parser.

The view button at the start of an active Filter row shows or hides that Filter's input view. Hiding an input view does not discard its results.

The detach button moves a temporary Filter and every Filter below it to another window. In a detached window, the first branch button returns or swaps the branch; later Filter buttons can create nested branches from different earlier results.

The first branch button uses Reattach when the parent has no continuation. When both sides contain Filters, it changes to Swap with main or Swap with parent.
Closing a branch also closes its branches below it after confirmation.

LARGE AND CHANGING LOGS

Large files start displaying quickly. The view updates when a file grows, is cleared, reduced or replaced.

Very long lines stay intact when filtered, selected, copied or exported, even when they wrap across several rows on screen. Line breaks created by a parser are preserved in displayed, copied and exported output.

HIGHLIGHTING

Highlighting applies visual rules to matching lines. Rules are evaluated in order; the first matching rule controls background, text color, bold and italic.
Highlighting does not change parser or Filter results.

NAVIGATION AND COPY

On the top toolbar, Left and Right move focus. Enter activates the focused button or opens the parser list.
From a pane, Ctrl+Tab advances through the main window and the Detached windows in number order, then wraps to the main window. Ctrl+Shift+Tab goes back.
The cycle skips hidden or disabled panes and minimized windows.
From a Filter row, Ctrl+Tab focuses that row's results or the next available results below.
Ctrl+Shift+Tab focuses the nearest available pane above the row.
If that direction has no available pane, the shortcut continues in the next or previous window.
From the top toolbar, Ctrl+Tab enters the first available pane. Ctrl+Shift+Tab goes to the last available pane in the last Detached, or to the last pane in the main window.
On a Filter row, Up and Down focus the same control on the previous or next available row. Ctrl+Up and Ctrl+Down also work.
Left and Right move across a Filter row. In the text field, press Left at the start or Right at the end to focus the neighboring control.
Press Enter or Space to activate the focused Filter button or checkbox.
Up and Down move between rows. Left and Right scroll the log or move between cells in a table or the results. Hold Alt with an arrow key to scroll without changing selection, or Alt+Ctrl with an arrow key to jump to that edge.
Arrow keys navigate from the selected row even when it is offscreen. The view scrolls only enough to bring the destination into view. In a table or the results, Left and Right can reveal the edge of a wide column before moving to the next cell.
Page Up and Page Down move the selection by one screenful of rows. Hold Shift to extend the selection by the same distance, or hold Alt alone to scroll without changing selection. Other modifier combinations have no effect.
Paging keeps the cursor at the same height when it starts on screen. If it starts offscreen, the pane scrolls only enough to show the destination.
Home and End, like Ctrl+Left and Ctrl+Right, jump to the log's horizontal edges or select the first and last data columns in a table or the results.
In a table or the results, Home and Ctrl+Left also show the start of the first data column. Add Shift to select from the original column to that edge, replacing the previous range when you reverse direction. These shortcuts scroll vertically only as far as needed to show the selected row.
Ctrl+Up and Ctrl+Down, like Ctrl+Home and Ctrl+End, select the first or last row. Add Shift to select from the original anchor to that edge. Reversing direction replaces the previous range.
Hold Alt with Home or End to scroll to a horizontal edge without changing selection, or add Ctrl to scroll to the start or end of the content.

Clicking a Filter result synchronizes the main viewer and the results above it.
A single click selects a row or cell. In a table or the results, click a header to select a column, or the first column to select a row. Double-click starts text selection, which can be dragged across wrapped or parser-generated lines.
In a table, double-click a parser column or press Enter to open Row details with every key of the row and its complete text. Double-click Text to select text. Row details follows the selected row. Press Enter again to move to it, Tab to move between its keys, the text button and its text, and Esc to close it. Click the text button, or press Enter or Space on it, to hide or show the text. Drag the bar beside it to resize the text. Double-click the right border to fit the window to its columns.

Ctrl+C copies the selection. Ctrl+Shift+C includes column headers when copying from a table or Filter results. For content kept in memory, Delete removes selected source lines from the viewer or any Filter result. Text selections are not deleted.

SAVING AND EXPORT

Ctrl+S saves the final filtered result, or the parsed viewer when no Filter is active.
Ctrl+Shift+S opens Export so you can choose the source, format and columns.

REGEX AND OUTPUT TEMPLATES

Parser output fields use LogBlade templates such as $0, ${name} and ${upper:name}.
Use the .* button for supported Regex and output template syntax.
""";
}

internal sealed record LogBladeGuideFeature(
    string Title,
    string Summary,
    string Details);
