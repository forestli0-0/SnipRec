using SnipRec.Localization;
using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.Text.RegularExpressions;
using SnipRec.Config;
using SnipRec.Native;

namespace SnipRec.Recording;

internal sealed class FfmpegRecorder : IDisposable
{
    private readonly AppSettings _settings;
    private readonly EncoderProbe _encoder;
    private readonly string _video;
    private readonly string? _wave;
    private readonly string _output;
    private FfmpegProcess _capture = null!;
    private WasapiAudioRecorder? _audio;
    private bool _saved, _disposed;

    public Task CaptureExited => _capture.Completion;

    internal string CaptureBackend { get; private set; } = "gdigrab";

    public static async Task<FfmpegRecorder> StartAsync(PhysicalRect rect, AppSettings settings,
        EncoderProbe encoder, CancellationToken token = default)
    {
        if (rect.Width < 160 || rect.Height < 64) encoder = encoder with { Encoder = "libx264" };
        var recorder = await Task.Run(() => new FfmpegRecorder(settings, encoder), token).ConfigureAwait(false);
        try
        {
            await Task.Run(() => recorder.StartCaptureAsync(rect, token), token).ConfigureAwait(false);
            return recorder;
        }
        catch
        {
            recorder.Dispose();
            throw;
        }
    }

    private FfmpegRecorder(AppSettings settings, EncoderProbe encoder)
    {
        _settings = settings;
        _encoder = encoder;
        bool gif = settings.Format == "gif";
        var directory = Directory.CreateDirectory(settings.OutputDirectory).FullName;
        var temp = Path.Combine(directory, $".SnipRec_{Guid.NewGuid():N}");
        _output = ReserveOutput(directory, gif ? "gif" : "mp4");
        _wave = !gif && settings.CaptureAudio ? temp + ".wav" : null;
        _video = gif || _wave != null ? temp + ".mp4" : _output;
    }

    private async Task StartCaptureAsync(PhysicalRect rect, CancellationToken token)
    {
        int fps = _settings.Format == "gif" ? _settings.GifFps : _settings.Mp4Fps;
        string size = $"{Number(rect.Width)}x{Number(rect.Height)}";
        string mouse = _settings.CaptureCursor ? "1" : "0";
        var output = _encoder.DdagrabAvailable ? DxgiMonitorMapper.Find(rect) : null;
        if (output != null)
        {
            bool direct = _encoder.Encoder == "h264_nvenc";
            string filter = FormattableString.Invariant($"ddagrab=output_idx={output.Index}:framerate={fps}:offset_x={rect.X - output.Bounds.X}:offset_y={rect.Y - output.Bounds.Y}:video_size={size}:draw_mouse={mouse}");
            if (!direct) filter += ",hwdownload,format=bgra";
            try
            {
                await StartInputAsync(["-init_hw_device", $"d3d11va=cap:{Number(output.Adapter)}", "-filter_hw_device", "cap",
                    "-filter_complex", filter], direct, token).ConfigureAwait(false);
                CaptureBackend = direct ? "ddagrab/d3d11" : "ddagrab/hwdownload";
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                Trace.WriteLine($"DXGI capture failed, retrying with GDI: {ex.Message}");
                _capture?.Dispose();
                _capture = null!;
                CloseAudio();
            }
        }
        if (_capture == null)
            await StartInputAsync(["-f", "gdigrab", "-framerate", Number(fps), "-offset_x", Number(rect.X),
                "-offset_y", Number(rect.Y), "-video_size", size, "-draw_mouse", mouse, "-i", "desktop"],
                false, token).ConfigureAwait(false);
    }

