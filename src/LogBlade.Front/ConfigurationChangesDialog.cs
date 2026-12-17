using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal static class ConfigurationChangesDialog
{
    private const int DS_SETFONT = 0x0040;
    private const int DS_MODALFRAME = 0x0080;
    private const int DS_CENTER = 0x0800;
    private const int SS_NOPREFIX = 0x0080;
    private const ushort ButtonClass = 0x0080;
    private const ushort StaticClass = 0x0082;
    private static readonly NativeMethods.WindowProc s_dialogProc = DialogProc;

    internal static int Show(IntPtr owner, string message)
    {
        int result = NativeMethods.DialogBoxIndirectParamW(NativeMethods.GetModuleHandleW(null),
            BuildTemplate(message), owner, s_dialogProc, IntPtr.Zero).ToInt32();
        if (result is not (0 or -1))
        {
            return result;
        }

        int error = Marshal.GetLastPInvokeError();
        AppLog.Instance.Error("configuration.prompt_failed", "kept_open", new LogField("error", error.ToString()));
        NativeMethods.MessageBoxW(NativeMethods.IsWindow(owner) ? owner : IntPtr.Zero,
            "The unsaved changes dialog could not open. No choice was applied.",
            Program.AppTitle, NativeMethods.MB_OK | NativeMethods.MB_ICONERROR);
        return NativeMethods.IDCANCEL;
    }

    private static byte[] BuildTemplate(string message)
    {
        const short Width = 276;
        const short Margin = 10;
        const short ButtonWidth = 54;
        const short ButtonHeight = 16;
        const short Gap = 6;
        const short MessageHeight = 22;
        const short ButtonTop = Margin + MessageHeight + Gap;
        const short CancelLeft = Width - Margin - ButtonWidth;
        const short DiscardLeft = CancelLeft - Gap - ButtonWidth;
        const short SaveLeft = DiscardLeft - Gap - ButtonWidth;

        // Standard DLGTEMPLATE: dialog units, zero-terminated UTF-16 strings and DWORD-aligned items.
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(NativeMethods.WS_POPUP | NativeMethods.WS_CAPTION | NativeMethods.WS_SYSMENU |
            NativeMethods.WS_CLIPCHILDREN | DS_MODALFRAME | DS_SETFONT | DS_CENTER);
        writer.Write(0); // Extended style
        writer.Write((ushort)4);
        WriteBounds(0, 0, Width, ButtonTop + ButtonHeight + Margin);
        writer.Write((ushort)0); // No menu
        writer.Write((ushort)0); // Default dialog class
        WriteText(Program.AppTitle);
        writer.Write((ushort)9);
        WriteText("Segoe UI");

        WriteControl(SS_NOPREFIX, StaticClass, ushort.MaxValue, message, Margin, Margin, Width - 2 * Margin, MessageHeight);
        const int Button = NativeMethods.WS_TABSTOP | NativeMethods.BS_PUSHBUTTON;
        WriteControl(Button, ButtonClass, NativeMethods.IDYES, "Save", SaveLeft, ButtonTop, ButtonWidth, ButtonHeight);
        WriteControl(Button, ButtonClass, NativeMethods.IDNO, "Discard", DiscardLeft, ButtonTop, ButtonWidth, ButtonHeight);
        WriteControl(Button | NativeMethods.BS_DEFPUSHBUTTON, ButtonClass, NativeMethods.IDCANCEL, "Cancel",
            CancelLeft, ButtonTop, ButtonWidth, ButtonHeight);
        return buffer.ToArray();

        void WriteControl(int style, ushort windowClass, ushort id, string text, short x, short y, short width, short height)
        {
            while ((buffer.Position & 3) != 0)
            {
                writer.Write((byte)0);
            }

            writer.Write(NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | style);
            writer.Write(0);
            WriteBounds(x, y, width, height);
            writer.Write(id);
            writer.Write(ushort.MaxValue);
            writer.Write(windowClass);
            WriteText(text);
            writer.Write((ushort)0); // No creation data
        }

        void WriteBounds(short x, short y, short width, short height)
        {
            writer.Write(x);
            writer.Write(y);
            writer.Write(width);
            writer.Write(height);
        }

        void WriteText(string text)
        {
            writer.Write(Encoding.Unicode.GetBytes(text));
            writer.Write((ushort)0);
        }
    }

    private static IntPtr DialogProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case NativeMethods.WM_INITDIALOG:
                // Closing the main window must not prompt the underlying editor a second time.
                AuxiliaryWindowRegistry.RegisterConfigurationWindow(hwnd, static () => false);
                AppTheme.ApplyTopLevelWindow(hwnd);
                AppTheme.ApplyChildren(hwnd);
                NativeMethods.SetFocus(NativeMethods.GetDlgItem(hwnd, NativeMethods.IDCANCEL));
                return IntPtr.Zero;
            case NativeMethods.WM_SHOWWINDOW when wParam != IntPtr.Zero:
                AppTheme.ShowKeyboardFocusCues(hwnd);
                break;
            case NativeMethods.WM_CTLCOLORDLG:
            case NativeMethods.WM_CTLCOLORSTATIC:
            case NativeMethods.WM_CTLCOLORBTN:
                return AppTheme.HandleControlColor(message, wParam, lParam, AppTheme.SurfaceBrush);
            case NativeMethods.WM_ERASEBKGND:
                return AppTheme.EraseBackground(hwnd, wParam, AppTheme.SurfaceBrush);
            case NativeMethods.WM_COMMAND:
                int id = NativeMethods.LowWord(wParam);
                if (id is NativeMethods.IDYES or NativeMethods.IDNO or NativeMethods.IDCANCEL)
                {
                    NativeMethods.EndDialog(hwnd, new IntPtr(id));
                    return new IntPtr(1);
                }

                break;
            case NativeMethods.WM_CLOSE:
                NativeMethods.EndDialog(hwnd, new IntPtr(NativeMethods.IDCANCEL));
                return new IntPtr(1);
            case NativeMethods.WM_DESTROY:
                AuxiliaryWindowRegistry.Unregister(hwnd);
                break;
        }

        return IntPtr.Zero;
    }
}
