using SnipRec.Config;

namespace SnipRec.Tests;

public class AppSettingsTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("SnipRecTests-");
    private string Config => Path.Combine(_directory.FullName, "config.json");

    [Fact]
    public void NewConfigAndEditsRoundTrip()
    {
        var defaults = AppSettings.Load(Config);
        Assert.Equal(HotkeyPreset.FunctionKeys, defaults.HotkeyPreset);
        Assert.Equal("zh-CN", defaults.Language);
        var edited = defaults with { Language = "en", HotkeyPreset = HotkeyPreset.ControlShift,
            CaptureAudio = true, Format = "gif", GifMaxDimension = 1280, OutputDirectory = @"D:\录像" };
        edited.Save(Config);
        Assert.Equal(edited, AppSettings.Load(Config));
    }

    [Theory]
    [InlineData(null, "zh-CN")]
    [InlineData("fr", "zh-CN")]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData(" EN ", "en")]
    public void LanguageIsNormalized(string? input, string expected) =>
        Assert.Equal(expected, new AppSettings { Language = input! }.Language);

    [Theory]
    [InlineData(319, 320)]
    [InlineData(960, 960)]
    [InlineData(1921, 1920)]
    public void GifSizeIsClampedOnLoad(int input, int expected)
    {
        File.WriteAllText(Config, $$"""{"gifMaxDimension":{{input}}}""");
        Assert.Equal(expected, AppSettings.Load(Config).GifMaxDimension);
    }

    [Theory]
    [InlineData(1, "AltDigits")]
    [InlineData(6, "ControlShift")]
    [InlineData(0, "FunctionKeys")]
    public void LegacyModifiersSelectPreset(int modifiers, string expected)
    {
        File.WriteAllText(Config, $$"""{"hotkeyModifiers":{{modifiers}}}""");
        Assert.Equal(expected, AppSettings.Load(Config).HotkeyPreset.ToString());
    }

    public void Dispose() => _directory.Delete(true);
}
