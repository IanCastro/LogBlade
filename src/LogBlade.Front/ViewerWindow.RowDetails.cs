using System;
using System.Runtime.InteropServices;

internal sealed partial class ViewerWindow
{
    private const int RowDetailsMargin = 28;

    private RowDetailsWindow? _rowDetails;

    // Kept only while this window is open.
    private NativeMethods.RECT? _rowDetailsBounds;
    private (double Share, bool Hidden)? _rowDetailsText;

    private bool TryHandleRowDetailsKey(NativeMethods.MSG message, int key)
    {
        if (key == NativeMethods.VK_ESCAPE)
        {
            if (_rowDetails is null || FindShortcutPane(message.hwnd) is null)
            {
                return false;
            }

            _rowDetails.Dispose();
            return true;
        }

        if (key != NativeMethods.VK_RETURN || _mainPane is not { Reader: TableProjectedViewport } pane || message.hwnd != pane.Hwnd)
        {
            return false;
        }

        if ((message.lParam.ToInt64() & NativeMethods.KEYDOWN_PREVIOUS_STATE) != 0)
        {
            return true;
        }

        if (_rowDetails is not null)
        {
            _rowDetails.Activate();
            return true;
        }

        pane.SelectFirstVisibleRowIfUnselected();
        OpenRowDetails();
        return true;
    }

    private void OpenRowDetails()
    {
        if (_rowDetails is not null || _mainPane is not { } pane)
        {
            return;
        }

        var window = new RowDetailsWindow(_font, _lineHeight, _charWidth, bounds =>
        {
            _rowDetailsText = _rowDetails is { } closed ? (closed.TextShare, closed.TextHidden) : null;
            _rowDetails = null;
            _rowDetailsBounds = bounds;
            pane.MessageProcessed = null;
        }, buttonFont: _searchInputVisibilityFont);
        if (_rowDetailsText is { } text)
        {
            (window.TextShare, window.TextHidden) = text;
        }

        // The keys of the row choose the width, so the hidden window starts with room for all of them.
        NativeMethods.GetWindowRect(pane.Hwnd, out NativeMethods.RECT area);
        int tableWidth = area.right - area.left;
        window.Create(_hwnd, GetRowDetailsBounds(pane, Math.Min(tableWidth, Math.Max(420, tableWidth - (RowDetailsMargin * 2)))));
        _rowDetails = window;
        pane.MessageProcessed = UpdateRowDetails;
        UpdateRowDetails();
        window.Open(GetRowDetailsBounds(pane, window.FittedWidth));
    }

    // Runs after each message of the main pane, because a click, a key or a new reader can change the row.
    private void UpdateRowDetails()
    {
        if (_rowDetails is not { } window || _mainPane is not { } pane)
        {
            return;
        }

        if (pane.Reader is not (null or TableProjectedViewport))
        {
            window.Dispose();
            return;
        }

        ViewportRowSelectionKey? row = pane.FocusedRow;
        if (row is not null && !pane.FocusedRowChosen)
        {
            row = window.Row ?? row;
        }

        window.Update(pane.Reader as TableProjectedViewport, row, pane.FileVersion);
    }

    // The window stays in the work area of one monitor. When it opens for the first time, it does not cover the row.
    // After that it keeps its left, its top and its height.
    private NativeMethods.RECT GetRowDetailsBounds(ViewportPaneWindow pane, int width)
    {
        const uint Flags = NativeMethods.TPM_CENTERALIGN | NativeMethods.TPM_VCENTERALIGN |
            NativeMethods.TPM_VERTICAL | NativeMethods.TPM_WORKAREA;

        // The left, right and bottom borders are invisible, and Windows puts them outside a monitor at its edges.
        int border = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXFRAME) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXPADDEDBORDER);
        NativeMethods.RECT row = default;
        if (_rowDetailsBounds is { } bounds)
        {
            bounds.right = bounds.left + width;
        }
        else
        {
            NativeMethods.GetWindowRect(pane.Hwnd, out NativeMethods.RECT area);
            bounds = new NativeMethods.RECT { right = area.right - RowDetailsMargin, bottom = area.bottom - RowDetailsMargin };
            bounds.left = bounds.right - width;
            bounds.top = bounds.bottom - Math.Clamp((area.bottom - area.top) / 2, 300, 420);
            if (pane.TryGetFocusedRowBounds(out row))
            {
                row.top -= border;
            }
        }

        var size = new NativeMethods.SIZE { cx = bounds.right - bounds.left - (border * 2), cy = bounds.bottom - bounds.top - border };
        var center = new NativeMethods.POINT { x = bounds.left + border + (size.cx / 2), y = bounds.top + (size.cy / 2) };

        // The saved center chooses the monitor, so the size is limited after it.
        var monitor = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (NativeMethods.GetMonitorInfoW(NativeMethods.MonitorFromPoint(center, NativeMethods.MONITOR_DEFAULTTONEAREST), ref monitor))
        {
            size.cx = Math.Min(size.cx, monitor.rcWork.right - monitor.rcWork.left);
            size.cy = Math.Min(size.cy, monitor.rcWork.bottom - monitor.rcWork.top);
        }

        if (!NativeMethods.CalculatePopupWindowPosition(ref center, ref size, Flags, ref row, out NativeMethods.RECT position))
        {
            return bounds;
        }

        return new NativeMethods.RECT
        {
            left = position.left - border,
            top = position.top,
            right = position.right + border,
            bottom = position.bottom + border
        };
    }
}
