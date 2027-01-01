using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Edits the shared column lists. Nothing is written before Save.</summary>
internal sealed class ColumnListsWindow
{
    private const string ClassName = "LogBladeColumnListsWindow";
    private const int IdListCombo = 101;
    private const int IdNewButton = 102;
    private const int IdDeleteButton = 103;
    private const int IdNameEdit = 104;
    private const int IdDefinitionsEdit = 105;

    private static readonly NativeMethods.WindowProc s_wndProc = WindowProc;
    private static bool s_registered;

    private readonly ColumnListStore _store;
    private readonly List<ColumnList> _lists;
    private readonly List<ColumnList> _initialLists;
    private int _index;
    private readonly WindowFocusRestore _focusRestore = new();
    private IntPtr _hwnd;
    private IntPtr _owner;
    private IntPtr _font;
    private IntPtr _listLabel;
    private IntPtr _listCombo;
    private IntPtr _newButton;
    private IntPtr _deleteButton;
    private IntPtr _nameLabel;
    private IntPtr _nameEdit;
    private ContextHelp? _definitionsHelp;
    private IntPtr _definitionsEdit;
    private IntPtr _saveButton;
    private IntPtr _cancelButton;
    private GCHandle _selfHandle;
    private bool _closed;

    public ColumnListsWindow(ColumnListStore store, string? selectedId)
    {
        _store = store;
        // Edit controls use CRLF. Without this, opening a file written by hand would look like a change.
        _lists = [.. store.Lists.Select(list => list with { Definitions = MultilineEditText.Normalize(list.Definitions) })];
        if (_lists.Count == 0)
        {
            _lists.Add(ColumnList.Create(GetNewListName()));
        }

        _initialLists = [.. _lists];
        _index = Math.Max(0, _lists.FindIndex(list => string.Equals(list.Id, selectedId, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>The list that was open when the user saved. Null when nothing was saved.</summary>
    public string? SavedListId { get; private set; }
    public bool Saved { get; private set; }

    public void ShowModal(IntPtr owner, Func<NativeMethods.MSG, bool>? handleDocumentCloseShortcut)
    {
        _owner = owner;
        RegisterClass();
        CreateWindow();
        IntPtr modalHwnd = _hwnd;
        bool registered = false;
        NativeMethods.EnableWindow(_owner, false);
        try
        {
            NativeMethods.ShowWindow(_hwnd, NativeMethods.SW_SHOWDEFAULT);
            AuxiliaryWindowRegistry.RegisterConfigurationWindow(modalHwnd, TryCloseWithUnsavedChanges, HasUnsavedChanges);
            registered = true;
            NativeMethods.UpdateWindow(_hwnd);
            NativeMethods.SetFocus(_definitionsEdit);

            while (!_closed && NativeMethods.GetMessageW(out NativeMethods.MSG message, IntPtr.Zero, 0, 0) > 0)
            {
                if (handleDocumentCloseShortcut?.Invoke(message) == true)
                {
                    continue;
                }

                if (UnsavedConfigurationPrompt.IsEscapeMessage(_hwnd, message, _listCombo))
                {
                    TryCloseWithUnsavedChanges();
                    continue;
                }

                if (!NativeMethods.IsDialogMessageW(_hwnd, ref message))
                {
                    NativeMethods.TranslateMessage(ref message);
                    NativeMethods.DispatchMessageW(ref message);
                }
            }
        }
        finally
        {
            if (registered)
            {
                AuxiliaryWindowRegistry.Unregister(modalHwnd);
            }

            NativeMethods.EnableWindow(_owner, true);
            NativeMethods.SetActiveWindow(_owner);
        }
    }

    private static void RegisterClass()
    {
        if (s_registered)
        {
            return;
        }

        NativeMethods.WNDCLASSEXW windowClass = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
            style = NativeMethods.CS_HREDRAW | NativeMethods.CS_VREDRAW,
            lpfnWndProc = s_wndProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            hIcon = AppIcon.Big,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            hbrBackground = IntPtr.Zero,
            lpszClassName = ClassName,
            hIconSm = AppIcon.Small
        };

        if (NativeMethods.RegisterClassExW(ref windowClass) == 0)
        {
            throw new InvalidOperationException("RegisterClassExW failed for column lists.");
        }

        s_registered = true;
    }

    private void CreateWindow()
    {
        _selfHandle = GCHandle.Alloc(this);
        _hwnd = NativeMethods.CreateWindowExW(
            0,
            ClassName,
            "Column Lists",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~NativeMethods.WS_MINIMIZEBOX) | NativeMethods.WS_CLIPCHILDREN,
            NativeMethods.CW_USEDEFAULT,
            NativeMethods.CW_USEDEFAULT,
            600,
            560,
            _owner,
            IntPtr.Zero,
            NativeMethods.GetModuleHandleW(null),
            GCHandle.ToIntPtr(_selfHandle));

        if (_hwnd == IntPtr.Zero)
        {
            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            throw new InvalidOperationException("CreateWindowExW failed for column lists.");
        }

        AppIcon.ApplyToWindow(_hwnd);
    }

    private static ColumnListsWindow? FromHandle(IntPtr hwnd)
    {
        IntPtr pointer = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA);
        return pointer == IntPtr.Zero ? null : (ColumnListsWindow?)GCHandle.FromIntPtr(pointer).Target;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        ColumnListsWindow? self = FromHandle(hwnd);
        if (self is not null)
        {
            if (self._focusRestore.Handle(hwnd, message, wParam))
            {
                return IntPtr.Zero;
            }

            switch (message)
            {
                case NativeMethods.WM_CREATE:
                    AppTheme.ApplyTopLevelWindow(hwnd);
                    self.OnCreate(hwnd);
                    AppTheme.ApplyChildren(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_CTLCOLOREDIT:
                case NativeMethods.WM_CTLCOLORLISTBOX:
                case NativeMethods.WM_CTLCOLORBTN:
                case NativeMethods.WM_CTLCOLORSTATIC:
                    return AppTheme.HandleControlColor(message, wParam, lParam, AppTheme.SurfaceBrush);
                case NativeMethods.WM_ERASEBKGND:
                    return AppTheme.EraseBackground(hwnd, wParam, AppTheme.BackgroundBrush);
                case NativeMethods.WM_SIZE:
                    self.Layout();
                    return IntPtr.Zero;
                case NativeMethods.WM_GETMINMAXINFO:
                    NativeMethods.MINMAXINFO info = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
                    info.ptMinTrackSize.x = 480;
                    info.ptMinTrackSize.y = 360;
                    Marshal.StructureToPtr(info, lParam, fDeleteOld: false);
                    return IntPtr.Zero;
                case NativeMethods.WM_COMMAND:
                    self.OnCommand(wParam);
                    return IntPtr.Zero;
                case NativeMethods.WM_SYSCOMMAND:
                    if (((int)wParam.ToInt64() & 0xFFF0) == NativeMethods.SC_MINIMIZE)
                    {
                        return IntPtr.Zero;
                    }

                    break;
                case NativeMethods.WM_CLOSE:
                    self.TryCloseWithUnsavedChanges();
                    return IntPtr.Zero;
                case NativeMethods.WM_DESTROY:
                    self._closed = true;
                    self._definitionsHelp?.Dispose();
                    return IntPtr.Zero;
                case NativeMethods.WM_NCDESTROY:
                    if (self._selfHandle.IsAllocated)
                    {
                        self._selfHandle.Free();
                    }

                    NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
                    break;
            }
        }

        return NativeMethods.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private void OnCreate(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _font = NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT);
        const int visible = NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE;
        const int input = visible | NativeMethods.WS_TABSTOP;
        _listLabel = CreateControl("STATIC", "List", visible | NativeMethods.SS_CENTERIMAGE, 0);
        _listCombo = CreateControl("COMBOBOX", "", input | NativeMethods.WS_VSCROLL | NativeMethods.CBS_DROPDOWNLIST, IdListCombo);
        _newButton = CreateControl("BUTTON", "New", input | NativeMethods.BS_PUSHBUTTON, IdNewButton);
        _deleteButton = CreateControl("BUTTON", "Delete", input | NativeMethods.BS_PUSHBUTTON, IdDeleteButton);
        _nameLabel = CreateControl("STATIC", "Name", visible | NativeMethods.SS_CENTERIMAGE, 0);
        _nameEdit = CreateControl("EDIT", "", input | NativeMethods.WS_BORDER | NativeMethods.ES_AUTOHSCROLL, IdNameEdit);
        _definitionsHelp = new ContextHelp(hwnd, _font, "Columns",
            "One column per line, as key=name. Below it, start a line with spaces to give a value a meaning, as value=meaning. " +
            "A key with values does not need a name. Example: 35=MsgType, then a line with two spaces and D=New Order Single.");
        _definitionsEdit = CreateControl("EDIT", "",
            input | NativeMethods.WS_BORDER | NativeMethods.WS_VSCROLL | NativeMethods.WS_HSCROLL | NativeMethods.ES_MULTILINE |
            NativeMethods.ES_AUTOVSCROLL | NativeMethods.ES_AUTOHSCROLL | NativeMethods.ES_WANTRETURN,
            IdDefinitionsEdit);
        // The default limit of 30,000 characters would cut a complete list when it is pasted.
        NativeMethods.SendMessageW(_definitionsEdit, NativeMethods.EM_SETLIMITTEXT, new IntPtr(int.MaxValue), IntPtr.Zero);
        EditControlShortcuts.AttachSelectAll(_nameEdit);
        EditControlShortcuts.AttachSelectAll(_definitionsEdit);
        _saveButton = CreateControl("BUTTON", "Save", input | NativeMethods.BS_DEFPUSHBUTTON, NativeMethods.IDOK);
        _cancelButton = CreateControl("BUTTON", "Cancel", input | NativeMethods.BS_PUSHBUTTON, NativeMethods.IDCANCEL);
        ShowList(_index);
        FillCombo();
        Layout();
    }

    private void OnCommand(IntPtr wParam)
    {
        int id = NativeMethods.LowWord(wParam);
        int notification = NativeMethods.HighWord(wParam);
        if (id == IdListCombo && notification == NativeMethods.CBN_SELCHANGE)
        {
            int selected = NativeMethods.SendMessageW(_listCombo, NativeMethods.CB_GETCURSEL, IntPtr.Zero, IntPtr.Zero).ToInt32();
            KeepCurrentText();
            ShowList(selected);
            return;
        }

        if (id == IdNameEdit && notification == NativeMethods.EN_KILLFOCUS)
        {
            KeepCurrentText();
            FillCombo();
            return;
        }

        if (notification != NativeMethods.BN_CLICKED)
        {
            return;
        }

        switch (id)
        {
            case IdNewButton:
                KeepCurrentText();
                _lists.Add(ColumnList.Create(GetNewListName()));
                ShowList(_lists.Count - 1);
                FillCombo();
                NativeMethods.SetFocus(_nameEdit);
                NativeMethods.SendMessageW(_nameEdit, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
                break;
            case IdDeleteButton when _index >= 0:
                _lists.RemoveAt(_index);
                ShowList(Math.Min(_index, _lists.Count - 1));
                FillCombo();
                NativeMethods.SetFocus(_listCombo);
                break;
            case NativeMethods.IDOK:
                Save();
                break;
            case NativeMethods.IDCANCEL:
                Close();
                break;
        }
    }

    private void Save()
    {
        if (TrySave() is string error)
        {
            NativeMethods.MessageBoxW(_hwnd, error, Program.AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONERROR);
        }
        else
        {
            Close();
        }
    }

    /// <summary>Returns an error after opening the list that needs a correction.</summary>
    internal string? TrySave()
    {
        KeepCurrentText();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < _lists.Count; i++)
        {
            ColumnList list = _lists[i] with { Name = _lists[i].Name.Trim() };
            string? error = list.Name.Length == 0 ? "Name is required."
                : !names.Add(list.Name) ? $"There is already a list named \"{list.Name}\"."
                : null;
            IntPtr field = _nameEdit;
            if (error is null)
            {
                field = _definitionsEdit;
                try
                {
                    if (ColumnDefinitions.Parse(list.Definitions).IsEmpty)
                    {
                        error = $"{list.Name}. Add at least one column, as key=name.";
                    }
                }
                catch (ArgumentException ex)
                {
                    error = $"{list.Name}. {ex.Message}";
                }
            }

            if (error is not null)
            {
                ShowList(i);
                FillCombo();
                NativeMethods.SetFocus(field);
                return error;
            }

            _lists[i] = list;
        }

        try
        {
            _store.Save(_lists);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return "Could not save the column lists: " + ex.Message;
        }

        Saved = true;
        SavedListId = _index >= 0 ? _lists[_index].Id : null;
        return null;
    }

    private bool HasUnsavedChanges()
    {
        KeepCurrentText();
        return !_lists.SequenceEqual(_initialLists);
    }

    private bool TryCloseWithUnsavedChanges()
    {
        if (!HasUnsavedChanges())
        {
            Close();
            return _closed;
        }

        switch (UnsavedConfigurationPrompt.Show(_hwnd, "column list"))
        {
            case UnsavedConfigurationChoice.Save:
                Save();
                return _closed;
            case UnsavedConfigurationChoice.Discard:
                Close();
                return _closed;
            default:
                return false;
        }
    }

    private void Close()
    {
        // Windows gives the focus back to the owner only if it is already enabled.
        NativeMethods.EnableWindow(_owner, true);
        NativeMethods.DestroyWindow(_hwnd);
    }

    private void KeepCurrentText()
    {
        if (_index >= 0)
        {
            _lists[_index] = _lists[_index] with { Name = GetWindowText(_nameEdit), Definitions = GetWindowText(_definitionsEdit) };
        }
    }

    private void ShowList(int index)
    {
        _index = index;
        bool hasList = index >= 0;

        NativeMethods.SetWindowTextW(_nameEdit, hasList ? _lists[index].Name : string.Empty);
        NativeMethods.SetWindowTextW(_definitionsEdit, hasList ? _lists[index].Definitions : string.Empty);
        NativeMethods.EnableWindow(_nameEdit, hasList);
        NativeMethods.EnableWindow(_definitionsEdit, hasList);
        NativeMethods.EnableWindow(_deleteButton, hasList);
    }

    private void FillCombo()
    {
        NativeMethods.SendMessageW(_listCombo, NativeMethods.CB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
        foreach (ColumnList list in _lists)
        {
            NativeMethods.SendMessageW(_listCombo, NativeMethods.CB_ADDSTRING, IntPtr.Zero, list.Name);
        }

        NativeMethods.SendMessageW(_listCombo, NativeMethods.CB_SETCURSEL, new IntPtr(_index), IntPtr.Zero);
        NativeMethods.EnableWindow(_listCombo, _lists.Count > 0);
    }

    private string GetNewListName()
    {
        const string name = "New list";
        string candidate = name;
        for (int i = 2; _lists.Exists(list => string.Equals(list.Name.Trim(), candidate, StringComparison.OrdinalIgnoreCase)); i++)
        {
            candidate = $"{name} {i}";
        }

        return candidate;
    }

    private void Layout()
    {
        if (!NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client))
        {
            return;
        }

        const int margin = 16;
        const int labelWidth = 80;
        const int rowHeight = 26;
        const int gap = 10;
        const int buttonWidth = 80;
        int left = margin + labelWidth;
        int right = client.right - margin;
        int y = margin;
        Move(_listLabel, margin, y, labelWidth, rowHeight);
        Move(_listCombo, left, y, right - left - ((buttonWidth + gap) * 2), 300);
        Move(_newButton, right - (buttonWidth * 2) - gap, y, buttonWidth, rowHeight);
        Move(_deleteButton, right - buttonWidth, y, buttonWidth, rowHeight);
        y += rowHeight + gap;
        Move(_nameLabel, margin, y, labelWidth, rowHeight);
        Move(_nameEdit, left, y, right - left, rowHeight);
        y += rowHeight + gap;
        int buttonTop = client.bottom - margin - rowHeight;
        Move(_definitionsHelp?.Target ?? IntPtr.Zero, margin, y, labelWidth, rowHeight);
        Move(_definitionsEdit, left, y, right - left, buttonTop - gap - y);
        Move(_saveButton, right - (buttonWidth * 2) - gap, buttonTop, buttonWidth, rowHeight);
        Move(_cancelButton, right - buttonWidth, buttonTop, buttonWidth, rowHeight);
    }

    private IntPtr CreateControl(string className, string text, int style, int id)
    {
        IntPtr hwnd = NativeMethods.CreateWindowExW(
            0, className, text, style, 0, 0, 10, 10, _hwnd, new IntPtr(id), NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("CreateWindowExW failed for a column lists control.");
        }

        NativeMethods.SendMessageW(hwnd, NativeMethods.WM_SETFONT, _font, new IntPtr(1));
        return hwnd;
    }

    private static void Move(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.MoveWindow(hwnd, x, y, Math.Max(0, width), Math.Max(0, height), true);
        }
    }

    private static string GetWindowText(IntPtr hwnd)
    {
        var text = new StringBuilder(NativeMethods.GetWindowTextLengthW(hwnd) + 1);
        NativeMethods.GetWindowTextW(hwnd, text, text.Capacity);
        return text.ToString();
    }
}
