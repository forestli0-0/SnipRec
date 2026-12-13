using SnipRec.Localization;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Threading;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SnipRec.Config;
using SnipRec.Native;
using SnipRec.Recording;
using SnipRec.UI;
using Forms = System.Windows.Forms;

namespace SnipRec;

public partial class App : System.Windows.Application
{
    private enum RecorderState { Idle, Selecting, Scrolling, Recording, Encoding }

    private sealed record Preset(HotkeyPreset Id, uint Modifiers, string Prefix, Forms.Keys Screenshot, Forms.Keys Record, Forms.Keys Pin)
    {
        public string Label(Forms.Keys key) => Prefix + (key is >= Forms.Keys.D0 and <= Forms.Keys.D9
            ? ((int)key - (int)Forms.Keys.D0).ToString() : key.ToString());
        public string Title => $"{Label(Screenshot)} / {Label(Record)} / {Label(Pin)}";
    }

    private static readonly Preset[] Presets =
    [
        new(HotkeyPreset.FunctionKeys, 0, "", Forms.Keys.F1, Forms.Keys.F2, Forms.Keys.F3),
        new(HotkeyPreset.AltDigits, Win32Api.ModAlt, "Alt+", Forms.Keys.D1, Forms.Keys.D2, Forms.Keys.D3),
        new(HotkeyPreset.ControlShift, Win32Api.ModControl | Win32Api.ModShift, "Ctrl+Shift+", Forms.Keys.A, Forms.Keys.R, Forms.Keys.T)
    ];

