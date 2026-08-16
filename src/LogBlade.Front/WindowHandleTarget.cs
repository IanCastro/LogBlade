using System;
using System.Runtime.InteropServices;

internal static class WindowHandleTarget
{
    public static T? Get<T>(IntPtr pointer)
        where T : class
    {
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        return GCHandle.FromIntPtr(pointer).Target as T;
    }
}
