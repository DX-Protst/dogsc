# DogSC for Windows

[DogSC v0.4.3，构建 28](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的非官方 Windows x64 移植版。录屏、剪辑、重开工程与导出均在本机完成。此分支保留上游 Swift 工程，Windows 源码在本目录。当前为未签名测试版，首次正式录制前建议用目标设备试录一小段并回听。

本轮 Mac 基准为 `f57b46968b81fbf4bed287fe6e5ee68eb65639bc`。参见[基准核实与跟进方法](Upstream/README.md)和[后续上游待办](Upstream/tracking/REPORT.md)。新版本差异独立记录。

![Windows 版打开「山野来信」示例工程](preview.png)

## 开始使用

1. 建议使用 Windows 11 x64。解压便携包，保留程序旁的 `models` 文件夹。自包含发行包已带 .NET 8，编译和运行源码另需 .NET 8 SDK。
2. 程序使用外部 FFmpeg。可在 PowerShell 运行 `winget install --id Gyan.FFmpeg --exact`，重新启动程序。也可将同一完整版本的 `ffmpeg.exe` 与 `ffprobe.exe` 放在应用程序旁或 PATH 下。测试版本为 Gyan 9.0.2 full。离线转写需要 `whisper` 滤镜和本地模型，HTML 动效需要 Microsoft Edge WebView2 Runtime。
3. 打开 `DogSC.Windows.exe`，从欢迎页选择「示例项目」，先试着拖时间线、选运镜块、换背景，再按 Ctrl + E 导出。下次启动直接显示录制条，按住 Shift 启动可回欢迎页。也可把视频或 `.dogscwin` 文件拖到可执行文件上。

### 录制

- 用录制条选择屏幕、窗口、区域、设备或摄像头。窗口录制使用 Windows Graphics Capture，区域录制可拖动、缩放和锁定比例。设备模式接收 Windows 能识别的摄像头或采集卡信号，可选择对应的音频输入。受保护内容和最小化窗口可能没有画面。
- 确认声音来源。系统声音默认开启。按需打开麦克风、摄像头、提词器、倒计时、键盘提示。可录 H.264、HEVC 或 ProRes，30 或 60 fps。硬件编码可用性取决于设备、驱动、分辨率和编码格式。
- Ctrl + Shift + F9 停止，Ctrl + Shift + F10 暂停或继续，Ctrl + Alt + M 添加标记。快捷键冲突时用悬浮条。暂停会结束当前片段，继续后自动衔接。
- 停止后在小窗回看、保留、重录或进入编辑。默认保存在「视频」目录的 DogSC 文件夹。每次录制单独建目录，内含原片、分轨、点击和指针数据及 Windows 工程。遇到录制中断，可从「打开」选择 `.recover.json` 尝试恢复已写入的片段。

### 剪辑

- Ctrl + O 打开，Ctrl + I 导入素材。拖入素材库后可预览，I / O 设置素材入点、出点。选择时间线的对象会切换右侧检查器。画布可在「继承全片」与单独调整片段之间切换。
- 空格播放，左右键逐帧，Shift + 左右键步进 5 帧，上下键跳转到相邻剪辑点，F 显示完整时间线，Ctrl + Shift + F 专注预览，Tab 扩大监视器。A 选择、B 刀片、H 抓手、N 吸附，S 切分、Q / W 修剪、D 删除。Ctrl + Z / Y 撤销和重做。按 Ctrl + / 搜索或自定义快捷键。编辑台的标记键可自行指定。
- 用运镜轨调整跟随、定点、缩放和屏幕 3D。可在画面中加入标题、图片、视频、HTML 动效、聚光或模糊。可分别编辑光标、提示键、摄像头、原声、配乐、旁白和交互音效。
- 在字幕页导入 SRT，或用本地多语言模型转写。可以编辑各行和时间、导出 SRT 或把字幕合成到画面。英文翻译和自动找口误都可能出错，建议逐段核对。助手中的本机工具可按静音、重复句、指定词句查找待剪位置。
- Ctrl + S 保存，Ctrl + Shift + S 另存。`.dogscwin` 引用原始素材，请将整个录制目录和外部引用的素材一起保留。移动后若提示缺失，选择对应文件重新关联。正常退出时可选择保存或放弃修改。异常中断后从欢迎页的「恢复未保存的剪辑」打开最近的恢复副本，另存为新工程。导出的视频可以单独分享。工程文件使用 Windows 自己的格式。
- Ctrl + E 导出整片。选中主轨片段或按住 Shift 连选后，Alt + X 只导出选中段。可导出 H.264 或 HEVC MP4，也可单独导出 AAC 音频 M4A。播放预览会按显示尺寸缩放，最终导出使用所选分辨率。可在导出时选「在后台继续」。启用预渲染后，程序会在接通电源、暂停编辑时为至少 10 秒的普通项目准备成片，缓存仅限本会话。请为中间渲染文件和最终成片预留磁盘空间。

## 数据与差异

- 屏幕中可见的敏感内容和所选音源的声音会进入录制。记录指针时保存范围内的坐标、形态、按下状态和时间。可选键盘提示只记录编辑状态和受支持的组合键，不保存键入的文本。提示依赖 Windows 辅助功能，应用未暴露编辑事件时可能缺失。分享工程会包含这些数据。设置和最近项目保存在 `%LOCALAPPDATA%\DogSC\Windows`。
- HTML 模板由隔离的 WebView2 渲染，默认禁用模板脚本和外部资源。仅为自己信任的内容启用脚本。运行命令行导出时保持脚本关闭。
- Windows 使用 WPF、Skia、WASAPI 和 FFmpeg。字体栅格化、视频解码、窗口控件、快捷键与 macOS 存在差异。连接 iPhone / iPad 需要系统可识别的视频输入设备。内置配乐使用本版原创音轨，可以导入自己的音频。
- 设备列表能被识别不代表能稳定录制。各型号麦克风、摄像头、声卡回环、混合缩放多屏、长时间 4K 和第三方模板应在实际设备上分别验证。

## 构建与测试

从源码根目录运行以下命令。编译需要保留同级的 `Resources/Fonts`、`Resources/Support/Soundtrack/Interaction`、`Resources/Support/Soundtrack/FeltKeys.pcm` 和根目录 `LICENSE`。

```powershell
dotnet build Windows/DogSC -c Release -warnaserror
dotnet run --project Windows/Checks -c Release
./Windows/publish.ps1 -WithSpeech
```

`publish.ps1` 默认发布自包含 x64 程序到 `Windows/publish/win-x64`。`-WithSpeech` 下载并校验 [whisper.cpp 多语言 small-q5_1 模型](https://huggingface.co/ggerganov/whisper.cpp)，可用 `-ModelPath 文件路径` 提供已下载的同一模型。省略两项可跳过模型。`-FrameworkDependent` 只适用于已安装 .NET 8 Desktop Runtime 的机器。FFmpeg 需另行提供。

```powershell
# 测试用媒体由程序生成。窗口录制用独立的测试窗口，关闭声音、摄像头和输入采样。
dotnet run --project Windows/Checks -c Release -- --gpu --window --session --html ./checks-out --preview ./checks-out
dotnet run --project Windows/Checks -c Release -- --ui-only --example ./example ./checks-out
# 在空目录生成示例，或从已保存的工程导出成片。已有同名目标时命令行拒绝覆盖。
cd Windows/publish/win-x64
./DogSC.Windows.exe --example ./sample | Out-Null
./DogSC.Windows.exe --export './sample/山野来信 · 相册演示.dogscwin' ./demo.mp4 | Out-Null
```

## 来源与致谢

DogSC 作者及贡献者的 [MIT 许可](../LICENSE) 随应用提供。界面图形、交互音效和算法来自原工程，示例使用[官网源文件](https://github.com/laogou717/dogsc/blob/3345dd2bba9b51e1c031fc47da1c49cc09b695d1/assets/alpine.webp)。内置阿里巴巴普惠体 3.0 见[字体许可](../Resources/Fonts/LICENSE.txt)。NAudio、SkiaSharp、Whisper 等许可见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。WebView2 SDK 许可及第三方声明随应用嵌入。
