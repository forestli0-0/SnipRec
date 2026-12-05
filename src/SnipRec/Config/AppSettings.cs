using SnipRec.Localization;
using System.IO;
using System.Text.Json;

namespace SnipRec.Config;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<HotkeyPreset>))]
internal enum HotkeyPreset { FunctionKeys, AltDigits, ControlShift }

internal sealed record AppSettings
{
    private static readonly string ConfigDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipRec");
    private static readonly string ConfigPath = Path.Combine(ConfigDirectory, "config.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public string? CachedFfmpegPath { get; init; }
    public DateTime? CachedFfmpegWriteTimeUtc { get; init; }
    public string? CachedEncoder { get; init; }
    public bool? CachedDdagrabAvailable { get; init; }

    public string Language
    {
        get;
        init => field = L10n.Normalize(value);
    } = "zh-CN";

    public HotkeyPreset HotkeyPreset { get; init; } = HotkeyPreset.FunctionKeys;
    public string Format { get; init; } = "mp4";
    public int Mp4Fps { get; init; } = 30;
    public int GifFps { get; init; } = 15;
    public bool GifWeChatFriendly { get; init; } = true;
    public int GifMaxDimension
    {
        get;
        init => field = Math.Clamp(value, 320, 1920);
    } = 960;
    public bool CaptureAudio { get; init; }
    public bool CaptureCursor { get; init; } = true;
    public bool AutoCopyToClipboard { get; init; } = true;
    public string ScreenshotOutputDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures", "SnipRec");
    public string OutputDirectory { get; init; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Videos", "SnipRec");

    public static AppSettings Load() => Load(ConfigPath);

    internal static AppSettings Load(string path)
    {
        if (File.Exists(path))
        {
            var json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                ?? throw new JsonException(L10n.InvalidSettings + " " + path);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("hotkeyPreset", out _) &&
                root.TryGetProperty("hotkeyModifiers", out var modifiers) && modifiers.TryGetUInt32(out var value))
                loaded = loaded with { HotkeyPreset = value switch
                {
                    1 => HotkeyPreset.AltDigits,
                    6 => HotkeyPreset.ControlShift,
                    _ => HotkeyPreset.FunctionKeys
                } };
            return loaded;
        }

        var settings = new AppSettings();
        settings.Save(path);
        return settings;
    }

    public void Save() => Save(ConfigPath);

    internal void Save(string path)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, Path.GetRandomFileName());
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
