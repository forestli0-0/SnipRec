using SnipRec.Localization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipRec.Capture;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ColorConverter = System.Windows.Media.ColorConverter;
using PixelPoint = System.Drawing.Point;

namespace SnipRec.UI;

public partial class SelectionOverlayWindow
{
    private readonly ScreenSnapshotBuffer _snapshot = new();
    private readonly Annotations _annotations = new();
    private readonly DrawingBrush _inkBrush = new() { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
    private readonly WriteableBitmap _patch = new(15, 15, 96, 96, PixelFormats.Bgr32, null);
    private readonly DispatcherTimer _feedback = new() { Interval = TimeSpan.FromMilliseconds(850) };
    private OverlayMode _mode;
    private AnnotationTool _tool;
    private Color _color = Color.FromRgb(239, 68, 68);
    private int _strokeWidth = 4;
    private bool? _copySucceeded;

    private void InitializeScreenshot()
    {
        Zoom.Source = _patch;
        _inkBrush.Drawing = _annotations.Drawing;
        Ink.Fill = _inkBrush;
        InputLayer.MouseLeave += (_, _) => Loupe.Visibility = Visibility.Collapsed;
        _feedback.Tick += (_, _) => { _feedback.Stop(); _copySucceeded = null; RefreshPointer(); };
        Closed += (_, _) => _snapshot.Dispose();
    }

    private void ConfigureMode(OverlayMode mode)
    {
        _mode = mode;
        bool shot = mode == OverlayMode.Screenshot;
        RecordTools.Visibility = shot ? Visibility.Collapsed : Visibility.Visible;
        ShotTools.Visibility = shot ? Visibility.Visible : Visibility.Collapsed;
        if (shot)
        {
            Snapshot.Source = _snapshot.Capture(Desktop);
            UpdateToolButtons();
        }
    }

    private void ReleaseScreenshot()
    {
        if (_mode != OverlayMode.Screenshot) return;
        Snapshot.Source = null;
        Loupe.Visibility = Ink.Visibility = Visibility.Collapsed;
        _annotations.Clear();
        _tool = AnnotationTool.None;
        _feedback.Stop();
        _copySucceeded = null;
        _snapshot.EndSession();
    }

    private void PositionInk(Rect r)
    {
        Ink.Visibility = r.Width > 0 && r.Height > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Ink.Visibility != Visibility.Visible) return;
        _inkBrush.Viewbox = new Rect(_rect.X, _rect.Y, _rect.Width, _rect.Height);
        Place(Ink, r.Left, r.Top);
        Ink.Width = r.Width;
        Ink.Height = r.Height;
    }

    private void RefreshPointer()
    {
        _pending = Mouse.GetPosition(Surface);
        _dirty = true;
    }

    private void UpdateLoupe(PixelPoint p)
    {
        if (!InputLayer.IsMouseOver || !Desktop.Contains(p.X, p.Y) || (_locked && _gesture == Gesture.None && _tool == AnnotationTool.None && _copySucceeded is null))
        {
            Loupe.Visibility = Visibility.Collapsed;
            return;
        }
        _snapshot.CopyMagnifierPatch(p.X, p.Y, 15, _patch);
        Coordinates.Text = $"X {p.X}   Y {p.Y}";
        HexHint.Text = _copySucceeded switch
        {
            true => L10n.Copied, false => L10n.ClipboardBusy, null => $"{Hex(p)}   {L10n.CopyHex}"
        };
        var cursor = Dip(p.X, p.Y);
        var bounds = DipRect(_detector.GetMonitorRectAt(p.X, p.Y));
        double x = cursor.X + 20, y = cursor.Y + 20;
        if (x + Loupe.Width > bounds.Right) x = cursor.X - Loupe.Width - 14;
        if (y + Loupe.Height > bounds.Bottom) y = cursor.Y - Loupe.Height - 14;
        Place(Loupe, Math.Max(bounds.Left, x), Math.Max(bounds.Top, y));
        Loupe.Visibility = Visibility.Visible;
    }

    private string Hex(PixelPoint p)
    {
        var c = _snapshot.GetPixel(p.X, p.Y);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private bool ScreenshotKey(KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.None)
        {
            var p = Pixel(Mouse.GetPosition(Surface));
            if (!Desktop.Contains(p.X, p.Y)) return true;
            try { System.Windows.Clipboard.SetText(Hex(p)); _copySucceeded = true; }
            catch (ExternalException) { _copySucceeded = false; }
            _feedback.Stop();
            _feedback.Start();
            RefreshPointer();
            return true;
        }
        if (!_locked || _gesture != Gesture.None) return false;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) _annotations.Undo();
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) FinishScreenshot(ScreenshotAction.Save);
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.L) FinishScreenshot(ScreenshotAction.Scroll);
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.T) FinishScreenshot(ScreenshotAction.Pin);
        else return false;
        return true;
    }

    private void ChooseTool(object sender, RoutedEventArgs e)
    {
        var tool = Enum.Parse<AnnotationTool>((string)((Button)sender).Tag);
        _tool = _tool == tool ? AnnotationTool.None : tool;
        UpdateToolButtons();
        Focus();
    }

    private void ChooseColor(object sender, RoutedEventArgs e)
    {
        _color = (Color)ColorConverter.ConvertFromString((string)((Button)sender).Tag);
        UpdateToolButtons();
        Focus();
    }

    private void UpdateToolButtons()
    {
        foreach (Button button in ShotTools.Children)
        {
            if (button.Tag is string hex && hex.StartsWith('#'))
                button.Opacity = (Color)ColorConverter.ConvertFromString(hex) == _color ? 1 : 0.55;
            else if (Enum.TryParse<AnnotationTool>(button.Tag as string, out var tool))
            {
                if (tool == _tool) button.Background = System.Windows.Media.Brushes.Teal;
                else button.ClearValue(Button.BackgroundProperty);
                button.ToolTip = $"{button.Content} · {_strokeWidth} px · {L10n.AdjustStroke}";
            }
        }
    }

    private void AdjustStroke(object sender, MouseWheelEventArgs e)
    {
        if (_tool == AnnotationTool.None) return;
        _strokeWidth = Math.Clamp(_strokeWidth + Math.Sign(e.Delta), 2, 12);
        UpdateToolButtons();
        e.Handled = true;
    }

    private void SwitchToRecord(object sender, RoutedEventArgs e)
    {
        ReleaseScreenshot();
        ConfigureMode(OverlayMode.Record);
        UpdateToolbar();
        Focus();
    }

    private void UndoClick(object sender, RoutedEventArgs e) => _annotations.Undo();
    private void ScrollClick(object sender, RoutedEventArgs e) => FinishScreenshot(ScreenshotAction.Scroll);
    private void PinClick(object sender, RoutedEventArgs e) => FinishScreenshot(ScreenshotAction.Pin);
    private void SaveClick(object sender, RoutedEventArgs e) => FinishScreenshot(ScreenshotAction.Save);
    private void CopyClick(object sender, RoutedEventArgs e) => FinishScreenshot(ScreenshotAction.Copy);

    private void FinishScreenshot(ScreenshotAction action)
    {
        if (!_locked || _rect.IsEmpty) return;
        Result = new(_rect, _settings, action, action == ScreenshotAction.Scroll ? null : _annotations.Composite(_snapshot, _rect));
        EndSession();
    }
}
