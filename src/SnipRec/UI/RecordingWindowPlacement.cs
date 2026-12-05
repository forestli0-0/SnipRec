using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using SnipRec.Native;

namespace SnipRec.UI;

internal static class RecordingWindowPlacement
{
    internal static void Configure(Window window, int extraStyle = 0)
    {
        nint hwnd = new WindowInteropHelper(window).Handle;
        int style = Win32Api.GetWindowLong(hwnd, Win32Api.ExtendedStyleIndex);
        Win32Api.SetWindowLong(hwnd, Win32Api.ExtendedStyleIndex,
            style | Win32Api.WsExToolWindow | Win32Api.WsExNoActivate | extraStyle);
        if (!Win32Api.SetWindowDisplayAffinity(hwnd, Win32Api.WdaExcludeFromCapture))
            Trace.WriteLine($"SnipRec display affinity: {new Win32Exception().Message}");
    }

    internal static void Place(Window window, int x, int y, int width = 0, int height = 0)
    {
        uint flags = 0x0010 /* SWP_NOACTIVATE */;
        if (width == 0 && height == 0) flags |= 0x0001 /* SWP_NOSIZE */;
        if (!Win32Api.SetWindowPos(new WindowInteropHelper(window).Handle, -1, x, y, width, height,
            flags))
            throw new Win32Exception();
    }
}
