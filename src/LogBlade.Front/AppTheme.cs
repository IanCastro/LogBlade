using System;
using System.Collections.Generic;
using System.Text;

internal static class AppTheme
{
    internal sealed class PreparedThemeResources : IDisposable
    {
        internal readonly ThemeDefinition? Definition;
        internal readonly ThemePalette Palette;
        internal IntPtr BackgroundBrush;
        internal IntPtr SurfaceBrush;
        internal IntPtr ControlBrush;
        internal IntPtr ButtonBrush;
        internal IntPtr BorderBrush;
        internal IntPtr GridLineBrush;
        internal IntPtr TrailingAreaBrush;
        internal IntPtr SelectionBrush;
        internal IntPtr InactiveSelectionBrush;
        internal IntPtr AccentBrush;
        internal IntPtr ProgressBrush;
        internal IntPtr HoverBrush;
        internal IntPtr InteractiveBorderBrush;
        internal IntPtr DataRowBrush;
        internal IntPtr HeaderBrush;
        internal IntPtr PressedBrush;
        internal IntPtr FocusBrush;
        internal IntPtr BorderPen;
        internal IntPtr AccentPen;
        internal IntPtr InteractiveBorderPen;
        internal IntPtr CheckmarkPen;
        internal IntPtr DisabledCheckmarkPen;
        private bool _transferred;

