# SnipRec Technical Specification

Target: Ultra-light, Snipaste-like Windows region screen recorder in `.NET 10` (`net10.0-windows`, WPF + WindowsForms for `NotifyIcon`, Per-Monitor V2 DPI aware).

## Architecture & Conventions
- Root: `f:\自制工具\SnipRec`
- Solution: `SnipRec.sln`, Project: `src\SnipRec\SnipRec.csproj`
- Namespace: `SnipRec`
- No main window; starts silently in system tray with single-instance Mutex (`Global\SnipRec_SingleInstance_Mutex`).
- Settings file: `%AppData%\SnipRec\config.json` (JSON via `System.Text.Json`, indented, camelCase).
- Default Global Hotkey: `F2` (configurable).
- Default Output Directory: `%USERPROFILE%\Videos\SnipRec`
- Filename format: `SnipRec_yyyyMMdd_HHmmss.{mp4|gif}`

## Core Modules
1. `Config/AppSettings.cs`:
   - `HotkeyKey` (default `"F2"`), `HotkeyModifiers` (default `0`), `Format` (`"mp4"` or `"gif"`, default `"mp4"`), `Mp4Fps` (default `30`), `GifFps` (default `15`), `CaptureAudio` (default `false`), `CaptureCursor` (default `true`), `AutoCopyToClipboard` (default `true`), `OutputDirectory`.
2. `Native/Win32Api.cs` & `Native/WindowDetector.cs`:
   - `RegisterHotKey`/`UnregisterHotKey` via hidden message-only or WPF `HwndSource` hook.
   - `EnumWindows`, `IsWindowVisible`, `IsIconic`, `GetWindowLong`, `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` for exact window snapping (excluding tool windows, cloaked UWP windows via `DWMWA_CLOAKED`, and SnipRec's own windows).
   - `SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE)` (`0x00000011`) so recording border/capsule are excluded from capture.
   - `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE` for click-through recording border.
3. `UI/SelectionOverlayWindow.xaml(.cs)`:
   - Covers entire virtual screen (`SystemParameters.VirtualScreenLeft/Top/Width/Height` or physical `GetSystemMetrics(SM_XVIRTUALSCREEN..)` mapped cleanly to WPF DIPs with Per-Monitor V2 DPI manifest!).
   - Dark semi-transparent mask (`#7A000000`) with bright cutout for active selection rectangle.
   - Hovering snaps to underlying window rect (cyan/blue Snipaste-like 2px highlight). Clicking snaps/locks that rect; dragging starts manual free selection; dragging corners/edges resizes; dragging inside moves.
   - Keyboard: Arrow keys move by 1px, Shift+Arrow resizes by 1px, `Ctrl+A` selects current monitor, `Enter` or double-click inside selection starts recording, `Esc` or right-click cancels.
   - Dimension badge (`W × H`) above top-left of selection.
   - Compact dark floating toolbar docked below selection (flips above if near bottom edge):
     - Format toggle (`MP4` / `GIF`)
     - FPS toggle (`30` / `60` for MP4, `15` / `24` for GIF)
     - System Audio toggle (disabled in GIF mode)
     - Cursor toggle
     - Record button (`● Rec`) & Cancel (`✕`)
4. `Recording/EncoderProbe.cs`, `Recording/FfmpegRecorder.cs`, `Recording/WasapiAudioRecorder.cs`:
   - Locate `ffmpeg.exe` (next to exe, then `PATH`).
   - Probe GPU H.264 encoders (`h264_nvenc`, `h264_qsv`, `h264_amf`, fallback `libx264`) and `ddagrab` filter availability.
   - Ensure capture width/height are even numbers (`w & ~1`, `h & ~1`, min 16x16) and clamped to virtual screen bounds.
   - Capture strategy:
     - Single-monitor rect + `ddagrab` available: prefer `ddagrab` (or reliable `gdigrab` if `ddagrab` output index mapping / multi-monitor is tricky—prioritize rock-solid accuracy on exact physical pixel rect!). Note: `gdigrab` with `-offset_x`, `-offset_y`, `-video_size`, `-draw_mouse` works reliably across multi-monitor virtual desktop coordinates; `ddagrab` works per-monitor with `output_idx`. Implement clean probe + automatic fallback to `gdigrab` if `ddagrab` fails or spans monitors.
   - Stop gracefully by writing `'q'` to ffmpeg stdin (with timeout fallback).
   - GIF mode: record fast temporary MP4 first, then run 2-pass `palettegen` + `paletteuse=dither=bayer:bayer_scale=3` into target `.gif`, delete temp file.
   - Audio mode (MP4 only): record system audio via `NAudio.Wasapi.WasapiLoopbackCapture` to temp `.wav`, mux with video (`-c:v copy -c:a aac -b:a 192k -shortest`) after video stops, delete temp files.
5. `UI/RecordingBorderWindow.xaml(.cs)` & `UI/RecordingCapsuleWindow.xaml(.cs)`:
   - 2px border drawn strictly OUTSIDE the recording physical rect (no overlap with recorded pixels), click-through, excluded from capture.
   - Compact dark floating capsule docked outside bottom-right/top-right of recording rect: red pulsing dot + `mm:ss` timer + `■ Stop (F2)` + `✕ Cancel`. Also excluded from capture.
6. `UI/ToastNotificationWindow.xaml(.cs)` & Clipboard:
   - On finish: copy file path to clipboard using `Clipboard.SetFileDropList` (on STA UI thread).
   - Show sleek bottom-right dark toast for 3.5s (click to open Explorer selecting the file via `explorer.exe /select,"<path>"`).
