using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class ThemeEditorWindow
{
    private const string ClassName = "LogBladeThemeEditorWindow";
    private const int ListStyle = NativeMethods.WS_BORDER | NativeMethods.WS_TABSTOP |
        NativeMethods.WS_VSCROLL | NativeMethods.LBS_NOTIFY | NativeMethods.LBS_HASSTRINGS |
        NativeMethods.LBS_OWNERDRAWFIXED | NativeMethods.LBS_NOINTEGRALHEIGHT;
    private const int ComboStyle = NativeMethods.WS_TABSTOP | NativeMethods.WS_VSCROLL |
        NativeMethods.CBS_DROPDOWNLIST | NativeMethods.CBS_HASSTRINGS | NativeMethods.CBS_OWNERDRAWFIXED;
    private const int EditStyle = NativeMethods.WS_BORDER | NativeMethods.WS_TABSTOP | NativeMethods.ES_AUTOHSCROLL;
    private const int ButtonStyle = NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON;

    private static readonly string[] s_groups =
        ["Surfaces and controls", "Text and links", "Viewer and grid", "Selection and focus", "Progress"];
    private static readonly string[] s_modes = ["Dark", "Light", "System"];
    private static readonly NativeMethods.WindowProc s_windowProc = WindowProc;
    private static bool s_registered;

    private string[] _names;
    private readonly string _initialThemeName;
    private readonly Func<ThemeDefinition, string?> _preview;
    private readonly Func<string, ThemeDefinition, ThemeSettings?, ThemeSettings?, string?> _commitSelection;
    private readonly Func<string, string, ThemeDefinition, string?> _deleteTheme;
    private readonly Func<string, string, ThemeDefinition, ThemeSettings, ThemeSettings?, bool, string?> _renameTheme;
    private GCHandle _handle;
    private readonly WindowFocusRestore _focusRestore = new();
    private IntPtr _errorField;
    private IntPtr _hwnd;
    private IntPtr _themes, _duplicate, _deleteButton, _nameLabel, _nameEdit, _modeCombo;
    private IntPtr _groupLabel, _groupCombo, _colors, _colorLabel, _colorEdit, _choose, _status, _saveButton, _cancelButton;
    private ThemeColorField[] _fields = [];
    private ContextHelp? _modeHelp, _colorsHelp;
    private ThemeSettings? _original, _draft;
    private ThemeDefinition? _loadedDefinition, _candidate, _lastPreview;
    private (string Name, ThemeDefinition Definition, bool EmbeddedFallback) _selection;
    private string? _loadError;
    private string _name = "";
    private int _index;
    private bool _isNew, _syncing, _dialogOpen, _selectionCommitted;

    internal ThemeEditorWindow(
        string[] names,
        string selectedTheme,
        ThemeDefinition initialDefinition,
        Func<ThemeDefinition, string?> preview,
        Func<string, ThemeDefinition, ThemeSettings?, ThemeSettings?, string?> commitSelection,
        Func<string, string, ThemeDefinition, string?> deleteTheme,
        Func<string, string, ThemeDefinition, ThemeSettings, ThemeSettings?, bool, string?> renameTheme)
    {
        _names = names;
        _initialThemeName = selectedTheme;
        _selection = (selectedTheme, initialDefinition, false);
        _index = Math.Max(0, Array.FindIndex(names, name =>
            string.Equals(name, selectedTheme, StringComparison.OrdinalIgnoreCase)));
        _preview = preview;
        _commitSelection = commitSelection;
        _deleteTheme = deleteTheme;
        _renameTheme = renameTheme;
    }

    private string SavedName => _names[_index];
    private int SelectedRow => _isNew ? _names.Length : _index;
    private string DraftRowLabel => "Unsaved: " + (_name.Length == 0 ? "New theme" : _name);
    private bool IsBuiltIn => !_isNew && ThemeSettingsStore.IsBuiltInThemeName(SavedName);
    private bool IsRenamed => !_isNew && _name != SavedName;
    private bool HasChanges => _isNew || IsRenamed || _draft != _original;
    private bool CanEditName => !IsBuiltIn && _draft is not null;
    private bool Contains(IntPtr hwnd) =>
        _hwnd != IntPtr.Zero && (hwnd == _hwnd || NativeMethods.IsChild(_hwnd, hwnd));

    internal bool ShowModal(IntPtr owner, Func<NativeMethods.MSG, bool> handleDocumentCloseShortcut)
    {
        RegisterClass();
        _handle = GCHandle.Alloc(this);
        IntPtr window = NativeMethods.CreateWindowExW(
            0, ClassName, "Configure themes",
            (NativeMethods.WS_OVERLAPPEDWINDOW & ~NativeMethods.WS_MINIMIZEBOX) | NativeMethods.WS_CLIPCHILDREN,
            NativeMethods.CW_USEDEFAULT, NativeMethods.CW_USEDEFAULT, 740, 570,
            owner, IntPtr.Zero, NativeMethods.GetModuleHandleW(null), GCHandle.ToIntPtr(_handle));
        if (window == IntPtr.Zero)
        {
            if (_handle.IsAllocated)
            {
                _handle.Free();
            }

            throw new InvalidOperationException("Could not open the theme editor.");
        }

        AuxiliaryWindowRegistry.RegisterConfigurationWindow(window, TryClose, () => HasChanges);
        try
        {
            SelectTheme(_index, rememberSelection: SameName(_names[_index], _initialThemeName));
            NativeMethods.ShowWindow(window, NativeMethods.SW_SHOWNORMAL);
            NativeMethods.SetFocus(_themes);
            while (_hwnd != IntPtr.Zero)
            {
                int result = NativeMethods.GetMessageW(out NativeMethods.MSG message, IntPtr.Zero, 0, 0);
                if (result <= 0)
                {
                    if (result == 0)
                    {
                        NativeMethods.PostQuitMessage(message.wParam.ToInt32());
                    }

                    break;
                }

                if (handleDocumentCloseShortcut(message))
                {
                    continue;
                }

                if (Contains(message.hwnd))
                {
                    if (UnsavedConfigurationPrompt.IsEscapeMessage(window, message, _modeCombo, _groupCombo))
                    {
                        TryClose();
                        continue;
                    }

                    if (message.message == NativeMethods.WM_KEYDOWN && message.wParam.ToInt32() == NativeMethods.VK_TAB)
                    {
                        AppTheme.ShowKeyboardFocusCues(window);
                    }

                    if (NativeMethods.IsDialogMessageW(window, ref message))
                    {
                        continue;
                    }
                }

                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessageW(ref message);
            }
        }
        finally
        {
            Close();
            AuxiliaryWindowRegistry.Unregister(window);
            if (NativeMethods.IsWindow(owner))
            {
                NativeMethods.SetActiveWindow(owner);
            }
        }

        return _selectionCommitted;
    }


    internal void Activate()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetActiveWindow(_hwnd);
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
            lpfnWndProc = s_windowProc,
            hInstance = NativeMethods.GetModuleHandleW(null),
            hIcon = AppIcon.Big,
            hIconSm = AppIcon.Small,
            hCursor = NativeMethods.LoadCursorW(IntPtr.Zero, NativeMethods.IDC_ARROW),
            lpszClassName = ClassName
        };
        if (NativeMethods.RegisterClassExW(ref windowClass) == 0)
        {
            throw new InvalidOperationException("Could not register the theme editor.");
        }

        s_registered = true;
    }

    private static IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_NCCREATE)
        {
            NativeMethods.CREATESTRUCTW create = Marshal.PtrToStructure<NativeMethods.CREATESTRUCTW>(lParam);
            NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, create.lpCreateParams);
        }

        ThemeEditorWindow? self = WindowHandleTarget.Get<ThemeEditorWindow>(
            NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA));
        if (self is null)
        {
            return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        }

        if (self._focusRestore.Handle(hwnd, msg, wParam))
        {
            return IntPtr.Zero;
        }

        switch (msg)
        {
            case NativeMethods.WM_CREATE:
                try
                {
                    self.CreateControls(hwnd);
                    return IntPtr.Zero;
                }
                catch (InvalidOperationException ex)
                {
                    AppLog.Instance.Error("settings.theme_editor_create.failed", "failed", new LogField("message", ex.Message));
                    return new IntPtr(-1);
                }
            case NativeMethods.WM_CLOSE:
                self.TryClose();
                return IntPtr.Zero;
            case NativeMethods.WM_SIZE:
                self.Layout();
                return IntPtr.Zero;
            case NativeMethods.WM_GETMINMAXINFO:
                NativeMethods.MINMAXINFO info = Marshal.PtrToStructure<NativeMethods.MINMAXINFO>(lParam);
                info.ptMinTrackSize.x = 650;
                info.ptMinTrackSize.y = 460;
                Marshal.StructureToPtr(info, lParam, false);
                return IntPtr.Zero;
            case NativeMethods.WM_COMMAND:
                self.OnCommand(wParam, lParam);
                return IntPtr.Zero;
            case NativeMethods.WM_DRAWITEM:
                return self.DrawItem(Marshal.PtrToStructure<NativeMethods.DRAWITEMSTRUCT>(lParam)) ? new IntPtr(1) : IntPtr.Zero;
            case NativeMethods.WM_CTLCOLORSTATIC:
            case NativeMethods.WM_CTLCOLOREDIT:
            case NativeMethods.WM_CTLCOLORBTN:
            case NativeMethods.WM_CTLCOLORLISTBOX:
                return AppTheme.HandleControlColor(msg, wParam, lParam, AppTheme.SurfaceBrush);
            case NativeMethods.WM_ERASEBKGND:
                return AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
            case NativeMethods.WM_DESTROY:
                self._modeHelp?.Dispose();
                self._colorsHelp?.Dispose();
                break;
            case NativeMethods.WM_NCDESTROY:
                NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWLP_USERDATA, IntPtr.Zero);
                self._hwnd = IntPtr.Zero;
                if (self._handle.IsAllocated)
                {
                    self._handle.Free();
                }

                break;
        }

        return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void CreateControls(IntPtr hwnd)
    {
        _hwnd = hwnd;
        AppIcon.ApplyToWindow(hwnd);
        AppTheme.ApplyTopLevelWindow(hwnd);

        _themes = CreateControl("LISTBOX", "", ListStyle);
        _duplicate = CreateControl("BUTTON", "Duplicate", ButtonStyle);
        _deleteButton = CreateControl("BUTTON", "Delete", ButtonStyle);
        _nameLabel = CreateControl("STATIC", "Name", NativeMethods.SS_CENTERIMAGE);
        _nameEdit = CreateControl("EDIT", "", EditStyle);
        _modeHelp = new ContextHelp(hwnd, NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT), "Native mode",
            "Changes the appearance of native Windows controls, not the palette colors. System uses the Windows defaults.");
        _modeCombo = CreateControl("COMBOBOX", "", ComboStyle);
        _groupLabel = CreateControl("STATIC", "Colors", NativeMethods.SS_CENTERIMAGE);
        _groupCombo = CreateControl("COMBOBOX", "", ComboStyle);
        _colors = CreateControl("LISTBOX", "", ListStyle);
        _colorsHelp = new ContextHelp(hwnd, _colors, FindColorTip);
        _colorLabel = CreateControl("STATIC", "Color", NativeMethods.SS_CENTERIMAGE);
        _colorEdit = CreateControl("EDIT", "", EditStyle);
        _choose = CreateControl("BUTTON", "Choose...", ButtonStyle);
        _status = CreateControl("STATIC", "", 0);
        _saveButton = CreateControl("BUTTON", "Save", ButtonStyle | NativeMethods.BS_DEFPUSHBUTTON, NativeMethods.IDOK);
        _cancelButton = CreateControl("BUTTON", "Cancel", ButtonStyle, NativeMethods.IDCANCEL);
        SetListItems(_themes, _names.Select(ThemeLabel));
        foreach (string mode in s_modes)
        {
            AddItem(_modeCombo, NativeMethods.CB_ADDSTRING, mode);
        }

        foreach (string group in s_groups)
        {
            AddItem(_groupCombo, NativeMethods.CB_ADDSTRING, group);
        }

        SetIndex(_groupCombo, NativeMethods.CB_SETCURSEL, 0);
        PopulateColors(0);
        Layout();
        AppTheme.ApplyChildren(hwnd);
    }

    private IntPtr CreateControl(string className, string text, int style, int id = 0)
    {
        IntPtr control = NativeMethods.CreateWindowExW(
            0, className, text, NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | style,
            0, 0, 1, 1, _hwnd, new IntPtr(id), NativeMethods.GetModuleHandleW(null), IntPtr.Zero);
        if (control == IntPtr.Zero)
        {
            throw new InvalidOperationException("Could not create a theme editor control.");
        }

        NativeMethods.SendMessageW(control, NativeMethods.WM_SETFONT,
            NativeMethods.GetStockObject(NativeMethods.DEFAULT_GUI_FONT), IntPtr.Zero);
        if (className == "LISTBOX")
        {
            NativeMethods.SendMessageW(control, NativeMethods.LB_SETITEMHEIGHT, IntPtr.Zero, new IntPtr(24));
        }

        return control;
    }

    private void Layout()
    {
        if (_cancelButton == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.GetClientRect(_hwnd, out NativeMethods.RECT client);
        const int left = 12, width = 170, x = 196, label = 92, button = 116, line = 27;
        int right = client.right - 12;
        int actions = client.bottom - line - 12;
        int colorY = actions - 65;
        Move(_themes, left, 12, width, actions - 49);
        const int listButtonGap = 8;
        const int listButton = (width - listButtonGap) / 2;
        Move(_duplicate, left, actions - 29, listButton, line);
        Move(_deleteButton, left + listButton + listButtonGap, actions - 29, listButton, line);
        Move(_nameLabel, x, 12, label, line);
        Move(_nameEdit, x + label, 12, right - x - label, line);
        Move(_modeHelp?.Target ?? IntPtr.Zero, x, 47, label, line);
        Move(_modeCombo, x + label, 47, right - x - label, 145);
        Move(_groupLabel, x, 82, label, line);
        Move(_groupCombo, x + label, 82, right - x - label, 185);
        Move(_colors, x, 118, right - x, colorY - 126);
        Move(_colorLabel, x, colorY, label, line);
        Move(_colorEdit, x + label, colorY, right - x - label - button - 8, line);
        Move(_choose, right - button, colorY, button, line);
        Move(_status, x, colorY + 33, right - x, 30);
        Move(_saveButton, right - 2 * button - 8, actions, button, line);
        Move(_cancelButton, right - button, actions, button, line);
    }

    private static void Move(IntPtr hwnd, int x, int y, int width, int height)
    {
        NativeMethods.MoveWindow(hwnd, x, y, Math.Max(0, width), Math.Max(0, height), true);
    }

    private static string ThemeLabel(string name) => name switch
    {
        ThemeSettingsStore.DefaultThemeName => "Dark",
        ThemeSettingsStore.LightThemeName => "Light",
        ThemeSettingsStore.HighContrastThemeName => "High contrast",
        _ => name
    };

    private static void AddItem(IntPtr control, uint message, string text) =>
        NativeMethods.SendMessageW(control, message, IntPtr.Zero, text);

    private static void SetListItems(IntPtr list, System.Collections.Generic.IEnumerable<string> items)
    {
        NativeMethods.SendMessageW(list, NativeMethods.LB_RESETCONTENT, IntPtr.Zero, IntPtr.Zero);
        foreach (string item in items)
        {
            AddItem(list, NativeMethods.LB_ADDSTRING, item);
        }
    }

    private static void SetIndex(IntPtr control, uint message, int index) =>
        NativeMethods.SendMessageW(control, message, new IntPtr(index), IntPtr.Zero);

    private static int GetIndex(IntPtr control, uint message) =>
        NativeMethods.SendMessageW(control, message, IntPtr.Zero, IntPtr.Zero).ToInt32();

    private static bool SameName(string first, string second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private void SelectTheme(int index, bool rememberSelection = true)
    {
        string name = _names[index];
        bool loaded = ThemeSettingsStore.TryReadThemeFile(
            name, ThemeSettingsStore.GetStorePath(name), out ThemeSettings settings,
            out ThemeDefinition definition, out string? error);
        ShowTheme(index, loaded ? settings : null, loaded ? definition : null, error);
        if (rememberSelection && _candidate is not null)
        {
            _selection = (name, _candidate, false);
        }
    }

    private void ShowTheme(int index, ThemeSettings? settings, ThemeDefinition? definition, string? loadError = null)
    {
        _index = index;
        _isNew = false;
        _name = _names[index];
        _loadError = loadError;
        _original = settings;
        _draft = _original is null ? null : _original with { };
        _loadedDefinition = definition;
        SyncControls();
    }

    private void ChangeTheme(int index)
    {
        if ((uint)index >= (uint)_names.Length || index == SelectedRow)
        {
            return;
        }

        string target = _names[index];
        if (HasChanges)
        {
            SetIndex(_themes, NativeMethods.LB_SETCURSEL, SelectedRow);
            switch (Prompt())
            {
                case UnsavedConfigurationChoice.Save:
                    if (!TrySaveDraft(selectSavedTheme: false))
                    {
                        return;
                    }

                    break;
                case UnsavedConfigurationChoice.Discard:
                    if (_isNew)
                    {
                        RemoveDraftRow();
                    }

                    break;
                default:
                    return;
            }
        }

        SelectTheme(Array.IndexOf(_names, target));
    }

    private void DeleteSelectedTheme()
    {
        string deletedName = SavedName;
        if (_isNew || IsBuiltIn || !ConfirmDelete(deletedName))
        {
            return;
        }

        (int nextIndex, ThemeSettings? settings, ThemeDefinition definition) =
            ThemeSettingsStore.FindThemeAfterRemoval(AppContext.BaseDirectory, _names, _index);
        string nextName = _names[nextIndex];
        if (_deleteTheme(deletedName, nextName, definition) is string error)
        {
            AppLog.Instance.Error("settings.theme_editor_delete.failed", "failed",
                new LogField("theme", deletedName), new LogField("message", error));
            ShowError(error);
            return;
        }

        _names = _names.Where(name => !SameName(name, deletedName)).ToArray();
        SetListItems(_themes, _names.Select(ThemeLabel));
        _lastPreview = definition;
        _selection = (nextName, definition, settings is null);
        ShowTheme(Array.IndexOf(_names, nextName),
            settings ?? ThemeColorField.FromPalette(ThemeSettingsStore.DefaultPalette), definition);
        NativeMethods.SetFocus(_themes);
    }

    private bool ConfirmDelete(string savedName)
    {
        string message = "Permanently delete the custom theme '" + savedName + "'?";
        if (HasChanges)
        {
            message += "\n\nUnsaved changes will also be discarded.";
        }

        _dialogOpen = true;
        try
        {
            return NativeMethods.MessageBoxW(_hwnd, message, Program.AppTitle,
                NativeMethods.MB_YESNO | NativeMethods.MB_ICONWARNING | NativeMethods.MB_DEFBUTTON2) == NativeMethods.IDYES;
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void DuplicateTheme()
    {
        if (_draft is null || _candidate is null || HasChanges)
        {
            return;
        }

        if (!ThemeSettingsStore.TrySuggestThemeCopyName(
                AppContext.BaseDirectory, SavedName, _names, out string copyName, out string? error))
        {
            ShowSaveFailure(SavedName, error ?? "Could not duplicate theme.");
            return;
        }

        _draft = _candidate.FollowsWindowsHighContrast
            ? ThemeColorField.FromPalette(AppTheme.CurrentPalette)
            : _draft with { };
        _isNew = true;
        _name = copyName;
        _original = null;
        _loadedDefinition = null;
        AddItem(_themes, NativeMethods.LB_ADDSTRING, DraftRowLabel);
        SyncControls();
        NativeMethods.SetFocus(_nameEdit);
        NativeMethods.SendMessageW(_nameEdit, NativeMethods.EM_SETSEL, IntPtr.Zero, new IntPtr(-1));
    }

    private void RemoveDraftRow() =>
        NativeMethods.SendMessageW(_themes, NativeMethods.LB_DELETESTRING, new IntPtr(_names.Length), IntPtr.Zero);

    private void SyncControls()
    {
        _syncing = true;
        try
        {
            SetIndex(_themes, NativeMethods.LB_SETCURSEL, SelectedRow);
            NativeMethods.SetWindowTextW(_nameEdit, _name);
            NativeMethods.SendMessageW(_nameEdit, NativeMethods.EM_SETREADONLY,
                CanEditName ? IntPtr.Zero : new IntPtr(1), IntPtr.Zero);
            SetIndex(_modeCombo, NativeMethods.CB_SETCURSEL, Array.FindIndex(s_modes,
                mode => string.Equals(mode, _draft?.NativeMode, StringComparison.OrdinalIgnoreCase)));
            NativeMethods.EnableWindow(_modeCombo, _draft is not null && !IsBuiltIn);
            SyncColorEdit();
        }
        finally
        {
            _syncing = false;
        }

        RefreshDraft();
    }

    private void PopulateColors(int group)
    {
        _colorsHelp?.ResetHover();
        _fields = ThemeColorField.All.Where(field => (int)field.Group == group).ToArray();
        SetListItems(_colors, _fields.Select(field => field.Label));
        SetIndex(_colors, NativeMethods.LB_SETCURSEL, 0);
    }

    private ContextHelp.Tip? FindColorTip(NativeMethods.POINT point)
    {
        IntPtr position = new((point.x & 0xFFFF) | ((point.y & 0xFFFF) << 16));
        IntPtr hit = NativeMethods.SendMessageW(_colors, NativeMethods.LB_ITEMFROMPOINT, IntPtr.Zero, position);
        int index = NativeMethods.LowWord(hit);
        if (NativeMethods.HighWord(hit) != 0 || (uint)index >= (uint)_fields.Length ||
            _fields[index].HelpText is not string text)
        {
            return null;
        }

        NativeMethods.RECT row = default;
        if (NativeMethods.SendMessageW(_colors, NativeMethods.LB_GETITEMRECT, new IntPtr(index), ref row).ToInt32() == NativeMethods.LB_ERR ||
            point.x < row.left || point.x >= row.right || point.y < row.top || point.y >= row.bottom)
        {
            return null;
        }

        NativeMethods.POINT anchor = new() { x = row.left, y = row.bottom };
        return NativeMethods.ClientToScreen(_colors, ref anchor) ? new ContextHelp.Tip(text, anchor.x, anchor.y) : null;
    }

    private ThemeColorField? SelectedField
    {
        get
        {
            int index = GetIndex(_colors, NativeMethods.LB_GETCURSEL);
            return index >= 0 && index < _fields.Length ? _fields[index] : null;
        }
    }

    private void SelectInvalidColor()
    {
        ThemeColorField field = ThemeColorField.All.First(color => !ThemeSettingsStore.TryParseColorSource(color.Read(_draft!), out _));
        if (field == SelectedField)
        {
            return;
        }

        SetIndex(_groupCombo, NativeMethods.CB_SETCURSEL, (int)field.Group);
        PopulateColors((int)field.Group);
        SetIndex(_colors, NativeMethods.LB_SETCURSEL, Array.IndexOf(_fields, field));
        SyncColorEdit();
    }

    private void SyncColorEdit()
    {
        bool wasSyncing = _syncing;
        _syncing = true;
        try
        {
            ThemeColorField? field = SelectedField;
            NativeMethods.SetWindowTextW(_colorEdit, _draft is not null && field is not null ? field.Read(_draft) ?? "" : "");
            bool editable = _draft is not null && field is not null && !IsBuiltIn;
            NativeMethods.SendMessageW(_colorEdit, NativeMethods.EM_SETREADONLY,
                editable ? IntPtr.Zero : new IntPtr(1), IntPtr.Zero);
            NativeMethods.EnableWindow(_choose, editable);
        }
        finally
        {
            _syncing = wasSyncing;
        }
    }

    private void RefreshDraft()
    {
        string? error = _loadError;
        _errorField = IntPtr.Zero;
        ThemeDefinition? validPreview = null;
        if (_draft is not null)
        {
            ThemeDefinition? definition = _loadedDefinition;
            if (!IsBuiltIn && !ThemeSettingsStore.TryCreateDefinition(_draft, out definition, out error))
            {
                _errorField = GetIndex(_modeCombo, NativeMethods.CB_GETCURSEL) < 0 ? _modeCombo : _colorEdit;
            }

            if (definition is not null)
            {
                if (definition != _lastPreview)
                {
                    error = _preview(definition);
                    if (error is null)
                    {
                        _lastPreview = definition;
                    }
                }

                if (error is null)
                {
                    validPreview = definition;
                }
            }
        }

        if (error is null && (_isNew || IsRenamed))
        {
            if (!PortableConfigurationPaths.IsValidThemeName(_name) || ThemeSettingsStore.IsBuiltInThemeName(_name))
            {
                error = "Choose a non-reserved name with letters, numbers, '_' or '-'.";
            }
            else if ((_isNew || !SameName(_name, SavedName)) && _names.Contains(_name, StringComparer.OrdinalIgnoreCase))
            {
                error = "A theme with this name already exists.";
            }

            if (error is not null)
            {
                _errorField = _nameEdit;
            }
        }

        _candidate = error is null ? validPreview : null;
        NativeMethods.SetWindowTextW(_status, error ?? "");
        NativeMethods.EnableWindow(_saveButton, _candidate is not null && HasChanges);
        NativeMethods.EnableWindow(_duplicate, _candidate is not null && !HasChanges);
        NativeMethods.EnableWindow(_deleteButton, !_isNew && !IsBuiltIn);
        NativeMethods.InvalidateRect(_colors, IntPtr.Zero, false);
    }

    private void OnCommand(IntPtr command, IntPtr control)
    {
        if (_syncing || _dialogOpen || _cancelButton == IntPtr.Zero)
        {
            return;
        }

        int notification = NativeMethods.HighWord(command);
        if (control == _themes && notification == NativeMethods.LBN_SELCHANGE)
        {
            ChangeTheme(GetIndex(_themes, NativeMethods.LB_GETCURSEL));
        }
        else if (control == _groupCombo && notification == NativeMethods.CBN_SELCHANGE)
        {
            PopulateColors(GetIndex(_groupCombo, NativeMethods.CB_GETCURSEL));
            SyncColorEdit();
        }
        else if (control == _colors && notification == NativeMethods.LBN_SELCHANGE)
        {
            SyncColorEdit();
        }
        else if (control == _colors && notification == NativeMethods.LBN_DBLCLK)
        {
            ChooseColor();
        }
        else if (control == _modeCombo && notification == NativeMethods.CBN_SELCHANGE && _draft is not null && !IsBuiltIn)
        {
            int index = GetIndex(_modeCombo, NativeMethods.CB_GETCURSEL);
            if ((uint)index < (uint)s_modes.Length)
            {
                _draft.NativeMode = s_modes[index];
                RefreshDraft();
            }
        }
        else if (control == _nameEdit && notification == NativeMethods.EN_CHANGE && CanEditName)
        {
            _name = ReadText(_nameEdit);
            if (_isNew)
            {
                RemoveDraftRow();
                AddItem(_themes, NativeMethods.LB_ADDSTRING, DraftRowLabel);
                SetIndex(_themes, NativeMethods.LB_SETCURSEL, SelectedRow);
            }

            RefreshDraft();
        }
        else if (control == _colorEdit && notification == NativeMethods.EN_CHANGE && _draft is not null && !IsBuiltIn)
        {
            SelectedField?.Write(_draft, ReadText(_colorEdit));
            RefreshDraft();
        }
        else if (notification == NativeMethods.BN_CLICKED)
        {
            if (control == _duplicate) DuplicateTheme();
            else if (control == _deleteButton) DeleteSelectedTheme();
            else if (control == _choose) ChooseColor();
            else if (control == _cancelButton) TryClose(promptForUnsavedChanges: false);
            else if (control == IntPtr.Zero && NativeMethods.LowWord(command) == NativeMethods.IDCANCEL) TryClose();
            else if (control == _saveButton || (control == IntPtr.Zero && NativeMethods.LowWord(command) == NativeMethods.IDOK))
            {
                if (HasChanges)
                {
                    TrySaveDraft(selectSavedTheme: true);
                }
            }
        }
    }

    private void ChooseColor()
    {
        if (_draft is null || IsBuiltIn || SelectedField is not ThemeColorField field)
        {
            return;
        }

        _colorsHelp?.ResetHover();
        (int initialColor, bool fromDraft) = field.ResolveEditorColor(_draft, AppTheme.CurrentPalette, NativeMethods.GetSysColor);
        IntPtr customColors = Marshal.AllocHGlobal(sizeof(int) * 16);
        _dialogOpen = true;
        try
        {
            for (int i = 0; i < 16; i++)
            {
                Marshal.WriteInt32(customColors, i * sizeof(int), 0x00FFFFFF);
            }

            NativeMethods.CHOOSECOLORW choice = new()
            {
                lStructSize = (uint)Marshal.SizeOf<NativeMethods.CHOOSECOLORW>(),
                hwndOwner = _hwnd,
                rgbResult = initialColor,
                lpCustColors = customColors,
                Flags = NativeMethods.CC_RGBINIT | NativeMethods.CC_FULLOPEN
            };
            if (NativeMethods.ChooseColorW(ref choice) && (!fromDraft || choice.rgbResult != initialColor))
            {
                field.Write(_draft, ThemeColorField.FormatColor(choice.rgbResult));
                SyncColorEdit();
                RefreshDraft();
            }
        }
        finally
        {
            _dialogOpen = false;
            Marshal.FreeHGlobal(customColors);
        }
    }

    private bool DrawItem(NativeMethods.DRAWITEMSTRUCT item)
    {
        bool isCombo = item.hwndItem == _groupCombo || item.hwndItem == _modeCombo;
        if (item.hwndItem != _themes && item.hwndItem != _colors && !isCombo)
        {
            return false;
        }

        NativeMethods.RECT row = item.rcItem;
        bool selected = (item.itemState & NativeMethods.ODS_SELECTED) != 0;
        bool enabled = NativeMethods.IsWindowEnabled(item.hwndItem);
        NativeMethods.FillRect(item.hDC, ref row, selected ? AppTheme.SelectionBrush : AppTheme.ControlBrush);
        int index = unchecked((int)item.itemID);
        NativeMethods.RECT text = row;
        text.left += 6;
        text.right -= 6;
        int textColor = !enabled ? AppTheme.DisabledTextColor :
            selected ? AppTheme.SelectionTextColor : AppTheme.TextColor;

        if (item.hwndItem == _colors && index >= 0 && index < _fields.Length)
        {
            ThemeColorField field = _fields[index];
            if (_draft is not null)
            {
                NativeMethods.RECT swatch = row;
                swatch.left += 7;
                swatch.right = swatch.left + 22;
                swatch.top += 4;
                swatch.bottom -= 4;
                int color = field.ResolveEditorColor(IsBuiltIn ? null : _draft, AppTheme.CurrentPalette, NativeMethods.GetSysColor).Color;
                IntPtr brush = NativeMethods.CreateSolidBrush(color);
                if (brush != IntPtr.Zero)
                {
                    NativeMethods.FillRect(item.hDC, ref swatch, brush);
                    NativeMethods.DeleteObject(brush);
                }

                NativeMethods.FrameRect(item.hDC, ref swatch, AppTheme.InteractiveBorderBrush);
                text.left = swatch.right + 8;
            }

            NativeMethods.RECT value = text;
            int valueWidth = Math.Min(158, Math.Max(0, (row.right - row.left) / 2));
            value.left = value.right - valueWidth;
            text.right = value.left - 8;
            DrawText(item.hDC, field.Label, text, textColor);
            if (field.HelpText is not null && _colorsHelp is not null &&
                NativeMethods.GetTextExtentPoint32W(item.hDC, field.Label, field.Label.Length, out NativeMethods.SIZE size))
            {
                int iconLeft = text.left + size.cx + 6;
                if (iconLeft + ContextHelp.IconSize <= text.right)
                {
                    _colorsHelp.DrawIcon(item.hDC, iconLeft, row.top, row.bottom, textColor);
                }
            }

            DrawText(item.hDC, _draft is null ? "" : field.Read(_draft) ?? "", value, textColor);
        }
        else
        {
            string[]? items = item.hwndItem == _modeCombo ? s_modes : item.hwndItem == _groupCombo ? s_groups : null;
            if (items is not null && (uint)index < (uint)items.Length)
            {
                DrawText(item.hDC, items[index], text, textColor);
            }
            else if (item.hwndItem == _themes && (uint)index < (uint)_names.Length)
            {
                DrawText(item.hDC, ThemeLabel(_names[index]), text, textColor);
            }
            else if (item.hwndItem == _themes && _isNew && index == _names.Length)
            {
                DrawText(item.hDC, DraftRowLabel, text, textColor);
            }
        }

        if ((item.itemState & NativeMethods.ODS_FOCUS) != 0 && AppTheme.IsKeyboardFocusVisible(item.hwndItem))
        {
            NativeMethods.FrameRect(item.hDC, ref row, AppTheme.FocusBrush);
        }

        return true;
    }

    private static void DrawText(IntPtr hdc, string value, NativeMethods.RECT rect, int color)
    {
        if (rect.right <= rect.left)
        {
            return;
        }

        NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        NativeMethods.SetTextColor(hdc, color);
        NativeMethods.DrawTextW(hdc, value, value.Length, ref rect, NativeMethods.DT_SINGLELINE |
            NativeMethods.DT_VCENTER | NativeMethods.DT_END_ELLIPSIS | NativeMethods.DT_NOPREFIX);
    }

    private static string ReadText(IntPtr hwnd)
    {
        int length = NativeMethods.GetWindowTextLengthW(hwnd);
        var buffer = new StringBuilder(length + 1);
        NativeMethods.GetWindowTextW(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private bool TryClose() => TryClose(promptForUnsavedChanges: true);

    private bool TryClose(bool promptForUnsavedChanges)
    {
        if (_dialogOpen)
        {
            return false;
        }

        bool saveDraft = false;
        if (promptForUnsavedChanges && HasChanges)
        {
            switch (Prompt())
            {
                case UnsavedConfigurationChoice.Save: saveDraft = true; break;
                case UnsavedConfigurationChoice.Discard: break;
                default: return false;
            }
        }

        if (saveDraft)
        {
            if (!TrySaveDraft(selectSavedTheme: true, closing: true))
            {
                return false;
            }
        }
        else
        {
            (string name, ThemeDefinition definition, bool embeddedFallback) = _selection;
            if (!embeddedFallback && !SameName(name, _initialThemeName) &&
                !ThemeSettingsStore.TryReadThemeFile(name, ThemeSettingsStore.GetStorePath(name), out _, out definition,
                    out string? loadError))
            {
                ShowSaveFailure(name, loadError ?? "Could not load theme.");
                return false;
            }

            if (_commitSelection(name, definition, null, null) is string error)
            {
                ShowSaveFailure(name, error);
                return false;
            }
        }

        _selectionCommitted = true;
        Close();
        return true;
    }

    private UnsavedConfigurationChoice Prompt()
    {
        _dialogOpen = true;
        try
        {
            return UnsavedConfigurationPrompt.Show(_hwnd, "theme");
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private bool ValidateDraftForSave()
    {
        if (_candidate is not null)
        {
            return true;
        }

        if (_errorField == _colorEdit)
        {
            SelectInvalidColor();
        }

        if (_errorField != IntPtr.Zero)
        {
            NativeMethods.SetFocus(_errorField);
        }

        string error = ReadText(_status);
        ShowSaveFailure(_name, string.IsNullOrEmpty(error) ? "Could not validate theme." : error);
        return false;
    }

    private bool TrySaveDraft(bool selectSavedTheme, bool closing = false)
    {
        if (!ValidateDraftForSave())
        {
            return false;
        }

        string savedName = SavedName;
        bool renamed = IsRenamed;
        string? error;
        if (renamed)
        {
            error = _renameTheme(savedName, _name, _candidate!, _original!, _draft == _original ? null : _draft, closing);
        }
        else if (closing)
        {
            error = _commitSelection(_name, _candidate!, _draft, _original);
        }
        else
        {
            error = ThemeSettingsStore.TrySaveCustomTheme(AppContext.BaseDirectory, _name, _draft!, _original, out string? saveError)
                ? null
                : saveError ?? "Could not save theme.";
        }

        if (error is not null)
        {
            ShowSaveFailure(_name, error);
            return false;
        }

        if (closing)
        {
            return true;
        }

        if (selectSavedTheme || (!_isNew && SameName(savedName, _selection.Name)))
        {
            _selection = (_name, _candidate!, false);
        }

        if (_isNew || renamed)
        {
            _names = ThemeSettingsStore.AddEditorThemeName(
                renamed ? _names.Where(name => name != savedName) : _names, _name);
            _index = Array.IndexOf(_names, _name);
            _isNew = false;
            SetListItems(_themes, _names.Select(ThemeLabel));
        }

        _original = _draft! with { };
        _loadedDefinition = _candidate;
        SyncControls();
        return true;
    }

    private void ShowSaveFailure(string themeName, string error)
    {
        AppLog.Instance.Error("settings.theme_editor_save.failed", "failed",
            new LogField("theme", themeName), new LogField("message", error));
        ShowError(error);
    }

    private void ShowError(string error)
    {
        _dialogOpen = true;
        try
        {
            NativeMethods.MessageBoxW(_hwnd, error, Program.AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONERROR);
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    private void Close()
    {
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
        }
    }
}
