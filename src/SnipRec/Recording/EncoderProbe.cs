using SnipRec.Localization;
using System.Diagnostics;
using System.IO;
using SnipRec.Config;

namespace SnipRec.Recording;

internal sealed record EncoderProbe(string Executable, DateTime WriteTimeUtc, string Encoder, bool DdagrabAvailable)
{
    private static readonly string[] Candidates = ["h264_nvenc", "h264_qsv", "h264_amf", "libx264"];

    public string[] VideoArguments(bool direct = false)
    {
        string[] tuning = Encoder switch
        {
            "h264_nvenc" => ["-preset", "p3", "-tune", "ll", "-rc", "vbr", "-cq", "22", "-profile:v", "high"],
            "h264_qsv" => ["-preset", "veryfast"],
            "h264_amf" => ["-quality", "speed"],
            _ => ["-preset", "ultrafast", "-crf", "20"]
        };
        return ["-c:v", Encoder, .. tuning, "-pix_fmt", direct ? "d3d11" : "yuv420p", "-movflags", "+faststart"];
    }

    public static async Task<EncoderProbe> ProbeAsync(AppSettings settings)
    {
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Prepend(AppContext.BaseDirectory);
        var executable = directories.Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.Combine(p.Trim().Trim('"'), "ffmpeg.exe")).FirstOrDefault(File.Exists)
            ?? throw new RecordingException(() => L10n.MissingFfmpeg);
        executable = Path.GetFullPath(executable);
        var timestamp = File.GetLastWriteTimeUtc(executable);
        if (string.Equals(executable, settings.CachedFfmpegPath, StringComparison.OrdinalIgnoreCase)
            && timestamp == settings.CachedFfmpegWriteTimeUtc && Candidates.Contains(settings.CachedEncoder)
            && settings.CachedDdagrabAvailable is bool available)
            return new(executable, timestamp, settings.CachedEncoder!, available);

        async Task<bool> TestAsync(string name)
        {
            var candidate = new EncoderProbe(executable, timestamp, name, false);
            using var test = new FfmpegProcess(executable, ["-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "color=c=black:s=256x256:d=0.04", "-frames:v", "1",
                .. candidate.VideoArguments(), "-f", "null", "-"]);
            try
            {
                await test.Completion.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
                test.CheckSuccess();
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                Trace.WriteLine($"{name}: {ex.Message}");
                return false;
            }
        }

        using var filters = new FfmpegProcess(executable, ["-hide_banner", "-filters"], readOutput: true);
        var results = await Task.WhenAll(Candidates.Select(TestAsync)).ConfigureAwait(false);
        await filters.Completion.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
        filters.CheckSuccess();
        var best = Array.IndexOf(results, true);
        if (best < 0) throw new RecordingException(() => L10n.NoEncoder);
        return new(executable, timestamp, Candidates[best], filters.Output.Contains(" ddagrab ", StringComparison.Ordinal));
    }
}
