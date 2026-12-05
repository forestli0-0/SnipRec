namespace SnipRec.Localization;

internal static class L10n
{
    public static bool IsEnglish { get; private set; }
    public static string Normalize(string? language) =>
        string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase) ? "en" : "zh-CN";

    public static void SetLanguage(string language) => IsEnglish = Normalize(language) == "en";

    public static string WithKey(string label, string? key) => key is null ? label : $"{label} ({key})";
    public static string HotkeyConflict(string key) => IsEnglish
        ? $"Could not register {key}. Choose another hotkey preset."
        : $"无法注册快捷键 {key}。请选择其他快捷键方案。";
    public static string FfmpegExit(int code) => IsEnglish ? $"FFmpeg exited with code {code}." : $"FFmpeg 已退出，退出代码为 {code}。";

    public static string Screenshot => IsEnglish ? "Take Screenshot" : "截图";
    public static string StartRecording => IsEnglish ? "Start Recording" : "开始录屏";
    public static string PinClipboard => IsEnglish ? "Pin Clipboard Image" : "剪贴板贴图";
    public static string Reveal => IsEnglish ? "Reveal Last Capture" : "打开上次保存位置";
    public static string Pictures => IsEnglish ? "Open Pictures Folder" : "打开截图目录";
    public static string Videos => IsEnglish ? "Open Videos Folder" : "打开录屏目录";
    public static string AutoCopy => IsEnglish ? "Auto-copy to Clipboard" : "自动复制到剪贴板";
    public static string WeChatGif => IsEnglish ? "WeChat-Friendly GIF (<=5 MB)" : "微信友好 GIF (≤5 MB)";
    public static string Preset => IsEnglish ? "Hotkey Preset" : "快捷键方案";
    public static string Language => IsEnglish ? "Language" : "语言";
    public static string Startup => IsEnglish ? "Start with Windows" : "开机自启动";
    public static string CloseAllPins => IsEnglish ? "Close All Pins" : "关闭全部贴图";
    public static string Exit => IsEnglish ? "Exit" : "退出";
    public static string Recording => IsEnglish ? "Recording..." : "正在录制...";
    public static string Encoding => IsEnglish ? "Encoding..." : "正在导出...";
    public static string AudioOn => IsEnglish ? "Audio On" : "声音 开";
    public static string AudioOff => IsEnglish ? "Audio Off" : "声音 关";
    public static string CursorOn => IsEnglish ? "Cursor On" : "光标 开";
    public static string CursorOff => IsEnglish ? "Cursor Off" : "光标 关";
    public static string Record => IsEnglish ? "Rec" : "录屏";
    public static string RecordButton => IsEnglish ? "● Rec" : "● 录制";
    public static string Cancel => IsEnglish ? "Cancel" : "取消";
    public static string Rect => IsEnglish ? "Rect" : "矩形";
    public static string Arrow => IsEnglish ? "Arrow" : "箭头";
    public static string Pen => IsEnglish ? "Pen" : "画笔";
    public static string Mosaic => IsEnglish ? "Mosaic" : "马赛克";
    public static string Undo => IsEnglish ? "Undo" : "撤销";
    public static string Pin => IsEnglish ? "Pin" : "贴图";
    public static string Save => IsEnglish ? "Save" : "保存";
    public static string Scroll => IsEnglish ? "Scroll" : "长截图";
    public static string ScrollHint => IsEnglish ? "Scroll manually or click Auto." : "手动滚动或点击自动滚动";
    public static string AutoScroll => IsEnglish ? "Auto Scroll" : "自动滚动";
    public static string PauseScroll => IsEnglish ? "Pause" : "停止滚动";
    public static string Scrolling => IsEnglish ? "Auto-scrolling…" : "正在自动滚动…";
    public static string ScrollBottom => IsEnglish ? "No more movement" : "页面已停止移动";
    public static string ScrollLimit => IsEnglish ? "Height limit reached" : "已达到高度上限";
    public static string ScrollMismatch => IsEnglish ? "No overlap. Scroll back slightly." : "未找到重叠区域，请稍微向上回滚";
    public static string ScrollInputFailed => IsEnglish ? "Wheel input unavailable. Scroll manually." : "无法发送滚轮输入，请手动滚动";
    public static string Copy => IsEnglish ? "Copy" : "复制";
    public static string Red => IsEnglish ? "Red" : "红";
    public static string Yellow => IsEnglish ? "Yellow" : "黄";
    public static string Blue => IsEnglish ? "Blue" : "蓝";
    public static string Green => IsEnglish ? "Green" : "绿";
    public static string White => IsEnglish ? "White" : "白";
    public static string AdjustStroke => IsEnglish ? "scroll to adjust" : "滚轮调粗细";
    public static string SwitchToRecord => IsEnglish ? "Switch to recording" : "切换到录屏";
    public static string CopyHex => IsEnglish ? "C: Copy HEX" : "C: 复制色值";
    public static string Copied => IsEnglish ? "Copied!" : "已复制!";
    public static string ClipboardBusy => IsEnglish ? "Clipboard busy" : "剪贴板繁忙";
    public static string Stop => IsEnglish ? "■ Stop" : "■ 停止";
    public static string CopyImage => IsEnglish ? "Copy Image" : "复制图片";
    public static string SaveAsPng => IsEnglish ? "Save As PNG..." : "另存为 PNG...";
    public static string PngImage => IsEnglish ? "PNG image" : "PNG 图片";
    public static string ResetZoom => IsEnglish ? "Reset 100%" : "重置缩放 (100%)";
    public static string ResetOpacity => IsEnglish ? "Reset Opacity" : "重置不透明度";
    public static string ClosePin => IsEnglish ? "Close (Esc)" : "关闭 (Esc)";
    public static string CopiedReveal => IsEnglish ? "Copied to clipboard · Click to reveal" : "已复制到剪贴板 · 点击打开位置";
    public static string SavedReveal => IsEnglish ? "Saved · Click to reveal" : "已保存 · 点击打开位置";
    public static string ScreenshotCopied => IsEnglish ? "Screenshot copied" : "截图已复制";
    public static string ClipboardEmpty => IsEnglish ? "No image on the clipboard." : "剪贴板中没有图片。";
    public static string ClipboardCopyFailed => IsEnglish ? "Clipboard busy. Screenshot could not be copied." : "剪贴板繁忙，未能复制截图。";
    public static string StartupTitle => IsEnglish ? "SnipRec startup" : "SnipRec 启动";
    public static string StartupFailed => IsEnglish ? "Could not start SnipRec." : "无法启动 SnipRec。";
    public static string StartupSettingsFailed => IsEnglish ? "Could not change Windows startup settings." : "无法更改开机自启动设置。";
    public static string SettingsFailed => IsEnglish ? "Could not save settings." : "无法保存设置。";
    public static string SelectionFailed => IsEnglish ? "Could not open selection." : "无法打开选区。";
    public static string RecordingFailed => IsEnglish ? "Recording failed." : "录屏失败。";
    public static string ScreenshotFailed => IsEnglish ? "Screenshot failed." : "截图失败。";
    public static string PinFailed => IsEnglish ? "Could not pin clipboard image." : "无法贴出剪贴板中的图片。";
    public static string SavePinFailed => IsEnglish ? "Could not save pin." : "无法保存贴图。";
    public static string RevealFailed => IsEnglish ? "Could not reveal the file." : "无法打开文件所在位置。";
    public static string OpenFolderFailed => IsEnglish ? "Could not open the output folder." : "无法打开输出目录。";
    public static string MissingFile => IsEnglish ? "File not found" : "找不到文件";
    public static string SelectionTitle => IsEnglish ? "SnipRec selection" : "SnipRec 选区";
    public static string PinTitle => IsEnglish ? "SnipRec Pin" : "SnipRec 贴图";
    public static string InvalidSettings => IsEnglish ? "Expected a settings object in" : "配置文件应包含一个设置对象";
    public static string AlreadyRunning => IsEnglish ? "SnipRec is already running in the tray" : "SnipRec 已在后台运行";
    public static string MissingFfmpeg => IsEnglish ? "Recording needs FFmpeg. Run winget install Gyan.FFmpeg or place ffmpeg.exe next to SnipRec.exe." : "录屏需要 FFmpeg。请运行 winget install Gyan.FFmpeg，或将 ffmpeg.exe 放在 SnipRec.exe 旁边。";
    public static string NoEncoder => IsEnglish ? "No working H.264 encoder." : "没有可用的 H.264 编码器。";
    public static string LaunchFailed => IsEnglish ? "Could not launch FFmpeg." : "无法启动 FFmpeg。";
    public static string StopTimeout => IsEnglish ? "FFmpeg did not stop within eight seconds." : "FFmpeg 未在八秒内停止。";
    public static string CaptureStopped => IsEnglish ? "FFmpeg stopped capturing unexpectedly." : "FFmpeg 意外停止了录制。";
    public static string GifTooLarge => IsEnglish ? "Clip exceeds the GIF size limit even at minimum resolution." : "即使使用最低分辨率，GIF 仍超出大小限制。";
}