    private async Task StartInputAsync(string[] input, bool direct, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_wave != null) _audio = new WasapiAudioRecorder(_wave);
        _capture = new FfmpegProcess(_encoder.Executable, ["-hide_banner", "-loglevel", "warning",
            "-abort_on", "empty_output", "-stats_period", "0.05", "-progress", "pipe:1", "-y",
            .. input, .. _encoder.VideoArguments(direct), _video], progress: true);
        var ready = await Task.WhenAny(_capture.FirstFrame, _capture.Completion)
            .WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
        if (ready == _capture.Completion) CheckCaptureExit();
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string ReserveOutput(string directory, string format)
    {
        string stem = DateTime.Now.ToString("'SnipRec_'yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        for (int i = 0; ; i++)
        {
            var path = Path.Combine(directory, (i == 0 ? stem : $"{stem}_{i}") + "." + format);
            try { using var file = File.Open(path, FileMode.CreateNew); return path; }
            catch (IOException) when (File.Exists(path)) { }
        }
    }

    public void CheckCaptureExit()
    {
        _capture.CheckSuccess();
        throw new IOException(L10n.CaptureStopped);
    }

    // The caller owns the session until StopAsync finishes. Disposing an unfinished session cancels it.
    public async Task<string> StopAsync(CancellationToken token = default)
    {
        try { return await FinishAsync(token).ConfigureAwait(false); }
        finally { Dispose(); }
    }

    private async Task<string> FinishAsync(CancellationToken token)
    {
        var stopping = _capture.StopAsync(token);
        bool hasAudio;
        try { hasAudio = CloseAudio(); }
        finally { await stopping.ConfigureAwait(false); }
        token.ThrowIfCancellationRequested();
        if (_settings.Format == "gif")
        {
            await ExportGifAsync(token).ConfigureAwait(false);
        }
        else if (hasAudio)
        {
            await ConvertAsync(["-i", _video, "-i", _wave!, "-c:v", "copy", "-c:a", "aac",
                "-b:a", "192k", "-shortest", "-movflags", "+faststart"], token).ConfigureAwait(false);
        }
        else if (_wave != null)
            File.Move(_video, _output, overwrite: true);

        token.ThrowIfCancellationRequested();
        _saved = true;
        return _output;
    }

    private async Task ExportGifAsync(CancellationToken token)
    {
        const long byteLimit = 4_800_000;
        int maxDim = _settings.GifMaxDimension;
        int gifFps = _settings.GifFps;
        (int Dimension, int Fps, int Colors, string Dither)[] tiers =
        [
            (maxDim, gifFps, 128, "bayer:bayer_scale=5"),
            (Math.Min(maxDim, 720), Math.Min(gifFps, 12), 96, "none"),
            (Math.Min(maxDim, 540), Math.Min(gifFps, 10), 64, "none"),
            (Math.Min(maxDim, 420), Math.Min(gifFps, 8), 48, "none")
        ];
        int first = 0;
        if (_settings.GifWeChatFriendly)
        {
            // Read the MP4 header using the same binary, even in installations without ffprobe.
            using var info = new FfmpegProcess(_encoder.Executable, ["-hide_banner", "-i", _video,
                "-map", "0:v:0", "-c", "copy", "-frames:v", "0", "-f", "null", "-"]);
            await info.Completion.WaitAsync(token).ConfigureAwait(false);
            var duration = Regex.Match(info.Diagnostic, @"Duration: (\d+):(\d+):([\d.]+)");
            var dims = Regex.Match(info.Diagnostic, @"Video:[^\r\n]*?\b(\d{1,5})x(\d{1,5})\b");
            if (duration.Success && dims.Success)
            {
                double seconds = int.Parse(duration.Groups[1].Value) * 3600 + int.Parse(duration.Groups[2].Value) * 60
                    + double.Parse(duration.Groups[3].Value, CultureInfo.InvariantCulture);
                int w = int.Parse(dims.Groups[1].Value), h = int.Parse(dims.Groups[2].Value);
                while (first < tiers.Length - 1)
                {
                    var t = tiers[first];
                    double scale = Math.Min(1, (double)t.Dimension / Math.Max(w, h));
                    // Conservative starting estimate for delta-compressed desktop frames.
                    if (seconds * t.Fps * w * h * scale * scale * 0.08 <= byteLimit) break;
                    first++;
                }
            }
        }
        var tier = tiers[first];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            string dim = Number(tier.Dimension);
            string filter = $"fps={Number(tier.Fps)},scale='min({dim},iw)':'min({dim},ih)':force_original_aspect_ratio=decrease:flags=bicubic," +
                $"split[s0][s1];[s0]palettegen=max_colors={Number(tier.Colors)}:stats_mode=diff[p];" +
                $"[s1][p]paletteuse=dither={tier.Dither}:diff_mode=rectangle";
            await ConvertAsync(["-i", _video, "-filter_complex", filter, "-threads", "0", "-loop", "0"], token).ConfigureAwait(false);
            if (!_settings.GifWeChatFriendly || new FileInfo(_output).Length <= byteLimit) return;
            if (++first < tiers.Length) tier = tiers[first];
            else if (tier.Dimension > 32 || tier.Fps > 1)
                tier = (Math.Max(32, tier.Dimension / 2), Math.Max(1, tier.Fps / 2), 16, "none");
            else throw new IOException(L10n.GifTooLarge);
        }
    }

    private async Task ConvertAsync(string[] arguments, CancellationToken token)
    {
        using var process = new FfmpegProcess(_encoder.Executable,
            ["-hide_banner", "-loglevel", "error", "-y", .. arguments, _output]);
        await process.Completion.WaitAsync(token).ConfigureAwait(false);
        process.CheckSuccess();
    }

    private bool CloseAudio()
    {
        var audio = _audio;
        _audio = null;
        if (audio == null) return false;
        audio.Dispose();
        return audio.HasSamples;
    }

    private void DeleteFiles()
    {
        if (!_saved) File.Delete(_output);
        if (_video != _output) File.Delete(_video);
        if (_wave != null) File.Delete(_wave);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _capture?.Dispose(); }
        finally
        {
            try { CloseAudio(); }
            finally { DeleteFiles(); }
        }
    }
}
