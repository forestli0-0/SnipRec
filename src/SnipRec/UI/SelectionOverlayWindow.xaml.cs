using SnipRec.Localization;
using System.ComponentModel;
using System.Windows.Media.Imaging;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using SnipRec.Config;
using SnipRec.Native;
using PixelPoint = System.Drawing.Point;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Cursors = System.Windows.Input.Cursors;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Brushes = System.Windows.Media.Brushes;

namespace SnipRec.UI;

internal enum OverlayMode { Record, Screenshot }
internal enum ScreenshotAction { Copy, Save, Pin, Scroll }
internal sealed record SelectionResult(PhysicalRect CaptureRect, AppSettings UpdatedSettings,
    ScreenshotAction? Action = null, BitmapSource? Image = null);

public partial class SelectionOverlayWindow : Window
{
    private enum Gesture { None, Pending, Draw, Move, Resize, Annotate }
    // Each component identifies the near edge (-1), midpoint (0), or far edge (+1).
    private static readonly (int X, int Y)[] Anchors =
        [(-1,-1), (0,-1), (1,-1), (1,0), (1,1), (0,1), (-1,1), (-1,0)];
    private const double HandleSize = 7;
    private WindowDetector _detector = new();
    private PhysicalRect Desktop => _detector.Desktop;
    private AppSettings _settings;
    private PhysicalRect _rect, _initial;
    private PixelPoint _press;
    private bool _locked, _wasLocked;
    private Gesture _gesture;
    private (int X, int Y) _edge;
    internal SelectionResult? Result { get; private set; }

    internal event EventHandler? SessionCompleted;
    private Matrix _fromDevice = Matrix.Identity, _toDevice = Matrix.Identity;
    private Size _toolbarSize;
    private (int Width, int Height) _displayedDimensions;
    private bool _dirty;
    private Point _pending;