        internal PreparedThemeResources(ThemePalette palette, ThemeDefinition? definition = null)
        {
            Definition = definition;
            Palette = palette;
            try
            {
                BackgroundBrush = CreateBrushObject(palette.Background);
                SurfaceBrush = CreateBrushObject(palette.Surface);
                ControlBrush = CreateBrushObject(palette.Control);
                ButtonBrush = CreateBrushObject(palette.Button);
                BorderBrush = CreateBrushObject(palette.Border);
                GridLineBrush = CreateBrushObject(palette.GridLine);
                TrailingAreaBrush = CreateBrushObject(palette.TrailingArea);
                SelectionBrush = CreateBrushObject(palette.Selection);
                InactiveSelectionBrush = CreateBrushObject(palette.InactiveSelection);
                AccentBrush = CreateBrushObject(palette.Accent);
                ProgressBrush = CreateBrushObject(palette.Progress);
                HoverBrush = CreateBrushObject(palette.Hover);
                InteractiveBorderBrush = CreateBrushObject(palette.InteractiveBorder);
                DataRowBrush = CreateBrushObject(palette.DataRow);
                HeaderBrush = CreateBrushObject(palette.Header);
                PressedBrush = CreateBrushObject(palette.Pressed);
                FocusBrush = CreateBrushObject(palette.Focus);
                BorderPen = CreatePenObject(palette.Border);
                AccentPen = CreatePenObject(palette.Accent);
                InteractiveBorderPen = CreatePenObject(palette.InteractiveBorder);
                CheckmarkPen = CreatePenObject(palette.Text, width: 2);
                DisabledCheckmarkPen = CreatePenObject(palette.DisabledText, width: 2);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void TransferToCurrent()
        {
            if (_transferred)
            {
                throw new InvalidOperationException("Theme resources were already applied.");
            }

            s_definition = Definition;
            s_palette = Palette;
            s_backgroundBrush = Take(ref BackgroundBrush);
            s_surfaceBrush = Take(ref SurfaceBrush);
            s_controlBrush = Take(ref ControlBrush);
            s_buttonBrush = Take(ref ButtonBrush);
            s_borderBrush = Take(ref BorderBrush);
            s_gridLineBrush = Take(ref GridLineBrush);
            s_trailingAreaBrush = Take(ref TrailingAreaBrush);
            s_selectionBrush = Take(ref SelectionBrush);
            s_inactiveSelectionBrush = Take(ref InactiveSelectionBrush);
            s_accentBrush = Take(ref AccentBrush);
            s_progressBrush = Take(ref ProgressBrush);
            s_hoverBrush = Take(ref HoverBrush);
            s_interactiveBorderBrush = Take(ref InteractiveBorderBrush);
            s_dataRowBrush = Take(ref DataRowBrush);
            s_headerBrush = Take(ref HeaderBrush);
            s_pressedBrush = Take(ref PressedBrush);
            s_focusBrush = Take(ref FocusBrush);
            s_borderPen = Take(ref BorderPen);
            s_accentPen = Take(ref AccentPen);
            s_interactiveBorderPen = Take(ref InteractiveBorderPen);
            s_checkmarkPen = Take(ref CheckmarkPen);
            s_disabledCheckmarkPen = Take(ref DisabledCheckmarkPen);
            _transferred = true;
        }

        public void Dispose()
        {
            DeleteObject(ref BackgroundBrush);
            DeleteObject(ref SurfaceBrush);
            DeleteObject(ref ControlBrush);
            DeleteObject(ref ButtonBrush);
            DeleteObject(ref BorderBrush);
            DeleteObject(ref GridLineBrush);
            DeleteObject(ref TrailingAreaBrush);
            DeleteObject(ref SelectionBrush);
            DeleteObject(ref InactiveSelectionBrush);
            DeleteObject(ref AccentBrush);
            DeleteObject(ref ProgressBrush);
            DeleteObject(ref HoverBrush);
            DeleteObject(ref InteractiveBorderBrush);
            DeleteObject(ref DataRowBrush);
            DeleteObject(ref HeaderBrush);
            DeleteObject(ref PressedBrush);
            DeleteObject(ref FocusBrush);
            DeleteObject(ref BorderPen);
            DeleteObject(ref AccentPen);
            DeleteObject(ref InteractiveBorderPen);
            DeleteObject(ref CheckmarkPen);
            DeleteObject(ref DisabledCheckmarkPen);
        }

        private static IntPtr Take(ref IntPtr value)
        {
            IntPtr result = value;
            value = IntPtr.Zero;
            return result;
        }
    }

    private static ThemeDefinition? s_definition = ThemeSettingsStore.DefaultDefinition;
    private static ThemePalette s_palette = ThemeSettingsStore.DefaultPalette;

    public static int BackgroundColor => s_palette.Background;
    public static int SurfaceColor => s_palette.Surface;
    public static int ControlColor => s_palette.Control;
    public static int ButtonColor => s_palette.Button;
    public static int BorderColor => s_palette.Border;
    public static int GridLineColor => s_palette.GridLine;
    public static int TextColor => s_palette.Text;
    public static int MutedTextColor => s_palette.MutedText;
    public static int DisabledTextColor => s_palette.DisabledText;
    public static int SecondaryTextColor => s_palette.SecondaryText;
    public static int TooltipBackgroundColor => s_palette.TooltipBackground;
    public static int TooltipTextColor => s_palette.TooltipText;
    public static int TrailingAreaColor => s_palette.TrailingArea;
    public static int SelectionColor => s_palette.Selection;
    public static int SelectionTextColor => s_palette.SelectionText;
    public static int InactiveSelectionColor => s_palette.InactiveSelection;
    public static int AccentColor => s_palette.Accent;
    public static int ProgressColor => s_palette.Progress;
    public static int LinkColor => s_palette.Link;
    public static int LinkFocusColor => s_palette.LinkFocus;
    public static int HoverColor => s_palette.Hover;
    public static int InteractiveBorderColor => s_palette.InteractiveBorder;
    public static int DataRowColor => s_palette.DataRow;
    public static int HeaderColor => s_palette.Header;
    public static int PressedColor => s_palette.Pressed;
    public static int FocusColor => s_palette.Focus;
    internal static ThemeNativeMode NativeMode => s_palette.NativeMode;
    internal static ThemePalette CurrentPalette => s_palette;
    internal static ThemeDefinition CurrentDefinition => s_definition ?? ThemeSettingsStore.DefaultDefinition;
    internal static bool RequiresSystemColorRefresh =>
        NeedsSystemColorRefresh(s_definition);

    private const nuint ButtonSubclassId = 0x4C424454;
    private const nuint ComboSubclassId = 0x4C42434D;
    private static readonly NativeMethods.SubclassProc s_controlSubclassProc = ControlSubclassProc;
    private static readonly HashSet<IntPtr> s_hoveredButtons = [];

    private static IntPtr s_backgroundBrush;
    private static IntPtr s_surfaceBrush;
    private static IntPtr s_controlBrush;
    private static IntPtr s_buttonBrush;
    private static IntPtr s_borderBrush;
    private static IntPtr s_gridLineBrush;
    private static IntPtr s_trailingAreaBrush;
    private static IntPtr s_selectionBrush;
    private static IntPtr s_inactiveSelectionBrush;
    private static IntPtr s_accentBrush;
    private static IntPtr s_progressBrush;
    private static IntPtr s_hoverBrush;
    private static IntPtr s_interactiveBorderBrush;
    private static IntPtr s_dataRowBrush;
    private static IntPtr s_headerBrush;
    private static IntPtr s_pressedBrush;
    private static IntPtr s_focusBrush;
    private static IntPtr s_borderPen;
    private static IntPtr s_accentPen;
    private static IntPtr s_interactiveBorderPen;
    private static IntPtr s_checkmarkPen;
    private static IntPtr s_disabledCheckmarkPen;

    public static IntPtr BackgroundBrush => GetBrush(ref s_backgroundBrush, BackgroundColor);
    public static IntPtr SurfaceBrush => GetBrush(ref s_surfaceBrush, SurfaceColor);
    public static IntPtr ControlBrush => GetBrush(ref s_controlBrush, ControlColor);
    public static IntPtr ButtonBrush => GetBrush(ref s_buttonBrush, ButtonColor);
    public static IntPtr BorderBrush => GetBrush(ref s_borderBrush, BorderColor);
    public static IntPtr GridLineBrush => GetBrush(ref s_gridLineBrush, GridLineColor);
    public static IntPtr TrailingAreaBrush => GetBrush(ref s_trailingAreaBrush, TrailingAreaColor);
    public static IntPtr SelectionBrush => GetBrush(ref s_selectionBrush, SelectionColor);
    public static IntPtr InactiveSelectionBrush => GetBrush(ref s_inactiveSelectionBrush, InactiveSelectionColor);
    public static IntPtr AccentBrush => GetBrush(ref s_accentBrush, AccentColor);
    public static IntPtr ProgressBrush => GetBrush(ref s_progressBrush, ProgressColor);
    public static IntPtr HoverBrush => GetBrush(ref s_hoverBrush, HoverColor);
    public static IntPtr InteractiveBorderBrush => GetBrush(ref s_interactiveBorderBrush, InteractiveBorderColor);
    public static IntPtr DataRowBrush => GetBrush(ref s_dataRowBrush, DataRowColor);
    public static IntPtr HeaderBrush => GetBrush(ref s_headerBrush, HeaderColor);
    public static IntPtr PressedBrush => GetBrush(ref s_pressedBrush, PressedColor);
    public static IntPtr FocusBrush => GetBrush(ref s_focusBrush, FocusColor);

    public static void Initialize(ThemePalette palette)
    {
        using PreparedThemeResources prepared = PreparePalette(palette);
        ApplyPreparedPalette(prepared, Array.Empty<IntPtr>());
    }

    public static void Initialize(ThemeDefinition definition)
    {
        using PreparedThemeResources prepared = PrepareDefinition(definition);
        ApplyPreparedPalette(prepared, Array.Empty<IntPtr>());
    }

    internal static PreparedThemeResources PreparePalette(ThemePalette palette) =>
        new(palette ?? throw new ArgumentNullException(nameof(palette)));

    internal static PreparedThemeResources PrepareDefinition(
        ThemeDefinition definition,
        Func<bool?>? queryHighContrast = null,
        Func<int, int>? systemColorResolver = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        bool? highContrastEnabled = definition.FollowsWindowsHighContrast
            ? (queryHighContrast ?? NativeMethods.QueryWindowsHighContrast)()
            : null;
        ThemePalette palette = definition.ResolveEffectivePalette(highContrastEnabled, systemColorResolver);
        return new PreparedThemeResources(palette, definition);
    }

    internal static PreparedThemeResources? PrepareSystemColorRefresh(
        Func<bool?>? queryHighContrast = null,
        Func<int, int>? systemColorResolver = null)
    {
        ThemeDefinition? definition = s_definition;
        return definition is not null && NeedsSystemColorRefresh(definition)
            ? PrepareDefinition(definition, queryHighContrast, systemColorResolver)
            : null;
    }

    private static bool NeedsSystemColorRefresh(ThemeDefinition? definition) =>
        definition is not null &&
        (definition.FollowsWindowsHighContrast || definition.UsesSystemColors ||
            definition.NativeMode == ThemeNativeMode.System);

    internal static void ApplyPreparedPalette(
        PreparedThemeResources prepared,
        IReadOnlyList<IntPtr> topLevelWindows)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        ArgumentNullException.ThrowIfNull(topLevelWindows);

        IntPtr[] previousObjects =
        [
            s_backgroundBrush,
            s_surfaceBrush,
            s_controlBrush,
            s_buttonBrush,
            s_borderBrush,
            s_gridLineBrush,
            s_trailingAreaBrush,
            s_selectionBrush,
            s_inactiveSelectionBrush,
            s_accentBrush,
            s_progressBrush,
            s_hoverBrush,
            s_interactiveBorderBrush,
            s_dataRowBrush,
            s_headerBrush,
            s_pressedBrush,
            s_focusBrush,
            s_borderPen,
            s_accentPen,
            s_interactiveBorderPen,
            s_checkmarkPen,
            s_disabledCheckmarkPen
        ];
        prepared.TransferToCurrent();
        try
        {
            ApplyNativeMode();

            HashSet<IntPtr> roots = [];
            for (int i = 0; i < topLevelWindows.Count; i++)
            {
                IntPtr hwnd = topLevelWindows[i];
                if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd) || !roots.Add(hwnd))
                {
                    continue;
                }

                ApplyTopLevelWindow(hwnd);
                ApplyChildren(hwnd);
            }

