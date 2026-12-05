using SnipRec.Localization;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SnipRec.Native;

namespace SnipRec.UI;

public partial class RecordingCapsuleWindow : Window
{
    private readonly PhysicalRect _rect;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Stopwatch _clock = new();
    private readonly string? _hotkey;
    private bool _dragged;
    internal event Action? StopRequested, CancelRequested;

    internal RecordingCapsuleWindow(PhysicalRect rect, string? hotkey)
    {
        _rect = rect;
        InitializeComponent();
        _hotkey = hotkey;
        RefreshLanguage();
        _timer.Tick += (_, _) =>
        {
            var elapsed = _clock.Elapsed;
            Status.Text = $"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        };
        SourceInitialized += (_, _) => RecordingWindowPlacement.Configure(this);
        ContentRendered += (_, _) => Dock();
        SizeChanged += (_, _) => { if (IsVisible) Dock(); };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => { if (IsVisible) Dock(); });
        Closed += (_, _) => _timer.Stop();
    }

    internal void RefreshLanguage()
    {
        StopButton.Content = L10n.WithKey(L10n.Stop, _hotkey);
        CancelButton.ToolTip = L10n.Cancel;
        if (!StopButton.IsEnabled) Status.Text = L10n.Encoding;
    }

    internal void StartTimer()
    {
        _clock.Start();
        _timer.Start();
    }

    internal void ShowEncoding()
    {
        _timer.Stop();
        Status.Text = L10n.Encoding;
        StopButton.IsEnabled = CancelButton.IsEnabled = false;
    }

    private void Dock()
    {
        if (_dragged || ActualWidth <= 0 || ActualHeight <= 0) return;
        var monitor = Win32Api.MonitorFromPoint(new(_rect.Right - 1, _rect.Bottom - 1),
            Win32Api.MonitorDefaultToNearest);
        var info = new Win32Api.MonitorInfo();
        if (!Win32Api.GetMonitorInfo(monitor, ref info)) return;
        var area = info.WorkArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        int x = Math.Clamp(_rect.Right - width, area.Left, Math.Max(area.Left, area.Right - width));
        int y = _rect.Bottom + 6;
        if (y + height > area.Bottom) y = _rect.Y - height - 6;
        // A full-monitor selection has no exterior work area. Keep excluded controls reachable.
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
        RecordingWindowPlacement.Place(this, x, y);
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        _dragged = true;
        DragMove();
    }

    private void StopClick(object sender, RoutedEventArgs e) => StopRequested?.Invoke();
    private void CancelClick(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();
}