    internal SelectionOverlayWindow(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        InitializeScreenshot();
        foreach (var anchor in Anchors)
            Handles.Children.Add(new Border { Width = HandleSize, Height = HandleSize,
                Background = Brushes.White, BorderBrush = Outline.BorderBrush,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(1) });
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(hwnd);
            source.AddHook(FrameHook);
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            var margins = new Win32Api.Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(
                Win32Api.DwmExtendFrameIntoClientArea(hwnd, margins));
            CacheDpi(source.CompositionTarget);
            PositionWindow();
        };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() =>
        {
            CacheDpi(PresentationSource.FromVisual(this)?.CompositionTarget);
            if (IsVisible) { PositionWindow(); RenderSelection(); }
        });
        Surface.SizeChanged += (_, _) => RenderSelection();
        Toolbar.SizeChanged += (_, e) => { _toolbarSize = e.NewSize; if (_locked) RenderSelection(); };
        Badge.SizeChanged += (_, _) => { if (!_rect.IsEmpty) PositionBadge(DipRect(_rect)); };
        new WindowInteropHelper(this).EnsureHandle();
        RefreshLanguage();
    }

    private static nint FrameHook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == Win32Api.WmNcCalcSize && wParam != 0)
            handled = true;
        if (message == Win32Api.WmEraseBackground)
        {
            handled = true;
            return 1;
        }
        return 0;
    }

    internal void RefreshDesktop()
    {
        _detector = new WindowDetector();
        PositionWindow();
        CacheDpi(PresentationSource.FromVisual(this)?.CompositionTarget);
    }

    internal void BeginSession(AppSettings settings, OverlayMode mode)
    {
        Result = null;
        _settings = settings;
        _gesture = Gesture.None;
        _rect = default;
        _dirty = _locked = false;
        InputLayer.Cursor = Cursors.Cross;
        RefreshDesktop();
        ConfigureMode(mode);
        UpdateToolbar();
        Show();
        PositionWindow();
        CacheDpi(PresentationSource.FromVisual(this)?.CompositionTarget);
        Activate();
        Focus();
        _pending = Mouse.GetPosition(Surface);
        Hover(Pixel(_pending));
        _dirty = true;
        CompositionTarget.Rendering += RenderPending;
        Dispatcher.InvokeAsync(VerifyPlacementAfterShow, System.Windows.Threading.DispatcherPriority.Render);
    }

    private void VerifyPlacementAfterShow()
    {
        if (!IsVisible) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        bool moved = !Win32Api.GetWindowRect(hwnd, out var actual) ||
            actual.Left != Desktop.X || actual.Top != Desktop.Y ||
            actual.Right - actual.Left != Desktop.Width || actual.Bottom - actual.Top != Desktop.Height;
        if (moved) PositionWindow();
        var prevFrom = _fromDevice;
        CacheDpi(PresentationSource.FromVisual(this)?.CompositionTarget);
        if (moved || prevFrom != _fromDevice)
        {
            _pending = Mouse.GetPosition(Surface);
            if (!_locked) Hover(Pixel(_pending));
            RenderSelection();
        }
    }

    internal void EndSession()
    {
        if (!IsVisible) return;
        _gesture = Gesture.None;
        InputLayer.ReleaseMouseCapture();
        CompositionTarget.Rendering -= RenderPending;
        Hide();
        ReleaseScreenshot();
        SessionCompleted?.Invoke(this, EventArgs.Empty);
        Result = null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (IsVisible && !Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            Dispatcher.InvokeAsync(EndSession);
        }
        base.OnClosing(e);
    }

    private void CacheDpi(CompositionTarget? target)
    {
        if (target == null) return;
        _fromDevice = target.TransformFromDevice;
        _toDevice = target.TransformToDevice;
        var thickness = new Thickness(2 * _fromDevice.M11, 2 * _fromDevice.M22,
            2 * _fromDevice.M11, 2 * _fromDevice.M22);
        if (Outline.BorderThickness != thickness) Outline.BorderThickness = thickness;
    }

    private void PositionWindow()
    {
        if (!Win32Api.SetWindowPos(new WindowInteropHelper(this).Handle, Win32Api.HwndTopmost, Desktop.X, Desktop.Y,
            Desktop.Width, Desktop.Height, 0x0030 /* SWP_NOACTIVATE | SWP_FRAMECHANGED */))
            throw new Win32Exception();
    }

    private PixelPoint Pixel(Point dip)
    {
        var offset = _toDevice.Transform(dip);
        return new(Desktop.X + (int)Math.Round(offset.X), Desktop.Y + (int)Math.Round(offset.Y));
    }

    private Point Dip(int x, int y) => _fromDevice.Transform(new Point(x - Desktop.X, y - Desktop.Y));
    private Rect DipRect(PhysicalRect r) => new(Dip(r.X, r.Y), Dip(r.Right, r.Bottom));

    private static Point Anchor(Rect r, (int X, int Y) a) =>
        new(r.Left + (a.X + 1) * r.Width / 2, r.Top + (a.Y + 1) * r.Height / 2);

    private static void Place(UIElement element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }

    private void RenderSelection()
    {
        var visible = !_rect.IsEmpty;
        var locked = visible && _locked;
        Outline.Visibility = Badge.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        Toolbar.Visibility = Handles.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        var r = visible ? DipRect(_rect) : new Rect(0, 0, 0, 0);
        if (_mode == OverlayMode.Screenshot) PositionInk(r);
        double w = Surface.ActualWidth, h = Surface.ActualHeight;
        SetMask(MaskTop, 0, 0, w, r.Top);
        SetMask(MaskBottom, 0, r.Bottom, w, h - r.Bottom);
        SetMask(MaskLeft, 0, r.Top, r.Left, r.Height);
        SetMask(MaskRight, r.Right, r.Top, w - r.Right, r.Height);
        if (!visible) return;
        Place(Outline, r.Left, r.Top);
        Outline.Width = r.Width;
        Outline.Height = r.Height;
        if (_displayedDimensions != (_rect.Width, _rect.Height))
        {
            Dimensions.Text = $"{_rect.Width} × {_rect.Height}";
            _displayedDimensions = (_rect.Width, _rect.Height);
        }
        PositionBadge(r);
        if (!locked) return;
        for (int i = 0; i < Anchors.Length; i++)
        {
            var p = Anchor(r, Anchors[i]);
            Place(Handles.Children[i], p.X - HandleSize / 2, p.Y - HandleSize / 2);
        }
        // Keep the controls reachable even on staggered monitor layouts with desktop gaps.
        var monitor = DipRect(_detector.GetMonitorRectAt(_rect.Right - 1, _rect.Bottom - 1));
        var size = _toolbarSize;
        double top = r.Bottom + 7;
        if (top + size.Height > monitor.Bottom) top = r.Top - size.Height - 7;
        Place(Toolbar, Math.Clamp(r.Right - size.Width, monitor.Left, Math.Max(monitor.Left, monitor.Right - size.Width)),
            Math.Clamp(top, monitor.Top, Math.Max(monitor.Top, monitor.Bottom - size.Height)));
    }

    private static void SetMask(FrameworkElement mask, double x, double y, double w, double h)
    {
        Place(mask, x, y);
        mask.Width = Math.Max(0, w);
        mask.Height = Math.Max(0, h);
    }

    private void PositionBadge(Rect r) =>
        Place(Badge, Math.Clamp(r.Left, 0, Math.Max(0, Surface.ActualWidth - Badge.ActualWidth)),
            Math.Max(0, r.Top - Badge.ActualHeight - 5));

    private (int X, int Y) HandleAt(Point p)
    {
        if (!_locked) return default;
        var rect = DipRect(_rect);
        double best = double.PositiveInfinity;
        (int, int) result = default;
        foreach (var a in Anchors)
        {
            var delta = Anchor(rect, a) - p;
            if (Math.Abs(delta.X) <= 5 && Math.Abs(delta.Y) <= 5 && delta.LengthSquared < best)
            {
                best = delta.LengthSquared;
                result = a;
            }
        }
        return result;
    }

    private void Hover(PixelPoint p)
    {
        var rect = _detector.HitTest(p.X, p.Y) ?? default;
        if (rect == _rect) return;
        _rect = rect;
        RenderSelection();
    }

    private void PointerDown(object sender, MouseButtonEventArgs e)
    {
        var dip = e.GetPosition(Surface);
        _dirty = false;
        _press = Pixel(dip);
        _edge = HandleAt(dip);
        bool inside = _locked && _rect.Contains(_press.X, _press.Y);
        if (inside && _tool != AnnotationTool.None)
        {
            _annotations.Begin(_tool, new Point(_press.X, _press.Y), _rect, _color, _strokeWidth, _snapshot);
            _gesture = Gesture.Annotate;
            InputLayer.CaptureMouse();
            e.Handled = true;
            return;
        }
        if (inside && e.ClickCount == 2) { Confirm(); return; }
        if (!_locked) Hover(_press);
        _wasLocked = _locked;
        _initial = _rect;
        _gesture = _edge != default ? Gesture.Resize : inside ? Gesture.Move : Gesture.Pending;
        InputLayer.CaptureMouse();
        e.Handled = true;
    }

    private void PointerMove(object sender, MouseEventArgs e)
    {
        _pending = e.GetPosition(Surface);
        _dirty = true;
    }

    private void RenderPending(object? sender, EventArgs e)
    {
        if (!_dirty) return;
        _dirty = false;
        var dip = _pending;
        var p = Pixel(dip);
        if (_mode == OverlayMode.Screenshot) UpdateLoupe(p);
        if (_gesture != Gesture.None) { Drag(p); return; }
        if (!_locked) Hover(p);
        var edge = HandleAt(dip);
        InputLayer.Cursor = edge switch
        {
            (0, 0) => _tool == AnnotationTool.None && _locked && _rect.Contains(p.X, p.Y) ? Cursors.SizeAll : Cursors.Cross,
            (0, _) => Cursors.SizeNS, (_, 0) => Cursors.SizeWE,
            _ => edge.X == edge.Y ? Cursors.SizeNWSE : Cursors.SizeNESW
        };
    }

    private void Drag(PixelPoint p)
    {
        if (_gesture == Gesture.Annotate)
        {
            _annotations.Extend(new Point(p.X, p.Y), _snapshot);
            return;
        }
        int dx = p.X - _press.X, dy = p.Y - _press.Y;
        if (_gesture == Gesture.Pending)
        {
            if ((long)dx * dx + (long)dy * dy <= 16) return;
            _gesture = Gesture.Draw;
            _locked = false;
        }
        var r = _initial;
        switch (_gesture)
        {
            case Gesture.Draw:
                int x = Math.Clamp(p.X, Desktop.X, Desktop.Right), y = Math.Clamp(p.Y, Desktop.Y, Desktop.Bottom);
                _rect = new(Math.Min(_press.X, x), Math.Min(_press.Y, y), Math.Max(1, Math.Abs(x - _press.X)),
                    Math.Max(1, Math.Abs(y - _press.Y)));
                break;
            case Gesture.Move:
                _rect = MoveIntoDesktop(r with { X = r.X + dx, Y = r.Y + dy });
                break;
            case Gesture.Resize:
                int left = _edge.X < 0 ? Math.Clamp(r.X + dx, Desktop.X, r.Right - 1) : r.X;
                int top = _edge.Y < 0 ? Math.Clamp(r.Y + dy, Desktop.Y, r.Bottom - 1) : r.Y;
                int right = _edge.X > 0 ? Math.Clamp(r.Right + dx, left + 1, Desktop.Right) : r.Right;
                int bottom = _edge.Y > 0 ? Math.Clamp(r.Bottom + dy, top + 1, Desktop.Bottom) : r.Bottom;
                _rect = new(left, top, right - left, bottom - top);
                break;
        }
        RenderSelection();
    }

    private PhysicalRect MoveIntoDesktop(PhysicalRect r) => r with {
        X = Math.Clamp(r.X, Desktop.X, Desktop.Right - r.Width),
        Y = Math.Clamp(r.Y, Desktop.Y, Desktop.Bottom - r.Height) };

    private void PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (_gesture == Gesture.None) return;
        _dirty = false;
        Drag(Pixel(e.GetPosition(Surface)));
        if (_gesture == Gesture.Pending && _wasLocked)
            _rect = _detector.HitTest(_press.X, _press.Y) ?? default;
        if (_gesture == Gesture.Annotate) _annotations.Finish();
        _locked = !_rect.IsEmpty;
        _gesture = Gesture.None;
        InputLayer.ReleaseMouseCapture();
        if (_mode == OverlayMode.Screenshot) RefreshPointer();
        RenderSelection();
        e.Handled = true;
    }

    private void CaptureLost(object sender, MouseEventArgs e)
    {
        if (_gesture == Gesture.None) return;
        if (_gesture == Gesture.Annotate) { _annotations.Undo(); _gesture = Gesture.None; return; }
        _gesture = Gesture.None;
        _locked = _wasLocked;
        _rect = _initial;
        RenderSelection();
    }

    private void KeyPressed(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; EndSession(); return; }
        if (_mode == OverlayMode.Screenshot && ScreenshotKey(e)) { e.Handled = true; return; }
        if (_gesture != Gesture.None) return;
        if (e.Key == Key.A && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            var p = Pixel(Mouse.GetPosition(Surface));
            _rect = _detector.GetMonitorRectAt(p.X, p.Y);
            _locked = true;
        }
        else if (!_locked) return;
        else if (e.Key == Key.Enter) { e.Handled = true; Confirm(); return; }
        else
        {
            int dx = e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0;
            int dy = e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0;
            if (dx == 0 && dy == 0) return;
            _rect = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
                ? _rect with { Width = Math.Clamp(_rect.Width + dx, 1, Desktop.Right - _rect.X),
                    Height = Math.Clamp(_rect.Height + dy, 1, Desktop.Bottom - _rect.Y) }
                : MoveIntoDesktop(_rect with { X = _rect.X + dx, Y = _rect.Y + dy });
        }
        e.Handled = true;
        RenderSelection();
    }

    internal void RefreshLanguage()
    {
        Title = L10n.SelectionTitle;
        RecordButton.Content = L10n.RecordButton;
        RecordCancel.ToolTip = L10n.Cancel + " (Esc)";
        RectButton.Content = L10n.Rect;
        ArrowButton.Content = L10n.Arrow;
        PenButton.Content = L10n.Pen;
        MosaicButton.Content = L10n.Mosaic;
        UndoButton.Content = L10n.Undo;
        UndoButton.ToolTip = L10n.Undo + " (Ctrl+Z)";
        ScrollButton.Content = L10n.WithKey(L10n.Scroll, "L");
        PinButton.Content = L10n.Pin;
        PinButton.ToolTip = L10n.Pin + " (T)";
        SaveButton.Content = L10n.Save;
        SaveButton.ToolTip = L10n.Save + " PNG (Ctrl+S)";
        RecButton.Content = L10n.Record;
        RecButton.ToolTip = L10n.SwitchToRecord;
        CopyButton.Content = L10n.Copy;
        CopyButton.ToolTip = L10n.Copy + " (Enter)";
        CancelButton.Content = L10n.Cancel;
        CancelButton.ToolTip = L10n.Cancel + " (Esc)";
        RedButton.ToolTip = L10n.Red;
        YellowButton.ToolTip = L10n.Yellow;
        BlueButton.ToolTip = L10n.Blue;
        GreenButton.ToolTip = L10n.Green;
        WhiteButton.ToolTip = L10n.White;
        UpdateToolButtons();
        UpdateToolbar();
        if (IsVisible) RefreshPointer();
    }

    private bool IsGif => _settings.Format == "gif";
    private void UpdateToolbar()
    {
        Format.Content = IsGif ? "GIF" : "MP4";
        Fps.Content = $"{(IsGif ? _settings.GifFps : _settings.Mp4Fps)} FPS";
        Audio.IsEnabled = !IsGif;
        Audio.Content = !IsGif && _settings.CaptureAudio ? L10n.AudioOn : L10n.AudioOff;
        Pointer.Content = _settings.CaptureCursor ? L10n.CursorOn : L10n.CursorOff;
        RenderSelection();
    }

    private void ChangeFormat(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { Format = IsGif ? "mp4" : "gif" };
        UpdateToolbar();
    }

    private void ChangeFps(object sender, RoutedEventArgs e)
    {
        _settings = IsGif ? _settings with { GifFps = _settings.GifFps == 15 ? 24 : 15 }
            : _settings with { Mp4Fps = _settings.Mp4Fps == 30 ? 60 : 30 };
        UpdateToolbar();
    }

    private void ChangeAudio(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { CaptureAudio = !_settings.CaptureAudio };
        UpdateToolbar();
    }

    private void ChangeCursor(object sender, RoutedEventArgs e)
    {
        _settings = _settings with { CaptureCursor = !_settings.CaptureCursor };
        UpdateToolbar();
    }

    private void RecordClick(object sender, RoutedEventArgs e) => Confirm();
    private void CancelClick(object sender, RoutedEventArgs e) => EndSession();
    private void CancelRightClick(object sender, MouseButtonEventArgs e) { e.Handled = true; EndSession(); }

    private void Confirm()
    {
        if (!_locked || _rect.IsEmpty) return;
        if (_mode == OverlayMode.Screenshot) { FinishScreenshot(ScreenshotAction.Copy); return; }
        Result = new(MoveIntoDesktop(_rect.AlignEvenForVideo()), IsGif ? _settings with { CaptureAudio = false } : _settings);
        EndSession();
    }
}
