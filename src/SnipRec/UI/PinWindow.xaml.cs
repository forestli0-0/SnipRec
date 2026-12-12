using SnipRec.Localization;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipRec.Native;

namespace SnipRec.UI;

internal partial class PinWindow : Window
{
    // Keep the shadow outside the source pixels, including on fractional-DPI monitors.
    private const int PaddingPixels = 6;
    private readonly BitmapSource _image;
    private readonly PhysicalRect? _origin;
    private double _zoom = 1;
    private (int X, int Y)? _pendingOrigin;
    internal event Action? CopyRequested, SaveRequested, CloseAllRequested;

    internal PinWindow(BitmapSource image, PhysicalRect? origin)
    {
        InitializeComponent();
        RefreshLanguage();
        _image = image;
        _origin = origin;
        Picture.Source = image;
        Loaded += OnPinLoaded;
    }

    private void OnPinLoaded(object sender, RoutedEventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || _pendingOrigin is not { } pos) return;
            _pendingOrigin = null;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (!Win32Api.GetWindowRect(hwnd, out var rect) ||
                rect.Left != pos.X - PaddingPixels || rect.Top != pos.Y - PaddingPixels)
                Place(pos.X, pos.Y);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void RefreshMenu(object sender, RoutedEventArgs e) => RefreshLanguage();

    internal void RefreshLanguage()
    {
        Title = L10n.PinTitle;
        CopyImageItem.Header = L10n.CopyImage;
        SaveImageItem.Header = L10n.SaveAsPng;
        ResetZoomItem.Header = L10n.ResetZoom;
        ResetOpacityItem.Header = L10n.ResetOpacity;
        ClosePinItem.Header = L10n.ClosePin;
        CloseAllItem.Header = L10n.CloseAllPins;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        int style = Win32Api.GetWindowLong(hwnd, Win32Api.ExtendedStyleIndex);
        Win32Api.SetWindowLong(hwnd, Win32Api.ExtendedStyleIndex, style | Win32Api.WsExToolWindow);
        int x, y;
        if (_origin is PhysicalRect rect)
        {
            x = rect.X;
            y = rect.Y;
        }
        else
        {
            var monitor = Win32Api.MonitorFromPoint(System.Windows.Forms.Cursor.Position, Win32Api.MonitorDefaultToNearest);
            var info = new Win32Api.MonitorInfo();
            if (!Win32Api.GetMonitorInfo(monitor, ref info)) throw new Win32Exception();
            var work = info.WorkArea;
            int width = work.Right - work.Left, height = work.Bottom - work.Top;
            _zoom = Math.Min(1, Math.Min(0.85 * width / _image.PixelWidth, 0.85 * height / _image.PixelHeight));
            x = work.Left + (width - ImageWidth) / 2;
            y = work.Top + (height - ImageHeight) / 2;
        }
        _pendingOrigin = (x, y);
        Place(x, y);
        UpdateChrome(VisualTreeHelper.GetDpi(this));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateChrome(newDpi);
        // WPF applies its suggested monitor bounds before the next layout pass.
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible) return;
            if (_pendingOrigin is { } pos)
            {
                _pendingOrigin = null;
                Place(pos.X, pos.Y);
            }
            else
            {
                ResizeAtCurrentPosition();
            }
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void UpdateChrome(DpiScale dpi)
    {
        Frame.Margin = new Thickness(PaddingPixels / dpi.DpiScaleX, PaddingPixels / dpi.DpiScaleY,
            PaddingPixels / dpi.DpiScaleX, PaddingPixels / dpi.DpiScaleY);
        Outline.BorderThickness = new Thickness(1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY,
            1 / dpi.DpiScaleX, 1 / dpi.DpiScaleY);
    }

    private int ImageWidth => Math.Max(1, (int)Math.Round(_image.PixelWidth * _zoom));
    private int ImageHeight => Math.Max(1, (int)Math.Round(_image.PixelHeight * _zoom));

    private void Place(int imageX, int imageY)
    {
        RenderOptions.SetBitmapScalingMode(Picture, _zoom > 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        RecordingWindowPlacement.Place(this, imageX - PaddingPixels, imageY - PaddingPixels,
            ImageWidth + 2 * PaddingPixels, ImageHeight + 2 * PaddingPixels);
    }

    private void ResizeAtCurrentPosition()
    {
        if (Win32Api.GetWindowRect(new WindowInteropHelper(this).Handle, out var rect))
            Place(rect.Left + PaddingPixels, rect.Top + PaddingPixels);
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.1, 5);
        ResizeAtCurrentPosition();
    }

    private void AdjustOpacity(double delta) => Opacity = Math.Clamp(Opacity + delta, 0.2, 1);

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        _pendingOrigin = null;
        double steps = e.Delta / 120.0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) AdjustOpacity(0.05 * steps);
        else SetZoom(_zoom * Math.Pow(1.1, steps));
        e.Handled = true;
    }

    private void OnLeftButton(object sender, MouseButtonEventArgs e)
    {
        _pendingOrigin = null;
        if (e.ClickCount == 2) Close();
        else if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnPinKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); }
    }

    private void CopyImage(object sender, RoutedEventArgs e) => CopyRequested?.Invoke();
    private void SaveImage(object sender, RoutedEventArgs e) => SaveRequested?.Invoke();
    private void ResetZoom(object sender, RoutedEventArgs e) => SetZoom(1);
    private void ResetOpacity(object sender, RoutedEventArgs e) => Opacity = 1;
    private void ClosePin(object sender, RoutedEventArgs e) => Close();
    private void CloseAll(object sender, RoutedEventArgs e) => CloseAllRequested?.Invoke();
}
