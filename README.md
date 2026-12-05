<div align="center">

# SnipRec

**极简、极速、类 Snipaste 手感的 Windows 截图录屏一体小工具（截图 · 长截图 · 录屏 · 贴图）**

*Ultra-light, Snipaste-inspired all-in-one Screenshot, Region Screen Recorder & Pin utility for Windows.*

[![Build & Test](https://github.com/forestli0-0/SnipRec/actions/workflows/ci.yml/badge.svg)](https://github.com/forestli0-0/SnipRec/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/forestli0-0/SnipRec?color=22C55E)](https://github.com/forestli0-0/SnipRec/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?logo=windows)](https://github.com/forestli0-0/SnipRec)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![License](https://img.shields.io/badge/License-MIT-22C55E)](LICENSE)

[简体中文](#核心特性) · [English](#english-overview)

</div>

---

## 核心特性

- **一气呵成的 `F1 / F2 / F3` 截图录屏一体体验**（托盘支持 3 套热键方案一键切换，可无缝取代 Snipaste 或与之共存）
  - **`F1` 极速截图 & 长截图**：原生 Win32 `BitBlt` 复用缓冲定格双屏，窗口自动吸附（去阴影），像素取色放大镜（按 `C` 复制 `#RRGGBB`），轻量标注（矩形 / 箭头 / 画笔 / 马赛克 / `Ctrl+Z` 撤销），支持**长滚动截图（`L`，自动+手动双模式、自动去固定顶底栏/滚动条、实时预览、`0.5ms/帧` 极速拼接）**，以及**选区原地一键切换录屏**。
  - **`F2` 硬核录屏**：单屏自动启用 **DXGI `ddagrab` + GPU 硬件编码（NVENC / QSV / AMF）显存零拷贝直通**，跨屏/极小选区自动无缝回退；选区外 `2px` 鼠标穿透呼吸红框 + 迷你胶囊条（双重防录入 `WDA_EXCLUDEFROMCAPTURE`）。
  - **`F3` 悬浮贴图**：把截图或剪贴板图片置顶悬浮在屏幕上，支持多贴图、滚轮无级缩放（10%–500%，>200% 自动最近邻像素锐化）、`Ctrl+滚轮` 调透明度、双击/`Esc` 关闭。
- **微信 / 聊天软件友好**：
  - 录完自动保存并**自动将文件写入系统剪贴板**，切到微信 / QQ / 飞书直接 `Ctrl+V` 发送。
  - **微信友好 GIF 模式（默认开启）**：高分屏自动等比缩放 + 128 色高效调色板，超过 `4.8 MB` 自动分档降分辨率/帧率兜底，确保发微信直接内联播放预览。
- **工程级极致性能与可靠性**：
  - 单文件 Release 可执行程序 **< 1 MB**，常驻系统托盘零打扰，支持开机自启、实时切换 **简体中文 / English**。
  - 预热隐藏复用选区层 + **DWM GPU 硬件透明合成（`DwmExtendFrameIntoClientArea`）**，彻底告别 WPF `AllowsTransparency` 的 55 MB/帧 CPU 回读卡顿。
  - Windows **Job Object** 绑定 FFmpeg 子进程（`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`），即使进程被强杀也绝不残留僵尸录屏进程。

---

## 实测性能数据（6400 × 2160 双屏 + RTX 3060 Laptop）

| 维度 | 常规实现 | SnipRec 优化实现 | 实测提升 |
|---|---:|---:|---:|
| **6400×2160 框选拖拽帧率** | `67.7 ms/帧` (~15 FPS，`AllowsTransparency`) | **`6.3 ms/帧`** (**~158 FPS**，DWM GPU 透明合成) | **10.7×**（跑满 165Hz 屏） |
| **热键唤起选区延迟** | ~120 ms（每次重建窗口） | **`1.24 ms`** 中位数（预热隐藏复用 + 0.4ms 窗口快照） | **~100×** |
| **1080p60 录屏 CPU 耗时** | `2.45–2.86 s` / 180 帧（CPU 回拷） | **`0.25 s`** / 180 帧（DXGI `ddagrab` + NVENC 显存直通） | **10×+** |
| **编码器探测冷启动** | 每次启动串行探测 | 结果缓存至 `config.json`（**0 个子进程**，~4 ms） | 零冷启开销 |

---

## 快捷键速查

| 操作 | 默认快捷键 | 说明 |
|---|---|---|
| 截图 | `F1` | 定格屏幕 → 悬停自动吸附窗口 / 拖拽框选 |
| 录屏 / 停止录屏 | `F2` | 实时动态框选 → 再按 `F2` 停止并自动复制文件 |
| 剪贴板贴图 | `F3` | 将剪贴板图片置顶悬浮在屏幕上 |
| 1px 精细调整 | `↑ ↓ ← →` / `Shift + 方向键` | 移动选区 / 调整选区宽高 |
| 全选当前屏 | `Ctrl + A` | 快速框选鼠标所在显示器 |
| 像素取色 | `C`（截图模式） | 复制当前光标处 `#RRGGBB` 色值 |
| 长滚动截图 | `L`（截图锁定后） | 进入长截图模式（手动滚动 / 自动滚动 + 实时预览） |
| 原地贴图 / 保存 / 复制 | `T` / `Ctrl + S` / `Enter` | 截图/长截图确认动作（也可双击选区直接复制） |
| 贴图缩放 / 透明 | `滚轮` / `Ctrl + 滚轮` | 10%–500% 缩放，20%–100% 不透明度 |
| 取消 / 关闭 | `Esc` 或右键 | 退出选区或关闭当前贴图 |

> 可在托盘右键 **快捷键方案** 中一键切换：`F1 / F2 / F3`、`Alt+1 / Alt+2 / Alt+3`、`Ctrl+Shift+A / R / T`。

---

## 安装与运行

### 环境要求
- Windows 10 / 11 (x64)
- [.NET 10 Windows Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- **FFmpeg**（仅录屏需要；**截图 `F1`、长截图 `L` 与贴图 `F3` 无需 FFmpeg**）：
  ```powershell
  winget install Gyan.FFmpeg
  ```
  或将 `ffmpeg.exe` 直接放在 `SnipRec.exe` 同级目录即可自动识别。

### 从源码构建与打包
```powershell
# 编译并运行单元测试
dotnet build SnipRec.sln -c Release -warnaserror
dotnet test SnipRec.sln -c Release --no-build

# 发布单文件可执行程序（< 1 MB）
dotnet publish src/SnipRec/SnipRec.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish
```

---

## English Overview

**SnipRec** is a featherweight (< 1 MB single-file) Windows screenshot, region screen recorder, and image pinning utility built with **.NET 10 + WPF + Win32/DXGI P/Invoke**.

- **All-in-One Workflow (`F1` / `F2` / `F3`)**:
  - **Screenshot & Scroll Capture (`F1`)**: Reusable native Win32 `BitBlt` buffer, automatic DWM window snapping, pixel magnifier & HEX color picker (`C`), crisp annotations (Rectangle, Arrow, Pen, Mosaic, unlimited `Ctrl+Z`), **long scrolling screenshot (`L`, manual + auto-scroll, sticky header/footer & scrollbar resilience, `0.5ms/frame` stitching)**, and 1-click switch from screenshot selection to recording.
  - **Screen Recorder (`F2`)**: Zero-copy **DXGI `ddagrab` + hardware H.264 (`h264_nvenc` / `h264_qsv` / `h264_amf`)** with automatic multi-monitor/small-region fallback, click-through capture-excluded 2px border, optional WASAPI system audio, and **WeChat-Friendly GIF (≤ 5 MB)** progressive compression.
  - **Pin Windows (`F3`)**: Always-on-top floating image pins with smooth zoom (10%–500%), opacity (`Ctrl+Wheel`), and multi-pin management.
- **Engineered for Zero Lag**: Pre-warmed reusable overlay (`1.24 ms` median reopen), DWM GPU hardware transparency (`~158 FPS` drag on 6400×2160 dual-monitor setups), Windows Job Object orphan-process protection, and instant **简体中文 / English** switching from the tray.

## License

Released under the [MIT License](LICENSE).
