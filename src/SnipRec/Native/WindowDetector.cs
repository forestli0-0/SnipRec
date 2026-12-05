using System.Text;
using static SnipRec.Native.Win32Api;

namespace SnipRec.Native;

internal sealed class WindowDetector
{
    private readonly List<PhysicalRect> _windows = [];
    private readonly List<PhysicalRect> _monitors = [];
    public PhysicalRect Desktop { get; } = new(GetSystemMetrics(ScreenMetric.VirtualLeft),
        GetSystemMetrics(ScreenMetric.VirtualTop), GetSystemMetrics(ScreenMetric.VirtualWidth),
        GetSystemMetrics(ScreenMetric.VirtualHeight));

    public WindowDetector()
    {
        EnumDisplayMonitors(0, 0, (nint _, nint _, in Rect rect, nint _) =>
        {
            _monitors.Add(FromNative(rect));
            return true;
        }, 0);
        var name = new StringBuilder(256);
        // An unavailable or empty window list still permits manual selection.
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == Environment.ProcessId || !IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                (GetWindowLong(hwnd, ExtendedStyleIndex) & WsExToolWindow) != 0 ||
                (TryGetCloaked(hwnd, out bool cloaked) && cloaked))
                return true;

            if (GetClassName(hwnd, name, name.Capacity) > 0 &&
                name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW")
                return true;

            if (TryGetExtendedFrameBounds(hwnd, out var frame) || GetWindowRect(hwnd, out frame))
            {
                var rect = FromNative(frame).ClampTo(Desktop);
                if (!rect.IsEmpty) _windows.Add(rect);
            }
            return true;
        }, 0);
    }

    public PhysicalRect? HitTest(int physicalX, int physicalY)
    {
        foreach (var rect in _windows)
            if (rect.Contains(physicalX, physicalY)) return rect;
        return null;
    }

    public PhysicalRect GetMonitorRectAt(int physicalX, int physicalY)
    {
        var nearest = Desktop;
        double bestDistance = double.PositiveInfinity;
        foreach (var monitor in _monitors)
        {
            if (monitor.Contains(physicalX, physicalY)) return monitor;
            // Points in gaps between staggered displays still use the nearest monitor.
            double dx = (double)physicalX - Math.Clamp(physicalX, monitor.X, monitor.Right - 1);
            double dy = (double)physicalY - Math.Clamp(physicalY, monitor.Y, monitor.Bottom - 1);
            double distance = dx * dx + dy * dy;
            if (distance < bestDistance)
            {
                nearest = monitor;
                bestDistance = distance;
            }
        }
        return nearest;
    }

    private static PhysicalRect FromNative(Rect r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
}