            foreach (IntPtr hwnd in roots)
            {
                NativeMethods.RedrawWindow(
                    hwnd,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    NativeMethods.RDW_INVALIDATE |
                    NativeMethods.RDW_ERASE |
                    NativeMethods.RDW_FRAME |
                    NativeMethods.RDW_ALLCHILDREN);
            }
        }
        finally
        {
            for (int i = 0; i < previousObjects.Length; i++)
            {
                if (previousObjects[i] != IntPtr.Zero)
                {
                    NativeMethods.DeleteObject(previousObjects[i]);
                }
            }
        }
    }

    private static void ApplyNativeMode()
    {
        try
        {
            const int defaultMode = 0;
            const int forceDarkMode = 2;
            const int forceLightMode = 3;
            int preferredMode = s_palette.NativeMode switch
            {
                ThemeNativeMode.Dark => forceDarkMode,
                ThemeNativeMode.Light => forceLightMode,
                _ => defaultMode
            };
            NativeMethods.SetPreferredAppMode(preferredMode);
            NativeMethods.RefreshImmersiveColorPolicyState();
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    public static void Dispose()
    {
        DeleteBrush(ref s_backgroundBrush);
        DeleteBrush(ref s_surfaceBrush);
        DeleteBrush(ref s_controlBrush);
        DeleteBrush(ref s_buttonBrush);
        DeleteBrush(ref s_borderBrush);
        DeleteBrush(ref s_gridLineBrush);
        DeleteBrush(ref s_trailingAreaBrush);
        DeleteBrush(ref s_selectionBrush);
        DeleteBrush(ref s_inactiveSelectionBrush);
        DeleteBrush(ref s_accentBrush);
        DeleteBrush(ref s_progressBrush);
        DeleteBrush(ref s_hoverBrush);
        DeleteBrush(ref s_interactiveBorderBrush);
        DeleteBrush(ref s_dataRowBrush);
        DeleteBrush(ref s_headerBrush);
        DeleteBrush(ref s_pressedBrush);
        DeleteBrush(ref s_focusBrush);
        DeleteObject(ref s_borderPen);
        DeleteObject(ref s_accentPen);
        DeleteObject(ref s_interactiveBorderPen);
        DeleteObject(ref s_checkmarkPen);
        DeleteObject(ref s_disabledCheckmarkPen);
        s_hoveredButtons.Clear();
    }

    public static void ApplyTopLevelWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        int enabled = s_palette.NativeMode == ThemeNativeMode.Dark ? 1 : 0;
        try
        {
            int result = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref enabled,
                sizeof(int));
            if (result != 0)
            {
                NativeMethods.DwmSetWindowAttribute(
                    hwnd,
                    NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1,
                    ref enabled,
                    sizeof(int));
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        ApplyControl(hwnd);
    }

    public static void ApplyControl(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        string className = GetControlClassName(hwnd);
        try
        {
            NativeMethods.AllowDarkModeForWindow(
                hwnd,
                allow: s_palette.NativeMode == ThemeNativeMode.Dark);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        try
        {
            string? themeName = s_palette.NativeMode == ThemeNativeMode.Dark
                ? (className.Equals("Button", StringComparison.OrdinalIgnoreCase) ||
                    className.Equals("ComboBox", StringComparison.OrdinalIgnoreCase)
                        ? "DarkMode_CFD"
                        : "DarkMode_Explorer")
                : null;
            NativeMethods.SetWindowTheme(hwnd, themeName, null);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        try
        {
            if (className.Equals("Button", StringComparison.OrdinalIgnoreCase))
            {
                NativeMethods.SetWindowSubclass(hwnd, s_controlSubclassProc, ButtonSubclassId, 0);
            }
            else if (className.Equals("ComboBox", StringComparison.OrdinalIgnoreCase))
            {
                NativeMethods.SetWindowSubclass(hwnd, s_controlSubclassProc, ComboSubclassId, 0);
                ApplyComboPopup(hwnd);
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        if (className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase))
        {
            NativeMethods.SendMessageW(
                hwnd,
                NativeMethods.EM_SETBKGNDCOLOR,
                IntPtr.Zero,
                new IntPtr(ControlColor));
            RichEditText.SetTextColor(hwnd, TextColor);
        }
        else if (className.Equals(NativeMethods.TOOLTIPS_CLASS, StringComparison.OrdinalIgnoreCase))
        {
            NativeMethods.SendMessageW(
                hwnd,
                NativeMethods.TTM_SETTIPBKCOLOR,
                new IntPtr(TooltipBackgroundColor),
                IntPtr.Zero);
            NativeMethods.SendMessageW(
                hwnd,
                NativeMethods.TTM_SETTIPTEXTCOLOR,
                new IntPtr(TooltipTextColor),
                IntPtr.Zero);
        }
    }

    public static void ApplyComboPopup(IntPtr combo)
    {
        if (combo == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.COMBOBOXINFO info = new()
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.COMBOBOXINFO>()
        };
        if (!NativeMethods.GetComboBoxInfo(combo, ref info) || info.hwndList == IntPtr.Zero)
        {
            return;
        }

        ApplyControl(info.hwndList);
        NativeMethods.RedrawWindow(
            info.hwndList,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_FRAME | NativeMethods.RDW_ALLCHILDREN);
    }

    public static void ApplyChildren(IntPtr parent)
    {
        if (parent == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.EnumChildWindows(
            parent,
            static (hwnd, _) =>
            {
                ApplyControl(hwnd);
                return true;
            },
            IntPtr.Zero);
    }

    public static void ApplyTooltip(IntPtr hwnd)
    {
        ApplyControl(hwnd);
    }

    public static IntPtr EraseBackground(IntPtr hwnd, IntPtr hdc, IntPtr brush)
    {
        if (hwnd == IntPtr.Zero || hdc == IntPtr.Zero ||
            !NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT clientRect))
        {
            return IntPtr.Zero;
        }

        NativeMethods.FillRect(hdc, ref clientRect, brush);
        return new IntPtr(1);
    }

    public static IntPtr HandleControlColor(uint message, IntPtr hdc, IntPtr control, IntPtr parentBrush)
    {
        bool usesControlBackground =
            message == NativeMethods.WM_CTLCOLOREDIT ||
            message == NativeMethods.WM_CTLCOLORLISTBOX ||
            IsEditLikeControl(control);
        int backgroundColor = usesControlBackground ? ControlColor : SurfaceColor;
        IntPtr backgroundBrush = usesControlBackground ? ControlBrush : parentBrush;
        int textColor = control != IntPtr.Zero && !NativeMethods.IsWindowEnabled(control)
            ? DisabledTextColor
            : TextColor;

        NativeMethods.SetTextColor(hdc, textColor);
        NativeMethods.SetBkColor(hdc, backgroundColor);
        NativeMethods.SetBkMode(hdc, usesControlBackground ? NativeMethods.OPAQUE : NativeMethods.TRANSPARENT);
        return backgroundBrush;
    }

    public static void ApplyRichEditBackground(IntPtr hwnd)
    {
        ApplyControl(hwnd);
    }

    public static bool IsKeyboardFocusVisible(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || NativeMethods.GetFocus() != hwnd)
        {
            return false;
        }

        int uiState = NativeMethods.SendMessageW(
            hwnd,
            NativeMethods.WM_QUERYUISTATE,
            IntPtr.Zero,
            IntPtr.Zero).ToInt32();
        return (uiState & NativeMethods.UISF_HIDEFOCUS) == 0;
    }

    public static void ShowKeyboardFocusCues(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        int uiState = NativeMethods.UIS_CLEAR |
            (NativeMethods.UISF_HIDEFOCUS << 16);
        NativeMethods.SendMessageW(
            hwnd,
            NativeMethods.WM_CHANGEUISTATE,
            new IntPtr(uiState),
            IntPtr.Zero);
    }

    private static bool IsEditLikeControl(IntPtr hwnd)
    {
        string className = GetControlClassName(hwnd);
        return className.Equals("Edit", StringComparison.OrdinalIgnoreCase) ||
            className.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase);
    }

    private static IntPtr ControlSubclassProc(
        IntPtr hwnd,
        uint message,
        IntPtr wParam,
        IntPtr lParam,
        nuint subclassId,
        nuint referenceData)
    {
        if (subclassId == ButtonSubclassId)
        {
            switch (message)
            {
                case NativeMethods.WM_ERASEBKGND:
                    return new IntPtr(1);
                case NativeMethods.WM_PAINT:
                    PaintButton(hwnd);
                    return IntPtr.Zero;
                case NativeMethods.WM_PRINTCLIENT:
                    if (wParam != IntPtr.Zero)
                    {
                        PaintButtonContent(hwnd, wParam);
                    }

                    return IntPtr.Zero;
                case NativeMethods.WM_MOUSEMOVE:
                    if (s_hoveredButtons.Add(hwnd))
                    {
                        NativeMethods.TRACKMOUSEEVENT tracking = new()
                        {
                            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.TRACKMOUSEEVENT>(),
                            dwFlags = NativeMethods.TME_LEAVE,
                            hwndTrack = hwnd
                        };
                        NativeMethods.TrackMouseEvent(ref tracking);
                        RedrawControl(hwnd);
                    }
                    break;
                case NativeMethods.WM_MOUSELEAVE:
                    if (s_hoveredButtons.Remove(hwnd))
                    {
                        RedrawControl(hwnd);
                    }
                    return IntPtr.Zero;
                case NativeMethods.WM_LBUTTONDOWN:
                case NativeMethods.WM_LBUTTONUP:
                case NativeMethods.BM_SETSTATE:
                case NativeMethods.BM_SETCHECK:
                case NativeMethods.WM_SETFOCUS:
                case NativeMethods.WM_KILLFOCUS:
                case NativeMethods.WM_UPDATEUISTATE:
                {
                    IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                    RedrawControl(hwnd);
                    return result;
                }
                case NativeMethods.WM_ENABLE:
                case NativeMethods.WM_SHOWWINDOW:
                {
                    if (wParam == IntPtr.Zero)
                    {
                        s_hoveredButtons.Remove(hwnd);
                    }

                    IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                    RedrawControl(hwnd);
                    return result;
                }
                case NativeMethods.WM_KEYDOWN:
                case NativeMethods.WM_KEYUP:
                    if (wParam.ToInt32() == NativeMethods.VK_SPACE)
                    {
                        IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                        RedrawControl(hwnd);
                        return result;
                    }
                    break;
            }
        }
        else if (subclassId == ComboSubclassId)
        {
            if (message == NativeMethods.WM_PAINT)
            {
                IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                PaintComboArrow(hwnd);
                return result;
            }

            if (message == NativeMethods.WM_LBUTTONDOWN)
            {
                IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                ApplyComboPopup(hwnd);
                return result;
            }

            if (message == NativeMethods.WM_SETFOCUS ||
                message == NativeMethods.WM_KILLFOCUS ||
                message == NativeMethods.WM_ENABLE ||
                message == NativeMethods.WM_UPDATEUISTATE)
            {
                IntPtr result = NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
                RedrawControl(hwnd);
                return result;
            }
        }

        if (message == NativeMethods.WM_NCDESTROY)
        {
            s_hoveredButtons.Remove(hwnd);
            NativeMethods.RemoveWindowSubclass(hwnd, s_controlSubclassProc, subclassId);
        }

        return NativeMethods.DefSubclassProc(hwnd, message, wParam, lParam);
    }

    private static void RedrawControl(IntPtr hwnd)
    {
        NativeMethods.RedrawWindow(
            hwnd,
            IntPtr.Zero,
            IntPtr.Zero,
            NativeMethods.RDW_INVALIDATE | NativeMethods.RDW_UPDATENOW);
    }

    private static void PaintButton(IntPtr hwnd)
    {
        IntPtr hdc = NativeMethods.BeginPaint(hwnd, out NativeMethods.PAINTSTRUCT paint);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            PaintButtonContent(hwnd, hdc);
        }
        finally
        {
            NativeMethods.EndPaint(hwnd, ref paint);
        }
    }

    private static void PaintButtonContent(IntPtr hwnd, IntPtr hdc)
    {
        if (!NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT rect))
        {
            return;
        }

        int style = unchecked((int)NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWL_STYLE).ToInt64());
        int buttonType = style & NativeMethods.BS_TYPEMASK;
        bool pushLike = (style & NativeMethods.BS_PUSHLIKE) != 0;
        bool checkedState =
            NativeMethods.SendMessageW(hwnd, NativeMethods.BM_GETCHECK, IntPtr.Zero, IntPtr.Zero).ToInt32() ==
            NativeMethods.BST_CHECKED;
        bool pressed =
            (NativeMethods.SendMessageW(hwnd, NativeMethods.BM_GETSTATE, IntPtr.Zero, IntPtr.Zero).ToInt32() &
                NativeMethods.BST_PUSHED) != 0;
        bool enabled = NativeMethods.IsWindowEnabled(hwnd);
        bool hovered = s_hoveredButtons.Contains(hwnd);
        bool showFocus = enabled && IsKeyboardFocusVisible(hwnd);

        if (!pushLike &&
            (buttonType == NativeMethods.BS_AUTOCHECKBOX ||
                buttonType == NativeMethods.BS_RADIOBUTTON ||
                buttonType == NativeMethods.BS_AUTORADIOBUTTON))
        {
            PaintCheckOrRadio(
                hwnd,
                hdc,
                rect,
                buttonType != NativeMethods.BS_AUTOCHECKBOX,
                checkedState,
                enabled,
                hovered,
                pressed,
                showFocus);
            return;
        }

        IntPtr fillBrush = !enabled
            ? SurfaceBrush
            : pressed || (pushLike && checkedState)
                ? PressedBrush
                : pushLike && hovered
                    ? HeaderBrush
                    : hovered
                        ? HoverBrush
                        : ButtonBrush;
        NativeMethods.FillRect(hdc, ref rect, fillBrush);

        NativeMethods.RECT border = rect;
        IntPtr borderBrush = !pushLike && enabled && (hovered || buttonType == NativeMethods.BS_DEFPUSHBUTTON)
            ? InteractiveBorderBrush
            : BorderBrush;
        NativeMethods.FrameRect(hdc, ref border, borderBrush);

        int textColor = !enabled
            ? DisabledTextColor
            : pushLike && !checkedState && !hovered
                ? MutedTextColor
                : TextColor;
        DrawControlText(
            hwnd,
            hdc,
            rect,
            textColor,
            NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE |
                NativeMethods.DT_NOPREFIX | NativeMethods.DT_END_ELLIPSIS);
        if (showFocus)
        {
            NativeMethods.RECT focusRect = rect;
            focusRect.left += 3;
            focusRect.top += 3;
            focusRect.right -= 3;
            focusRect.bottom -= 3;
            PaintFocusFrame(hdc, focusRect);
        }
    }

    private static void PaintCheckOrRadio(
        IntPtr hwnd,
        IntPtr hdc,
        NativeMethods.RECT rect,
        bool isRadio,
        bool isChecked,
        bool enabled,
        bool hovered,
        bool pressed,
        bool showFocus)
    {
        NativeMethods.FillRect(hdc, ref rect, SurfaceBrush);

        int controlSize = Math.Min(12, Math.Max(10, rect.bottom - rect.top - 4));
        int controlTop = rect.top + Math.Max(0, (rect.bottom - rect.top - controlSize) / 2);
        NativeMethods.RECT markRect = new()
        {
            left = rect.left + 2,
            top = controlTop,
            right = rect.left + 2 + controlSize,
            bottom = controlTop + controlSize
        };

        if (isRadio)
        {
            IntPtr outlinePen = !enabled
                ? BorderPen
                : hovered
                    ? AccentPen
                    : InteractiveBorderPen;
            IntPtr previousPen = NativeMethods.SelectObject(hdc, outlinePen);
            IntPtr previousBrush = NativeMethods.SelectObject(
                hdc,
                enabled && pressed ? PressedBrush : BackgroundBrush);
            NativeMethods.Ellipse(hdc, markRect.left, markRect.top, markRect.right, markRect.bottom);
            if (isChecked)
            {
                NativeMethods.SelectObject(hdc, enabled ? (pressed ? BorderPen : AccentPen) : BorderPen);
                NativeMethods.SelectObject(hdc, enabled ? (pressed ? SelectionBrush : AccentBrush) : BorderBrush);
                const int inset = 4;
                NativeMethods.Ellipse(
                    hdc,
                    markRect.left + inset,
                    markRect.top + inset,
                    markRect.right - inset,
                    markRect.bottom - inset);
            }

            NativeMethods.SelectObject(hdc, previousBrush);
            NativeMethods.SelectObject(hdc, previousPen);
        }
        else
        {
            NativeMethods.FillRect(
                hdc,
                ref markRect,
                enabled && pressed
                    ? PressedBrush
                    : BackgroundBrush);
            NativeMethods.FrameRect(
                hdc,
                ref markRect,
                enabled && hovered
                    ? AccentBrush
                    : enabled
                        ? InteractiveBorderBrush
                        : BorderBrush);
            if (isChecked)
            {
                PaintCheckmark(hdc, markRect, enabled);
            }
        }

        NativeMethods.RECT textRect = rect;
        textRect.left = markRect.right + 6;
        DrawControlText(
            hwnd,
            hdc,
            textRect,
            enabled ? TextColor : DisabledTextColor,
            NativeMethods.DT_LEFT | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE |
                NativeMethods.DT_NOPREFIX | NativeMethods.DT_END_ELLIPSIS);
        if (showFocus)
        {
            PaintTextFocusFrame(hwnd, hdc, textRect);
        }
    }

    private static void PaintCheckmark(IntPtr hdc, NativeMethods.RECT rect, bool enabled)
    {
        int width = rect.right - rect.left;
        int height = rect.bottom - rect.top;
        int x1 = rect.left + ((width * 3 + 7) / 14);
        int x2 = rect.left + ((width * 6 + 7) / 14);
        int x3 = rect.left + ((width * 11 + 7) / 14);
        int y1 = rect.top + (height / 2);
        int y2 = rect.top + ((height * 10 + 7) / 14);
        int y3 = rect.top + ((height * 4 + 7) / 14);

        IntPtr previousPen = NativeMethods.SelectObject(
            hdc,
            enabled ? CheckmarkPen : DisabledCheckmarkPen);
        NativeMethods.MoveToEx(hdc, x1, y1, out _);
        NativeMethods.LineTo(hdc, x2, y2);
        NativeMethods.LineTo(hdc, x3, y3);
        NativeMethods.SelectObject(hdc, previousPen);
    }

    private static void PaintTextFocusFrame(
        IntPtr hwnd,
        IntPtr hdc,
        NativeMethods.RECT textRect)
    {
        string text = GetWindowText(hwnd);
        if (text.Length == 0)
        {
            return;
        }

        int savedDc = NativeMethods.SaveDC(hdc);
        IntPtr font = NativeMethods.SendMessageW(hwnd, NativeMethods.WM_GETFONT, IntPtr.Zero, IntPtr.Zero);
        if (font != IntPtr.Zero)
        {
            NativeMethods.SelectObject(hdc, font);
        }

        try
        {
            if (!NativeMethods.GetTextExtentPoint32W(hdc, text, text.Length, out NativeMethods.SIZE size))
            {
                return;
            }

            int contentHeight = Math.Min(size.cy, Math.Max(0, textRect.bottom - textRect.top));
            int contentTop = textRect.top + Math.Max(0, (textRect.bottom - textRect.top - contentHeight) / 2);
            NativeMethods.RECT focusRect = new()
            {
                left = Math.Max(textRect.left - 2, 0),
                top = Math.Max(textRect.top, contentTop - 2),
                right = Math.Min(textRect.right, textRect.left + size.cx + 2),
                bottom = Math.Min(textRect.bottom, contentTop + contentHeight + 2)
            };
            PaintFocusFrame(hdc, focusRect);
        }
        finally
        {
            if (savedDc != 0)
            {
                NativeMethods.RestoreDC(hdc, savedDc);
            }
        }
    }

    private static void PaintFocusFrame(IntPtr hdc, NativeMethods.RECT rect)
    {
        if (rect.right <= rect.left || rect.bottom <= rect.top)
        {
            return;
        }

        NativeMethods.FrameRect(hdc, ref rect, FocusBrush);
    }

    private static void PaintComboArrow(IntPtr hwnd)
    {
        IntPtr hdc = NativeMethods.GetDC(hwnd);
        if (hdc == IntPtr.Zero)
        {
            return;
        }

        try
        {
            if (!NativeMethods.GetClientRect(hwnd, out NativeMethods.RECT rect))
            {
                return;
            }

            int arrowWidth = Math.Max(18, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVSCROLL));
            NativeMethods.RECT arrowRect = new()
            {
                left = Math.Max(rect.left, rect.right - arrowWidth),
                top = rect.top,
                right = rect.right,
                bottom = rect.bottom
            };
            bool enabled = NativeMethods.IsWindowEnabled(hwnd);
            NativeMethods.FillRect(hdc, ref arrowRect, enabled ? ControlBrush : SurfaceBrush);
            NativeMethods.FrameRect(
                hdc,
                ref arrowRect,
                enabled && IsKeyboardFocusVisible(hwnd) ? FocusBrush : BorderBrush);
            DrawText(
                hwnd,
                hdc,
                "\u25BE",
                arrowRect,
                enabled ? TextColor : DisabledTextColor,
                NativeMethods.DT_CENTER | NativeMethods.DT_VCENTER | NativeMethods.DT_SINGLELINE |
                    NativeMethods.DT_NOPREFIX);
        }
        finally
        {
            NativeMethods.ReleaseDC(hwnd, hdc);
        }
    }

    private static void DrawControlText(
        IntPtr hwnd,
        IntPtr hdc,
        NativeMethods.RECT rect,
        int textColor,
        int format)
    {
        DrawText(hwnd, hdc, GetWindowText(hwnd), rect, textColor, format);
    }

    private static void DrawText(
        IntPtr hwnd,
        IntPtr hdc,
        string text,
        NativeMethods.RECT rect,
        int textColor,
        int format)
    {
        int savedDc = NativeMethods.SaveDC(hdc);
        IntPtr font = NativeMethods.SendMessageW(hwnd, NativeMethods.WM_GETFONT, IntPtr.Zero, IntPtr.Zero);
        if (font != IntPtr.Zero)
        {
            NativeMethods.SelectObject(hdc, font);
        }

        NativeMethods.SetBkMode(hdc, NativeMethods.TRANSPARENT);
        NativeMethods.SetTextColor(hdc, textColor);
        NativeMethods.DrawTextW(hdc, text, text.Length, ref rect, format);
        NativeMethods.RestoreDC(hdc, savedDc);
    }

    private static string GetWindowText(IntPtr hwnd)
    {
        int length = NativeMethods.GetWindowTextLengthW(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        StringBuilder buffer = new(length + 1);
        NativeMethods.GetWindowTextW(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static string GetControlClassName(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return string.Empty;
        }

        char[] className = new char[32];
        int length = NativeMethods.GetClassNameW(hwnd, className, className.Length);
        return length > 0 ? new string(className, 0, length) : string.Empty;
    }

    private static IntPtr GetBrush(ref IntPtr brush, int color)
    {
        if (brush == IntPtr.Zero)
        {
            brush = CreateBrushObject(color);
        }

        return brush;
    }

    private static void DeleteBrush(ref IntPtr brush)
    {
        if (brush == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.DeleteObject(brush);
        brush = IntPtr.Zero;
    }

    private static IntPtr BorderPen => GetPen(ref s_borderPen, BorderColor);
    private static IntPtr AccentPen => GetPen(ref s_accentPen, AccentColor);
    private static IntPtr InteractiveBorderPen => GetPen(ref s_interactiveBorderPen, InteractiveBorderColor);
    private static IntPtr CheckmarkPen => GetPen(ref s_checkmarkPen, TextColor, width: 2);
    private static IntPtr DisabledCheckmarkPen => GetPen(ref s_disabledCheckmarkPen, DisabledTextColor, width: 2);

    private static IntPtr GetPen(ref IntPtr pen, int color, int width = 1)
    {
        if (pen == IntPtr.Zero)
        {
            pen = CreatePenObject(color, width);
        }

        return pen;
    }

    private static IntPtr CreateBrushObject(int color)
    {
        IntPtr brush = NativeMethods.CreateSolidBrush(color);
        if (brush == IntPtr.Zero)
        {
            throw new InvalidOperationException("Could not create theme brush.");
        }

        return brush;
    }

    private static IntPtr CreatePenObject(int color, int width = 1)
    {
        IntPtr pen = NativeMethods.CreatePen(NativeMethods.PS_SOLID, width, color);
        if (pen == IntPtr.Zero)
        {
            throw new InvalidOperationException("Could not create theme pen.");
        }

        return pen;
    }

    private static void DeleteObject(ref IntPtr value)
    {
        if (value == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.DeleteObject(value);
        value = IntPtr.Zero;
    }
}
