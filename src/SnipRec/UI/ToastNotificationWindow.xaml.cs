using SnipRec.Localization;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SnipRec.UI;

public partial class ToastNotificationWindow : Window
{
    private readonly DispatcherTimer _timer = new();
    private readonly Stopwatch _elapsed = new();
    private readonly bool _copied;
    private readonly string? _dimensions;
    private readonly Action? _reveal;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(3.5);

    internal ToastNotificationWindow(string path, bool copied, Action reveal) : this(reveal)
    {
        string name = Path.GetFileName(path);
        try { Summary.Text = $"{name} · {FormatSize(new FileInfo(path).Length)}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Summary.Text = name; }
        _copied = copied;
        RefreshLanguage();
    }

    internal ToastNotificationWindow(int width, int height) : this((Action?)null)
    {
        _dimensions = $"{width} × {height}";
        RefreshLanguage();
        Subtitle.Visibility = Visibility.Collapsed;
    }

    internal void RefreshLanguage()
    {
        if (_dimensions != null) Summary.Text = $"{L10n.ScreenshotCopied} · {_dimensions}";
        else Subtitle.Text = _copied ? L10n.CopiedReveal : L10n.SavedReveal;
    }

    private ToastNotificationWindow(Action? reveal)
    {
        InitializeComponent();
        _reveal = reveal;
        // The outer eight DIPs provide room for the shadow.
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 16 + 8;
        Top = area.Bottom - Height - 16 + 8;
        SourceInitialized += (_, _) => RecordingWindowPlacement.Configure(this);
        _timer.Tick += (_, _) => FadeOut();
        Loaded += (_, _) => Resume();
        MouseEnter += (_, _) =>
        {
            _elapsed.Stop();
            _timer.Stop();
            BeginAnimation(OpacityProperty, null);
        };
        MouseLeave += (_, _) => Resume();
        Closed += (_, _) =>
        {
            _timer.Stop();
            BeginAnimation(OpacityProperty, null);
        };
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.#} {units[unit]}";
    }

    private void Resume()
    {
        if (!IsLoaded || !IsVisible || IsMouseOver) return;
        var remaining = Lifetime - _elapsed.Elapsed;
        if (remaining <= TimeSpan.Zero) { FadeOut(); return; }
        _timer.Interval = remaining;
        _elapsed.Start();
        _timer.Start();
    }

    private void FadeOut()
    {
        _timer.Stop();
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { if (IsVisible && !IsMouseOver) Close(); };
        BeginAnimation(OpacityProperty, fade);
    }

    private void RevealRecording(object sender, MouseButtonEventArgs e)
    {
        Close();
        _reveal?.Invoke();
    }
}
