using System.Runtime.InteropServices;

namespace SnipRec.Native;

internal static class Win32Api
{
    internal const int WmHotkey = 0x0312;
    internal const int WmNcCalcSize = 0x0083, WmEraseBackground = 0x0014;
    internal const uint ModAlt = 1, ModControl = 2, ModShift = 4, ModNoRepeat = 0x4000;
    internal const int ExtendedStyleIndex = -20;
    internal const int WsExTransparent = 0x20, WsExToolWindow = 0x80,
        WsExLayered = 0x80000, WsExNoActivate = 0x08000000;
    internal const uint WdaExcludeFromCapture = 0x11;
    internal const uint MonitorDefaultToNearest = 2;
    internal static readonly nint HwndBroadcast = 0xffff;
    internal static readonly nint HwndTopmost = -1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    internal static extern int RegisterWindowMessageW(string name);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    internal static extern bool PostMessageW(nint hwnd, int message, nint wParam, nint lParam);

    internal enum ScreenMetric
    {
        VirtualLeft = 76, VirtualTop, VirtualWidth, VirtualHeight, MonitorCount
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        internal int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MonitorInfo
    {
        internal uint Size;
        internal Rect Monitor, WorkArea;
        internal uint Flags;

        public MonitorInfo() => Size = (uint)Marshal.SizeOf<MonitorInfo>();
    }

    internal delegate bool EnumWindowsProc(nint window, nint parameter);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    [DllImport("dwmapi.dll")]
    internal static extern int DwmExtendFrameIntoClientArea(nint hwnd, in Margins margins);

    internal delegate bool MonitorEnumProc(nint monitor, nint dc, in Rect rect, nint parameter);

    [DllImport("user32.dll")]
    internal static extern bool EnumDisplayMonitors(nint dc, nint clip, MonitorEnumProc callback, nint parameter);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    internal static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    internal static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    // Extended styles are 32-bit LONG values on both x86 and x64.
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    internal static extern int GetWindowLong(nint window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    internal static extern int SetWindowLong(nint window, int index, int value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out Rect value, uint size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, uint attribute, out uint value, uint size);

    internal static bool TryGetExtendedFrameBounds(nint window, out Rect bounds) =>
        DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out bounds,
            (uint)Marshal.SizeOf<Rect>()) >= 0;

    internal static bool TryGetCloaked(nint window, out bool cloaked)
    {
        int result = DwmGetWindowAttribute(window, 14 /* DWMWA_CLOAKED */, out uint flags, sizeof(uint));
        cloaked = flags != 0;
        return result >= 0;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetWindowDisplayAffinity(nint window, uint affinity);

    [DllImport("user32.dll")]
    internal static extern int GetSystemMetrics(ScreenMetric index);

    [DllImport("user32.dll")]
    internal static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll")]
    internal static extern nint MonitorFromPoint(System.Drawing.Point point, uint flags);

    [DllImport("user32.dll")]
    internal static extern bool GetWindowRect(nint window, out Rect rect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetClassName(nint window, System.Text.StringBuilder name, int length);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y,
        int width, int height, uint flags);

    [DllImport("user32.dll")]
    internal static extern nint MonitorFromRect(in Rect rect, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    internal static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

}
