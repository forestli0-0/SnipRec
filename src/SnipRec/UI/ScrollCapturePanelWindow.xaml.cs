using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipRec.Capture;
using SnipRec.Localization;
using SnipRec.Native;
using Forms = System.Windows.Forms;

namespace SnipRec.UI;

public partial class ScrollCapturePanelWindow : Window
{
    // INPUT's union is sized/aligned by MOUSEINPUT on Win32 and Win64.
    [StructLayout(LayoutKind.Sequential)]
    private struct WheelInput
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y, Data;
        public uint Flags, Time;
        public nuint Extra;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, in WheelInput input, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    private enum Notice { Manual, Auto, Bottom, Limit, Mismatch, InputFailed }
    private readonly PhysicalRect _rect;
    private readonly ScrollStitcher _stitcher;
    private RegionGrabber? _grabber;
    private readonly DispatcherTimer _capture = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _wheel = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private readonly List<int> _keys = [];
    private HwndSource? _source;
    private bool _dragged;
    private int _unchanged;
    private Notice _notice;
    private readonly int _previewHeight;
    internal BitmapSource? Result { get; private set; }
    internal ScreenshotAction Action { get; private set; }
    internal event Action<Exception>? Failed;

    internal ScrollCapturePanelWindow(PhysicalRect rect)
    {
        InitializeComponent();
        _rect = rect;
        _stitcher = new(rect.Width, rect.Height);
        _previewHeight = Math.Clamp((int)SystemParameters.WorkArea.Height - 200, 60, 420);
        _capture.Tick += (_, _) => Capture();
        _wheel.Tick += (_, _) => SendWheel();
        SourceInitialized += (_, _) => Configure();
        SizeChanged += (_, _) => Dock();
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(Dock);
        Loaded += (_, _) =>
        {
            DwmFlush();
            Capture();
            if (IsVisible && !_stitcher.AtLimit) _capture.Start();
        };
        Closed += (_, _) =>
        {
            _capture.Stop();
            _wheel.Stop();
            _grabber?.Dispose();
            if (_source is null) return;
            foreach (int id in _keys) Win32Api.UnregisterHotKey(_source.Handle, id);
            _source.RemoveHook(OnMessage);
        };
        RefreshLanguage();
    }

    private void Configure()
    {
        RecordingWindowPlacement.Configure(this);
        _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _source.AddHook(OnMessage);
        Register(1, 0, Forms.Keys.T);
        Register(2, Win32Api.ModControl, Forms.Keys.S);
        Register(3, 0, Forms.Keys.Enter);
        Register(4, 0, Forms.Keys.Escape);
    }

