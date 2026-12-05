using SnipRec.Localization;

namespace SnipRec.Tests;

public class L10nTests
{
    [Fact]
    public void AllLabelsSwitchAndRestore()
    {
        var initial = L10n.IsEnglish ? "en" : "zh-CN";
        var labels = typeof(L10n).GetProperties().Where(p => p.PropertyType == typeof(string)).ToArray();
        string[] ReadLabels() => [.. labels.Select(p => (string)p.GetValue(null)!),
            L10n.HotkeyConflict("F1"), L10n.FfmpegExit(42), L10n.WithKey(L10n.Screenshot, "F1")];
        try
        {
            L10n.SetLanguage("zh-CN");
            var chinese = ReadLabels();
            L10n.SetLanguage("en");
            var english = ReadLabels();
            Assert.All(chinese.Concat(english), label => Assert.False(string.IsNullOrWhiteSpace(label)));
            for (int i = 0; i < chinese.Length; i++) Assert.NotEqual(chinese[i], english[i]);
            Assert.Contains("winget install Gyan.FFmpeg", L10n.MissingFfmpeg);
            L10n.SetLanguage("zh-CN");
            Assert.Equal(chinese, ReadLabels());
            Assert.Contains("winget install Gyan.FFmpeg", L10n.MissingFfmpeg);
        }
        finally { L10n.SetLanguage(initial); }
    }
}