    private Mutex? _mutex;
    private bool _ownsMutex;
    private HwndSource? _source;
    private Forms.NotifyIcon? _tray;
    private Forms.ContextMenuStrip? _menu;
    private Icon? _icon;
    private AppSettings _settings = new();
    private Task<EncoderProbe>? _probe;
    private int _activationMessage;
    private Preset? _activePreset;
    private readonly List<PinWindow> _pins = [];
    private RecorderState _state = RecorderState.Idle;
    private SelectionOverlayWindow? _overlay;
    private RecordingBorderWindow? _border;
    private RecordingCapsuleWindow? _capsule;
    private ScrollCapturePanelWindow? _scroll;
    private CancellationTokenSource? _cancel;
    private TaskCompletionSource? _stop;
    private Task _session = Task.CompletedTask;
    private ToastNotificationWindow? _toast;
    private string? _lastCapture;
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainException;
        TaskScheduler.UnobservedTaskException += OnTaskException;
        base.OnStartup(e);
        _activationMessage = Win32Api.RegisterWindowMessageW("SnipRec_NotifyRunningInstance");
        if (_activationMessage == 0) throw new Win32Exception();
        // Create the hidden top-level receiver before publishing mutex ownership.
        _source = new HwndSource(new HwndSourceParameters("SnipRec.Hotkeys")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP receives HWND_BROADCAST.
            ExtendedWindowStyle = Win32Api.WsExToolWindow | Win32Api.WsExNoActivate
        });
        _source.AddHook(OnWindowMessage);
        _mutex = new Mutex(true, @"Global\SnipRec_SingleInstance_Mutex", out _ownsMutex);
        if (!_ownsMutex)
        {
            Win32Api.PostMessageW(Win32Api.HwndBroadcast, _activationMessage, 0, 0);
            Shutdown();
            return;
        }

        try
        {
            _settings = AppSettings.Load();
            L10n.SetLanguage(_settings.Language);
            _menu = CreateMenu();
            _icon = CreateTrayIcon();
            _tray = new Forms.NotifyIcon
            {
                Icon = _icon, Text = "SnipRec", ContextMenuStrip = _menu, Visible = true
            };

            _tray.MouseDoubleClick += (_, args) =>
            {
                if (args.Button != Forms.MouseButtons.Left) return;
                if (_state == RecorderState.Idle) StartSelection();
                else if (_state == RecorderState.Recording) StopRecording();
            };
            RegisterPreset(Presets.FirstOrDefault(p => p.Id == _settings.HotkeyPreset) ?? Presets[0]);
            _overlay = new SelectionOverlayWindow(_settings);
            _overlay.SessionCompleted += SelectionFinished;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            System.Windows.MessageBox.Show(L10n.StartupFailed + " " + ex.Message, L10n.StartupTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task<EncoderProbe> GetEncoderAsync()
    {
        var settings = _settings;
        var probe = await Task.Run(() => EncoderProbe.ProbeAsync(settings));
        var updated = _settings with { CachedEncoder = probe.Encoder, CachedFfmpegPath = probe.Executable,
            CachedFfmpegWriteTimeUtc = probe.WriteTimeUtc, CachedDdagrabAvailable = probe.DdagrabAvailable };
        if (updated != _settings) TrySave(updated);
        return probe;
    }

    private Forms.ContextMenuStrip CreateMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        var screenshot = new Forms.ToolStripMenuItem(null, null, (_, _) => StartSelection(OverlayMode.Screenshot));
        var start = new Forms.ToolStripMenuItem(null, null, (_, _) => StartSelection());
        var pin = new Forms.ToolStripMenuItem(null, null, (_, _) => PinClipboardImage());
        var pictures = new Forms.ToolStripMenuItem(null, null, (_, _) => OpenOutputFolder(_settings.ScreenshotOutputDirectory));
        var videos = new Forms.ToolStripMenuItem(null, null, (_, _) => OpenOutputFolder(_settings.OutputDirectory));
        var closePins = new Forms.ToolStripMenuItem(null, null, (_, _) => CloseAllPins());
        var reveal = new Forms.ToolStripMenuItem(null, null, (_, _) =>
        {
            if (_lastCapture is string path) RevealCapture(path);
        });
        var startup = new Forms.ToolStripMenuItem();
        startup.Click += (_, _) =>
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (startup.Checked) key.DeleteValue("SnipRec", throwOnMissingValue: false);
                else if (Environment.ProcessPath is string executable)
                    key.SetValue("SnipRec", $"\"{executable}\"", RegistryValueKind.String);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                Notify($"{L10n.StartupSettingsFailed} {ex.Message}");
            }
        };
        var copy = new Forms.ToolStripMenuItem();
        copy.Click += (_, _) => TrySave(_settings with { AutoCopyToClipboard = !_settings.AutoCopyToClipboard });
        var weChatGif = new Forms.ToolStripMenuItem();
        weChatGif.Click += (_, _) => TrySave(_settings with { GifWeChatFriendly = !_settings.GifWeChatFriendly });
        var hotkeys = new Forms.ToolStripMenuItem();
        foreach (var preset in Presets)
        {
            var item = new Forms.ToolStripMenuItem(preset.Title, null, (_, _) => RegisterPreset(preset));
            item.Tag = preset;
            hotkeys.DropDownItems.Add(item);
        }
        var language = new Forms.ToolStripMenuItem();
        var chinese = (Forms.ToolStripMenuItem)language.DropDownItems.Add("简体中文", null, (_, _) => ChangeLanguage("zh-CN"));
        var english = (Forms.ToolStripMenuItem)language.DropDownItems.Add("English", null, (_, _) => ChangeLanguage("en"));
        var exit = new Forms.ToolStripMenuItem(null, null, async (_, _) =>
        {
            _cancel?.Cancel();
            await _session;
            Shutdown();
        });
        menu.Items.AddRange([screenshot, start, pin, new Forms.ToolStripSeparator(), reveal, pictures, videos,
            new Forms.ToolStripSeparator(), copy, weChatGif, hotkeys, language, startup, new Forms.ToolStripSeparator(), closePins, exit]);
        menu.Opening += (_, _) =>
        {
            var active = _activePreset;
            start.Text = L10n.WithKey(L10n.StartRecording, active?.Label(active.Record));
            screenshot.Text = L10n.WithKey(L10n.Screenshot, active?.Label(active.Screenshot));
            pin.Text = L10n.WithKey(L10n.PinClipboard, active?.Label(active.Pin));
            pictures.Text = L10n.Pictures;
            videos.Text = L10n.Videos;
            closePins.Text = L10n.CloseAllPins;
            reveal.Text = L10n.Reveal;
            startup.Text = L10n.Startup;
            copy.Text = L10n.AutoCopy;
            weChatGif.Text = L10n.WeChatGif;
            hotkeys.Text = active is null ? L10n.Preset : $"{L10n.Preset}: {active.Title}";
            language.Text = L10n.Language;
            chinese.Checked = !L10n.IsEnglish;
            english.Checked = L10n.IsEnglish;
            exit.Text = L10n.Exit;
            closePins.Visible = _pins.Count > 0;
            screenshot.Enabled = _state == RecorderState.Idle;
            start.Enabled = _state == RecorderState.Idle;
            reveal.Enabled = _lastCapture != null;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                startup.Checked = key?.GetValue("SnipRec") is string;
                startup.Enabled = Environment.ProcessPath != null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
            {
                startup.Enabled = startup.Checked = false;
            }
            copy.Checked = _settings.AutoCopyToClipboard;
            weChatGif.Checked = _settings.GifWeChatFriendly;
            hotkeys.Enabled = _state == RecorderState.Idle;
            foreach (Forms.ToolStripMenuItem item in hotkeys.DropDownItems)
                item.Checked = Equals(item.Tag, active);
        };
        return menu;
    }

    private void ChangeLanguage(string language)
    {
        if (_settings.Language == language || !TrySave(_settings with { Language = language })) return;
        L10n.SetLanguage(language);
        _overlay?.RefreshLanguage();
        _capsule?.RefreshLanguage();
        _scroll?.RefreshLanguage();
        _toast?.RefreshLanguage();
        foreach (var pin in _pins) pin.RefreshLanguage();
        if (_capsule != null) _tray!.Text = "SnipRec - " + (_state == RecorderState.Encoding ? L10n.Encoding : L10n.Recording);
    }

    // The three presets have disjoint keys and IDs, so a failed switch can leave the old set intact.
    private static int FirstId(Preset preset) => 1 + 3 * (int)preset.Id;

    private void RegisterPreset(Preset preset)
    {
        if (_activePreset == preset) return;
        var keys = new[] { preset.Screenshot, preset.Record, preset.Pin };
        int count = 0;
        try
        {
            for (; count < keys.Length; count++)
            {
                if (Win32Api.RegisterHotKey(_source!.Handle, FirstId(preset) + count,
                    preset.Modifiers | Win32Api.ModNoRepeat, (uint)keys[count])) continue;
                Notify(L10n.HotkeyConflict(preset.Label(keys[count])));
                return;
            }
            if (_settings.HotkeyPreset != preset.Id && !TrySave(_settings with { HotkeyPreset = preset.Id })) return;
            if (_activePreset is not null) ReleaseKeys(_activePreset, 3);
            _activePreset = preset;
        }
        finally
        {
            if (_activePreset != preset) ReleaseKeys(preset, count);
        }
    }

    private void ReleaseKeys(Preset preset, int count)
    {
        for (int i = 0; i < count; i++) Win32Api.UnregisterHotKey(_source!.Handle, FirstId(preset) + i);
    }

    private bool TrySave(AppSettings settings)
    {
        try
        {
            settings.Save();
            _settings = settings;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify($"{L10n.SettingsFailed} {ex.Message}");
            return false;
        }
    }

    private nint OnWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == _activationMessage)
        {
            var tip = L10n.AlreadyRunning;
            if (_activePreset is { } p)
                tip += $" ({p.Label(p.Screenshot)} {L10n.Screenshot} / {p.Label(p.Record)} {L10n.Record} / {p.Label(p.Pin)} {L10n.Pin})";
            _tray?.ShowBalloonTip(4000, "SnipRec", tip, Forms.ToolTipIcon.Info);
            handled = true;
            return 0;
        }
        if (message != Win32Api.WmHotkey || _activePreset is null) return 0;
        int action = (int)wParam - FirstId(_activePreset);
        if (action is < 0 or > 2) return 0;
        handled = true;
        if (action == 0) StartSelection(OverlayMode.Screenshot);
        else if (action == 2) PinClipboardImage();
        else
        {
            if (_state == RecorderState.Idle)
                StartSelection();
            else if (_state == RecorderState.Selecting)
                _overlay?.EndSession();
            else if (_state == RecorderState.Recording)
                StopRecording();
        }
        return 0;
    }

    private void StartSelection(OverlayMode mode = OverlayMode.Record)
    {
        if (_state != RecorderState.Idle)
            return;
        try
        {
            _state = RecorderState.Selecting;
            _overlay!.BeginSession(_settings, mode);
        }
        catch (Win32Exception ex)
        {
            _overlay?.EndSession();
            _state = RecorderState.Idle;
            Notify($"{L10n.SelectionFailed} {ex.Message}");
        }
    }

    private void SelectionFinished(object? sender, EventArgs e)
    {
        var result = _overlay?.Result;
        _state = RecorderState.Idle;
        if (result is null) return;
        if (result.Action == ScreenshotAction.Scroll)
        {
            StartScroll(result.CaptureRect);
            return;
        }
        if (result.Action is ScreenshotAction action && result.Image is BitmapSource image)
        {
            if (action == ScreenshotAction.Pin) ShowPin(image, result.CaptureRect);
            else _session = OutputScreenshotAsync(action, image);
            return;
        }
        var edit = result.UpdatedSettings;
        var settings = _settings with { Format = edit.Format, Mp4Fps = edit.Mp4Fps, GifFps = edit.GifFps,
            CaptureAudio = edit.CaptureAudio, CaptureCursor = edit.CaptureCursor };
        if (settings != _settings) TrySave(settings);
        _session = RecordAsync(result.CaptureRect, settings);
    }

    private async Task RecordAsync(PhysicalRect rect, AppSettings settings)
    {
        using var cancel = new CancellationTokenSource();
        _cancel = cancel;
        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _stop = stop;
        _state = RecorderState.Recording;
        try
        {
            _border = new RecordingBorderWindow(rect);
            var shortcut = _activePreset?.Label(_activePreset.Record);
            _capsule = new RecordingCapsuleWindow(rect, shortcut);
            _capsule.StopRequested += StopRecording;
            _capsule.CancelRequested += cancel.Cancel;
            _border.Show();
            _capsule.Show();
            _tray!.Text = "SnipRec - " + L10n.Recording;
            if (_probe is null || _probe.IsFaulted || _probe.IsCanceled) _probe = GetEncoderAsync();
            var encoder = await _probe.WaitAsync(cancel.Token);
            using var recorder = await FfmpegRecorder.StartAsync(rect, settings, encoder, cancel.Token);
            if (_state == RecorderState.Recording) _capsule.StartTimer();
            var finished = await Task.WhenAny(stop.Task, recorder.CaptureExited).WaitAsync(cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if (finished == recorder.CaptureExited)
            {
                await recorder.CaptureExited;
                recorder.CheckCaptureExit();
            }
            string path = await Task.Run(() => recorder.StopAsync(cancel.Token));
            Trace.WriteLine($"SnipRec saved {path}");
            _lastCapture = path;
            var (copied, _) = _settings.AutoCopyToClipboard
                ? await CopyFileAsync(path)
                : (false, null);
            _toast?.Close();
            var toast = new ToastNotificationWindow(path, copied, () => RevealCapture(path));
            _toast = toast;
            toast.Closed += (_, _) => _toast = null;
            toast.Show();
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            Notify($"{L10n.RecordingFailed} {ex.Message}");
        }
        finally
        {
            _border?.Close();
            _capsule?.Close();
            _border = null;
            _capsule = null;
            _stop = null;
            _cancel = null;
            _tray!.Text = "SnipRec";
            _state = RecorderState.Idle;
        }
    }

    private void StopRecording()
    {
        if (_state != RecorderState.Recording) return;
        _state = RecorderState.Encoding;
        _border?.Hide();
        _capsule?.ShowEncoding();
        _tray!.Text = "SnipRec - " + L10n.Encoding;
        _stop!.TrySetResult();
    }

    private void StartScroll(PhysicalRect rect)
    {
        _state = RecorderState.Scrolling;
        try
        {
            var panel = new ScrollCapturePanelWindow(rect);
            _scroll = panel;
            panel.Failed += ex => Notify($"{L10n.ScreenshotFailed} {ex.Message}");
            panel.Closed += (_, _) =>
            {
                _border?.Close();
                _border = null;
                _scroll = null;
                _state = RecorderState.Idle;
                if (panel.Result is not { } image) return;
                if (panel.Action == ScreenshotAction.Pin) ShowPin(image, null);
                else _session = OutputScreenshotAsync(panel.Action, image);
            };
            _border = new RecordingBorderWindow(rect, scrolling: true);
            _border.Show();
            panel.Show();
        }
        catch (Exception ex)
        {
            _scroll?.Close();
            _border?.Close();
            _border = null;
            _state = RecorderState.Idle;
            Notify($"{L10n.ScreenshotFailed} {ex.Message}");
        }
    }

    private async Task OutputScreenshotAsync(ScreenshotAction action, BitmapSource image)
    {
        _state = RecorderState.Encoding;
        try
        {
            string? path = null;
            if (action == ScreenshotAction.Save)
            {
                string folder = _settings.ScreenshotOutputDirectory;
                path = await Task.Run(() => SaveScreenshot(folder, image));
                _lastCapture = path;
            }
            bool copy = action != ScreenshotAction.Save || _settings.AutoCopyToClipboard;
            var (copied, blocker) = copy ? await CopyImageAsync(image) : (false, null);
            if (copy && !copied) Notify(FormatClipboardBusy(L10n.ClipboardCopyFailed, blocker));
            if (path is null && !copied) return;
            _toast?.Close();
            var toast = path is null
                ? new ToastNotificationWindow(image.PixelWidth, image.PixelHeight)
                : new ToastNotificationWindow(path, copied, () => RevealCapture(path));
            _toast = toast;
            toast.Closed += (_, _) => _toast = null;
            toast.Show();
        }
        catch (Exception ex) { Trace.WriteLine(ex); Notify($"{L10n.ScreenshotFailed} {ex.Message}"); }
        finally { _state = RecorderState.Idle; }
    }

    private void PinClipboardImage()
    {
        try
        {
            BitmapSource? image = System.Windows.Clipboard.GetImage();
            if (image is null && System.Windows.Clipboard.GetFileDropList() is { Count: > 0 } files &&
                files[0] is string path && Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".webp")
            {
                using var stream = File.OpenRead(path);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                image = bitmap;
            }
            if (image is null)
            {
                Notify(L10n.ClipboardEmpty);
                return;
            }
            image.Freeze();
            ShowPin(image, null);
        }
        catch (Exception ex) when (ex is ExternalException or IOException or UnauthorizedAccessException or
            NotSupportedException or FormatException or ArgumentException)
        {
            Notify($"{L10n.PinFailed} {ex.Message}");
        }
    }

    private void ShowPin(BitmapSource image, PhysicalRect? origin)
    {
        var pin = new PinWindow(image, origin);
        pin.CopyRequested += async () =>
        {
            var (copied, blocker) = await CopyImageAsync(image);
            if (!copied) Notify(FormatClipboardBusy(L10n.ClipboardBusy, blocker));
        };
        pin.SaveRequested += async () =>
        {
            try
            {
                string folder = _settings.ScreenshotOutputDirectory;
                Directory.CreateDirectory(folder);
                var dialog = new Microsoft.Win32.SaveFileDialog
                {
                    Title = L10n.SaveAsPng, Filter = $"{L10n.PngImage} (*.png)|*.png",
                    DefaultExt = ".png", InitialDirectory = folder, FileName = $"SnipRec_{DateTime.Now:yyyyMMdd_HHmmss}.png"
                };
                if (dialog.ShowDialog(pin) != true) return;
                string path = dialog.FileName;
                await Task.Run(() => SavePinAs(path, image));
                _lastCapture = path;
                _toast?.Close();
                _toast = new ToastNotificationWindow(path, false, () => RevealCapture(path));
                _toast.Closed += (_, _) => _toast = null;
                _toast.Show();
            }
            catch (Exception ex) { Notify($"{L10n.SavePinFailed} {ex.Message}"); }
        };
        pin.CloseAllRequested += CloseAllPins;
        pin.Closed += (_, _) => _pins.Remove(pin);
        pin.Show();
        _pins.Add(pin);
    }

    private void CloseAllPins()
    {
        foreach (var pin in _pins.ToArray()) pin.Close();
    }

    private static string SaveScreenshot(string folder, BitmapSource image)
    {
        Directory.CreateDirectory(folder);
        string stem = $"SnipRec_{DateTime.Now:yyyyMMdd_HHmmss}";
        for (int suffix = 0; ; suffix++)
        {
            string name = suffix == 0 ? stem : $"{stem}_{suffix}";
            string path = Path.Combine(folder, name + ".png");
            FileStream stream;
            try { stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(path)) { continue; }
            try { using (stream) WritePng(stream, image); }
            catch { File.Delete(path); throw; }
            return path;
        }
    }

    private static void SavePinAs(string path, BitmapSource image)
    {
        // Finish encoding before replacing a file the user chose to overwrite.
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try { WritePng(stream, image); }
            catch { stream.Dispose(); File.Delete(temporary); throw; }
        }
        try { File.Move(temporary, path, overwrite: true); }
        finally { File.Delete(temporary); }
    }

    private static void WritePng(Stream stream, BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(stream);
    }

    private Task<(bool Ok, string? Blocker)> CopyImageAsync(BitmapSource image)
    {
        if (image.CanFreeze && !image.IsFrozen) image.Freeze();
        nint owner = _source?.Handle ?? 0;
        return Task.Run(() => NativeClipboard.SetImageAsync(image, owner));
    }

    private Task<(bool Ok, string? Blocker)> CopyFileAsync(string path)
    {
        nint owner = _source?.Handle ?? 0;
        return Task.Run(() => NativeClipboard.SetFileDropAsync(path, owner));
    }

    private static string FormatClipboardBusy(string baseMessage, string? blocker) =>
        string.IsNullOrWhiteSpace(blocker) ? baseMessage : $"{baseMessage} ({blocker})";

    private void RevealCapture(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                Notify($"{L10n.MissingFile}: {path}");
                return;
            }
            using var explorer = Process.Start(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"");
        }
        catch (Win32Exception ex) { Notify($"{L10n.RevealFailed} {ex.Message}"); }
    }

    private void OpenOutputFolder(string path)
    {
        try
        {
            var folder = Directory.CreateDirectory(path);
            using var explorer = Process.Start(new ProcessStartInfo(folder.FullName) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException)
        {
            Notify($"{L10n.OpenFolderFailed} {ex.Message}");
        }
    }

    private void Notify(string message) =>
        _tray?.ShowBalloonTip(4000, "SnipRec", message, Forms.ToolTipIcon.Warning);

    private static Icon CreateTrayIcon()
    {
        int size = Forms.SystemInformation.SmallIconSize.Width;
        using var stream = GetResourceStream(new Uri("Assets/SnipRec.ico", UriKind.Relative)).Stream;
        using var icon = new Icon(stream, size, size);
        return (Icon)icon.Clone();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            _scroll?.Close();
            if (_state != RecorderState.Idle) return;
            try { _overlay?.RefreshDesktop(); }
            catch (Win32Exception ex) { CrashLog.Write("DisplaySettingsChanged", ex); }
        });
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionUnlock) ScheduleWakeRefresh();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) ScheduleWakeRefresh();
    }

    private void ScheduleWakeRefresh()
    {
        _ = Task.Delay(500).ContinueWith(_ =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (Dispatcher.HasShutdownStarted || _state != RecorderState.Idle) return;
                try { _overlay?.RefreshDesktop(); }
                catch (Win32Exception ex) { CrashLog.Write("WakeRefresh", ex); }
            });
        }, TaskScheduler.Default);
    }

    private static void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e) =>
        CrashLog.Write("Dispatcher", e.Exception);

    private static void OnDomainException(object sender, UnhandledExceptionEventArgs e) =>
        CrashLog.Write("AppDomain", e.ExceptionObject as Exception);

    private static void OnTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        CrashLog.Write("TaskScheduler", e.Exception.GetBaseException());
        e.SetObserved();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _scroll?.Close();
        if (_overlay != null)
        {
            _overlay.SessionCompleted -= SelectionFinished;
            _overlay.EndSession();
            if (PresentationSource.FromVisual(_overlay) != null) _overlay.Close();
        }
        CloseAllPins();
        _tray?.Dispose();
        _menu?.Dispose();
        _icon?.Dispose();
        if (_source is not null)
        {
            if (_activePreset is not null) ReleaseKeys(_activePreset, 3);
            _source.RemoveHook(OnWindowMessage);
            _source.Dispose();
        }
        if (_ownsMutex)
            _mutex!.ReleaseMutex();
        _mutex?.Dispose();
        DispatcherUnhandledException -= OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException -= OnDomainException;
        TaskScheduler.UnobservedTaskException -= OnTaskException;
        base.OnExit(e);
    }
}