    private void Register(int id, uint modifiers, Forms.Keys key)
    {
        if (Win32Api.RegisterHotKey(_source!.Handle, id, modifiers | Win32Api.ModNoRepeat, (uint)key))
            _keys.Add(id);
        else Trace.WriteLine($"SnipRec scroll shortcut {key} unavailable: {Marshal.GetLastWin32Error()}");
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != Win32Api.WmHotkey) return 0;
        handled = true;
        switch ((int)wParam)
        {
            case 1: Finish(ScreenshotAction.Pin); break;
            case 2: Finish(ScreenshotAction.Save); break;
            case 3: Finish(ScreenshotAction.Copy); break;
            case 4: Close(); break;
        }
        return 0;
    }

    private void Capture()
    {
        try
        {
            if (_wheel.IsEnabled && !CursorInside()) Pause(Notice.Manual);
            _grabber ??= new(_rect);
            var result = _stitcher.AddFrame(_grabber.Grab());
            if (result is StitchResult.NoMatch)
            {
                Pause(Notice.Mismatch);
                return;
            }
            if (result == StitchResult.Unchanged)
            {
                if (_wheel.IsEnabled && ++_unchanged >= 5) Pause(Notice.Bottom);
                return;
            }
            _unchanged = 0;
            if (_stitcher.AtLimit)
            {
                _capture.Stop();
                Pause(Notice.Limit);
            }
            else _notice = _wheel.IsEnabled ? Notice.Auto : Notice.Manual;
            Dimensions.Text = $"{_rect.Width} × {_stitcher.Height} px";
            Preview.Source = _stitcher.BuildPreviewBitmap(180, _previewHeight);
            RefreshLanguage();
        }
        catch (Exception ex) { Failed?.Invoke(ex); Close(); }
    }

    internal void RefreshLanguage()
    {
        Title = L10n.Scroll;
        AutoButton.Content = _wheel.IsEnabled ? L10n.PauseScroll : L10n.AutoScroll;
        AutoButton.IsEnabled = !_stitcher.AtLimit;
        PinButton.Content = L10n.WithKey(L10n.Pin, _keys.Contains(1) ? "T" : null);
        SaveButton.Content = L10n.WithKey(L10n.Save, _keys.Contains(2) ? "Ctrl+S" : null);
        CopyButton.Content = L10n.WithKey(L10n.Copy, _keys.Contains(3) ? "Enter" : null);
        CancelButton.Content = L10n.WithKey(L10n.Cancel, _keys.Contains(4) ? "Esc" : null);
        Status.Text = _notice switch
        {
            Notice.Auto => L10n.Scrolling, Notice.Bottom => L10n.ScrollBottom,
            Notice.Limit => L10n.ScrollLimit, Notice.Mismatch => L10n.ScrollMismatch,
            Notice.InputFailed => L10n.ScrollInputFailed, _ => L10n.ScrollHint
        };
    }

    private void ToggleAuto(object sender, RoutedEventArgs e)
    {
        if (_wheel.IsEnabled) { Pause(Notice.Manual); return; }
        Forms.Cursor.Position = new(_rect.X + _rect.Width / 2, _rect.Y + _rect.Height / 2);
        _unchanged = 0;
        _notice = Notice.Auto;
        _wheel.Start();
        RefreshLanguage();
        SendWheel();
    }

    private bool CursorInside()
    {
        var p = Forms.Cursor.Position;
        return _rect.Contains(p.X, p.Y);
    }

    private void SendWheel()
    {
        if (!CursorInside()) { Pause(Notice.Manual); return; }
        var input = new WheelInput { Mouse = new MouseInput { Data = -360, Flags = 0x800 } };
        if (SendInput(1, in input, Marshal.SizeOf<WheelInput>()) != 1) Pause(Notice.InputFailed);
    }

    private void Pause(Notice notice)
    {
        _wheel.Stop();
        _notice = notice;
        RefreshLanguage();
    }

    private void Dock()
    {
        if (!IsVisible || _dragged || ActualWidth <= 0 || ActualHeight <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var areas = Forms.Screen.AllScreens.Select(s => s.WorkingArea).ToArray();
        var nearest = Forms.Screen.FromPoint(new(_rect.Right - 1, _rect.Y)).WorkingArea;
        foreach (int x in new[] { _rect.Right + 6, _rect.X - w - 6 })
        foreach (var area in areas)
        {
            if (x < area.Left || x + w > area.Right || _rect.Bottom <= area.Top || _rect.Y >= area.Bottom) continue;
            RecordingWindowPlacement.Place(this, x, Math.Clamp(_rect.Y, area.Top, Math.Max(area.Top, area.Bottom - h)));
            return;
        }
        int fallbackX = Math.Clamp(_rect.Right - w, nearest.Left, Math.Max(nearest.Left, nearest.Right - w));
        int fallbackY = _rect.Bottom + h + 6 <= nearest.Bottom ? _rect.Bottom + 6 : _rect.Y - h - 6;
        RecordingWindowPlacement.Place(this, fallbackX, Math.Clamp(fallbackY, nearest.Top, Math.Max(nearest.Top, nearest.Bottom - h)));
    }

    private void BeginDrag(object sender, MouseButtonEventArgs e)
    {
        _dragged = true;
        DragMove();
    }

    private void Finish(ScreenshotAction action)
    {
        _wheel.Stop();
        if (!_stitcher.AtLimit) Capture();
        if (!IsVisible) return;
        try { Result = _stitcher.BuildFinalBitmap(); Action = action; }
        catch (Exception ex) { Failed?.Invoke(ex); }
        Close();
    }

    private void PinClick(object sender, RoutedEventArgs e) => Finish(ScreenshotAction.Pin);
    private void SaveClick(object sender, RoutedEventArgs e) => Finish(ScreenshotAction.Save);
    private void CopyClick(object sender, RoutedEventArgs e) => Finish(ScreenshotAction.Copy);
    private void CancelClick(object sender, RoutedEventArgs e) => Close();
}
