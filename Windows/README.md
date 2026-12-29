# DogSC for Windows · 技术预览

这是基于 [DogSC v0.4.3 的源码](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 开发的非官方 Windows x64 原型。可以录制一块屏幕或框选区域，按鼠标点击自动运镜，保留一段连续画面并导出 H.264 MP4。上游 macOS 构建不受影响。

![Windows 原型的录制设置与时间线](preview.png)

## 在 Windows 上运行

本机验证环境为 Windows 11 x64、.NET Desktop Runtime 8.0.34、FFmpeg 9.0.2 full build。程序是未签名的预览版。单文件发布依赖 .NET 8 桌面运行时，并调用外部的 `ffmpeg.exe` 和 `ffprobe.exe`。请把两个工具放在程序旁边，或放在 PATH 中的同一个目录下。FFmpeg 需包含 `gdigrab`、`libx264`、`sendcmd`、`crop` 和 `scale`。

如果已有运行环境，直接打开 `DogSC.Windows.exe`。缺少依赖时可在 PowerShell 中按需安装，然后重新打开终端。

```powershell
winget install --id Microsoft.DotNet.DesktopRuntime.8 --exact
winget install --id Gyan.FFmpeg --exact
```

### 录制和剪辑

1. 选择显示器和范围。框选时拖动画框，松开确认，Esc 取消。选择 30 或 60 fps。建议先用 30 fps 录一小段，检查画面和帧率。
2. 选择运镜倍率，默认 1.6×。**开启时会保存录制范围内鼠标按下的位置和时间**，以便录完重新预览。录制前选「关」可禁用点击采集。鼠标指针仍然在原始画面内。程序不记录键入的文字，屏幕上可见的信息会进入视频。
3. 单击「开始录制」。倒计时结束后窗口最小化。用 **Ctrl + Shift + F9** 停止，或从任务栏恢复窗口并单击「停止录制」。若快捷键已被占用，按界面提示使用停止按钮。显示器布局改变时会停止录制并要求重新选范围。
4. 在「视频」库下的 `DogSC` 文件夹中保留原始 MP4。开启运镜时，同名的 `.dogsc.json` 保存点击数据。移动原片时请一起移动这两个文件。只想分享成片时，只需发送导出的视频。
5. 也可以按 Ctrl + O 或拖入 MP4、MOV、M4V。在预览画面上单击可添加一个焦点，Ctrl + Z 撤销手动焦点。按空格播放或暂停，左右键按输出帧率步进。
6. 拖动时间线，按 Q 设置起点、W 设置终点。蓝色部分为保留范围。按 Ctrl + E 另存 H.264 MP4，若源文件有音频，保留首条音轨并编码成 AAC。手动焦点、倍率和裁剪范围仅在当前会话有效，关闭或换片前请先导出。

### 从 Mac 工程读取点击

把整个 `.dogscproject` 目录复制过来，在 Windows 原型里选择该目录中的 `media/screen-0001.mp4` 或 `media/screen-0001.mov`。程序只读同一工程的 `events/pointer.jsonl`，读取原始左右键点击，按时间排序并按上游默认规则删除最后一次停止点击。若 Mac 端停止操作发生在画面外，可能少保留一次有效点击。

该入口不解析 `project.json` 中的编辑结果、外部素材或多轨同步信息。Mac 工程不会被改写。损坏的记录会被跳过，超出 256 MiB 或 10 万次点击的事件文件不会载入。Windows 点击文件的上限为 16 MiB。

## 移植判断

[Package.swift](https://github.com/laogou717/dogsc/blob/f57b469/Package.swift) 声明了 macOS 14 目标和 Sparkle 依赖。上游使用 SwiftUI、AppKit、ScreenCaptureKit、AVFoundation 和 Metal。直接更改编译目标无法得到等价的 Windows 应用。原型用 C# 和 WPF 实现桌面层，把可验证的运镜逻辑单独移植，保留原项目的分组、归一化坐标和弹簧插值规则。

| 环节 | Windows 实现 | 后续验证或工作 |
| --- | --- | --- |
| 录屏 | [ScreenRecording.cs](DogSC/ScreenRecording.cs) 通过 FFmpeg gdigrab 采集物理像素，CPU 编码。录制子进程绑定到 Windows 作业对象 | 4K、高帧率和多屏混合缩放需在更多机器实测。可评估 Windows Graphics Capture、硬件编码和 WASAPI |
| 点击和运镜 | [ZoomPlan.cs](DogSC/ZoomPlan.cs) 参考 [AutoZoomPlanner.swift](https://github.com/laogou717/dogsc/blob/f57b469/Sources/RecorderCore/AutoZoomPlanner.swift) 和 [ZoomAnimation.swift](https://github.com/laogou717/dogsc/blob/f57b469/Sources/RecorderCore/ZoomAnimation.swift)，按时间和空间分组，限制取景边界 | 鼠标轮询可能漏掉非常短的点击，首批编码反馈前的点击也可能遗漏。未跟踪连续移动，缩放结束时机与 Mac 版有差异 |
| 剪辑和预览 | [Preview.cs](DogSC/Preview.cs) 使用 WPF MediaElement，支持一个保留范围和手动焦点 | 预览取决于系统解码器，定位可能有偏差。尚无多段拼接、字幕、画中画、AI 剪辑或工程保存 |
| 导出 | [MediaTools.cs](DogSC/MediaTools.cs) 对同一运镜计划逐帧取样，FFmpeg 动态裁切和缩放，完成后校验尺寸、时长与音轨 | 源平均帧率低于 45 时输出 30 fps，否则 60 fps。按偶数像素取整，最长单段 24 小时，长素材和密集运镜会增加处理时间 |

**录屏只采集画面。** 尚未接入系统声音、麦克风和摄像头。原型直接写普通 MP4，异常断电或强制结束进程可能导致当前录制无法播放。请使用停止按钮或快捷键正常结束。

## 构建与测试

在 Windows x64 上安装 .NET 8 SDK，从仓库或源码压缩包根目录运行。项目只使用 .NET 桌面框架。发布结果不附带 FFmpeg。

```powershell
dotnet build Windows/DogSC -c Release
dotnet run --project Windows/Checks -c Release
dotnet run --project Windows/Checks -c Release -- --window --preview Windows/publish/checks
dotnet publish Windows/DogSC -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o Windows/publish
```

默认测试使用合成视频，检查点击轨道解析、分组与边界、裁剪、单帧导出、音轨、逐帧像素位置、文件保护及取消清理。`--window` 短暂显示并录制专用纯色窗口，检查颜色切换。该测试使用窗口句柄，关闭鼠标采集，不会录制整个桌面。`--preview` 启动 WPF 编辑器，检查播放和快捷键注册，并将界面布局输出到指定目录。

测试覆盖了真实窗口采集和模拟点击驱动的导出，未对用户桌面做实录，也未验证不同 DPI 的实际多屏录制和长时间音画同步。首次使用建议在无敏感信息的区域试录。

## 许可

沿用上游 [MIT 许可](../LICENSE)。图标由上游 `Resources/AppIconMaster.png` 转成 ICO。FFmpeg 和 .NET 由用户环境提供，分别适用各自的许可。
