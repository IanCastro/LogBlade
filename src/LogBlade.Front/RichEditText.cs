using System;
using System.Runtime.InteropServices;

internal static class RichEditText
{
    public const string ClassName = "RICHEDIT50W";

    private static IntPtr s_module;

    public static void EnsureAvailable()
    {
        if (s_module != IntPtr.Zero)
        {
            return;
        }

        s_module = NativeMethods.LoadLibraryW("Msftedit.dll");
        if (s_module == IntPtr.Zero)
        {
            throw new InvalidOperationException("LoadLibraryW failed for Msftedit.dll.");
        }
    }

    /// <summary>Changes the color of all the text and keeps the selection and the scroll position.</summary>
    public static void SetTextColor(IntPtr hwnd, int color)
    {
        NativeMethods.CHARFORMATW format = new()
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.CHARFORMATW>(),
            dwMask = NativeMethods.CFM_COLOR,
            crTextColor = color,
            szFaceName = string.Empty
        };
        NativeMethods.SendMessageW(hwnd, NativeMethods.EM_SETCHARFORMAT, new IntPtr(NativeMethods.SCF_ALL), ref format);
    }

    /// <summary>
    /// Shows a text from its first line. The control reads it in small pieces, because a long text
    /// with accents or other scripts takes many seconds when it is set at once.
    /// </summary>
    public static void SetText(IntPtr hwnd, string text)
    {
        NativeMethods.SetWindowTextW(hwnd, string.Empty);
        if (text.Length == 0)
        {
            return;
        }

        char[] characters = text.ToCharArray();
        int position = 0;
        NativeMethods.EDITSTREAM stream = new() { pfnCallback = Read };
        NativeMethods.SendMessageW(
            hwnd,
            NativeMethods.EM_STREAMIN,
            new IntPtr(NativeMethods.SF_TEXT | NativeMethods.SF_UNICODE),
            ref stream);

        uint Read(IntPtr cookie, IntPtr buffer, int size, out int read)
        {
            int count = Math.Min(size / sizeof(char), characters.Length - position);
            Marshal.Copy(characters, position, buffer, count);
            position += count;
            read = count * sizeof(char);
            return 0;
        }
    }
}
