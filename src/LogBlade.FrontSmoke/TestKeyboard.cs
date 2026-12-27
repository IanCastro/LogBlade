using System;
using System.Runtime.InteropServices;

internal static partial class Program
{
    private static void WithModifiers(bool control, bool alt, bool shift, Action action)
    {
        using var keyboard = new TestKeyboard();
        keyboard.SetModifiers(control, alt, shift);
        action();
    }

    // Keep one snapshot across a sequence of key changes. Nested scopes restore
    // the state of their caller, including when an assertion fails.
    private sealed class TestKeyboard : IDisposable
    {
        private readonly byte[] _original = new byte[256];
        private readonly byte[] _keys;

        public TestKeyboard(bool clearOtherKeys = false)
        {
            AssertEqual("read thread keyboard state", GetKeyboardState(_original), true);
            _keys = clearOtherKeys ? new byte[256] : (byte[])_original.Clone();
        }

        public void SetModifiers(bool control = false, bool alt = false, bool shift = false)
        {
            _keys[NativeMethods.VK_CONTROL] = control ? (byte)0x80 : (byte)0;
            _keys[NativeMethods.VK_MENU] = alt ? (byte)0x80 : (byte)0;
            _keys[NativeMethods.VK_SHIFT] = shift ? (byte)0x80 : (byte)0;
            AssertEqual($"set keyboard state: Ctrl={control}, Alt={alt}, Shift={shift}", SetKeyboardState(_keys), true);
        }

        public void Dispose() => AssertEqual("restore thread keyboard state", SetKeyboardState(_original), true);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetKeyboardState([Out] byte[] keyState);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetKeyboardState(byte[] keyState);
    }
}
