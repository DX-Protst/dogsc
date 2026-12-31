# DogSC for Windows

[DogSC v0.4.3，构建 28](https://github.com/laogou717/dogsc/tree/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 的非官方 Windows x64 移植版。录屏、剪辑、重开工程与导出均在本机完成。此分支保留上游 Swift 工程，Windows 源码在本目录。当前为未签名测试版，首次正式录制前建议用目标设备试录一小段并回听。

本轮 Mac 基准为 `f57b46968b81fbf4bed287fe6e5ee68eb65639bc`。参见[基准核实与跟进方法](Upstream/README.md)和[后续上游待办](Upstream/tracking/REPORT.md)。新版本差异独立记录。

![Windows 版打开「山野来信」示例工程](preview.png)

## 开始使用

1. 建议使用 Windows 11 x64。解压便携包，保留程序旁的 `models` 文件夹。自包含发行包已带 .NET 8，编译和运行源码另需 .NET 8 SDK。
2. 双击 `DogSC.Windows.exe`。如果缺少 FFmpeg，选择「下载并准备」即可。也可以下载[完整 ZIP](https://github.com/GyanD/codexffmpeg/releases/download/9.0.2/ffmpeg-9.0.2-full_build.zip)，在「选择 ZIP…」里打开原包。下载约 258 MB，准备时建议留出 1 GB 空间。程序按[微软 WinGet 清单](https://github.com/microsoft/winget-pkgs/blob/master/manifests/g/Gyan/FFmpeg/9.0.2/Gyan.FFmpeg.installer.yaml)验证 SHA-256，并将工具放在 `%LOCALAPPDATA%\DogSC\Windows\Tools`。日后可从「体验设置 → 通用」重新准备。已有完整版本时可直接使用。
3. 打开 `DogSC.Windows.exe`，从欢迎页选择「示例项目」，先试着拖时间线、选运镜块、换背景，再按 Ctrl + E 导出。下次启动直接显示录制条，按住 Shift 启动可回欢迎页。也可把视频或 `.dogscwin` 文件拖到可执行文件上。

程序依次查找应用旁、当前用户组件目录、PATH 和 WinGet 目录下成对的 `ffmpeg.exe` 与 `ffprobe.exe`。Windows x64 测试版本为 Gyan 9.0.2 full。也可以通过 `winget install --id Gyan.FFmpeg --exact` 安装。HTML 动效需要 Microsoft Edge WebView2 Runtime。

### 录制

- 用录制条选择屏幕、窗口、区域、设备或摄像头。窗口录制使用 Windows Graphics Capture，区域录制可拖动、缩放和锁定比例。设备模式接收 Windows 能识别的摄像头或采集卡信号，可选择对应的音频输入。受保护内容和最小化窗口可能没有画面。
- 确认声音来源。系统声音默认开启。按需打开麦克风、摄像头、提词器、倒计时、键盘提示。窗口录制时可以选择全部系统声音，或只收录窗口所属应用及子进程的声音。应用收音要求 Windows 构建 20348 及以上，同一应用的其他标签页也可能被收录。可录 H.264、HEVC 或 ProRes，30 或 60 fps。硬件编码可用性取决于设备、驱动、分辨率和编码格式。
- Ctrl + Shift + F9 停止，Ctrl + Shift + F10 暂停或继续，Ctrl + Alt + M 添加标记。快捷键冲突时用悬浮条。暂停会结束当前片段，继续后自动衔接。
- 停止后在小窗回看、保留、重录或进入编辑。默认保存在「视频」目录的 DogSC 文件夹。每次录制单独建目录，内含原片、分轨、点击和指针数据及 Windows 工程。遇到录制中断，可从「打开」选择 `.recover.json` 尝试恢复已写入的片段。

### 剪辑

- Ctrl + O 打开，Ctrl + I 导入素材。拖入素材库后可预览，I / O 设置素材入点、出点。选择时间线的对象会切换右侧检查器。画布可在「继承全片」与单独调整片段之间切换。
- 空格播放，左右键逐帧，Shift + 左右键步进 5 帧，上下键跳转到相邻剪辑点，F 显示完整时间线，Ctrl + Shift + F 专注预览，Tab 扩大监视器。A 选择、B 刀片、H 抓手、N 吸附，S 切分、Q / W 修剪、D 删除。Ctrl + Z / Y 撤销和重做。按 Ctrl + / 搜索或自定义快捷键。编辑台的标记键可自行指定。
- 用运镜轨调整跟随、定点、缩放和屏幕 3D。可在画面中加入标题、图片、视频、HTML 动效、聚光或模糊。可分别编辑光标、提示键、摄像头、原声、配乐、旁白和交互音效。
- 视频拖到叠加轨后会等比适配画布。选中片段，在「布局」切换铺满或小窗，在「蒙版」切换矩形、圆角矩形或圆形。放大取景后可拖动网格平移、双击重置。工程含摄像头时，可选「视频在上」或「摄像头在上」，后续添加的视频沿用手动选择。
- 右击主轨或叠加视频选择「分离音频」。可独立剪短、调整音量和淡入淡出，重新关联时按原视频时间找回同步。配乐默认启用「有人说话时自动压低」。原声自适应用完整源文件校准，打开「统一导出响度」后另测一次本次导出范围的混音，目标约 −16 LUFS。短片、近乎静音及峰值很高的内容可能达不到目标。
- 在字幕页导入 SRT，或用本地多语言模型转写。可以编辑各行和时间、导出 SRT 或把字幕合成到画面。英文翻译和自动找口误都可能出错，建议逐段核对。助手中的本机工具可按静音、重复句、指定词句查找待剪位置。
- 逐词识别使用本地 [Whisper.net](https://github.com/sandrohanea/whisper.net/tree/98278acc38ae23590cdfa9859f78f089abae52a7) 与 whisper.cpp。首次使用会从程序解出适用于本机的 x64 CPU 组件。录音和转写无需上传。一个识别单元可能是单字、词组或英文单词。字幕沿用识别时间并结合 10 毫秒音量测量修正停顿，模型可能听错或翻错词。逐词组件无法加载时会尝试用 FFmpeg 的 whisper 滤镜分句。仅选择可信来源的模型文件。
- 助手的口播分析可以按当前成片逐词、逐句和分组停顿检查。启用画面访问时还可比较长停顿中四个原视频画面的变化。候选重说和静音可能包含有意强调、轻声或演示过程，剪切前建议看预览。切换音轨、改动速度或剪切后需要重新分析。
- Ctrl + S 保存，Ctrl + Shift + S 另存。`.dogscwin` 引用原始素材，请将整个录制目录和外部引用的素材一起保留。移动后若提示缺失，选择对应文件重新关联。正常退出时可选择保存或放弃修改。异常中断后从欢迎页的「恢复未保存的剪辑」打开最近的恢复副本，另存为新工程。导出的视频可以单独分享。工程文件使用 Windows 自己的格式。
- Ctrl + E 导出整片。选中主轨片段或按住 Shift 连选后，Alt + X 只导出选中段。可导出 H.264 或 HEVC MP4，也可单独导出 AAC 音频 M4A。播放预览会按显示尺寸缩放，最终导出使用所选分辨率。可在导出时选「在后台继续」。可选中时间线范围预渲染播放。启用后台预渲染后，程序会在接通电源、暂停编辑时准备成片，可在「体验设置 → 编辑与导出」中管理磁盘缓存。请为中间渲染文件和最终成片预留磁盘空间。

### 剪辑助手

打开工程后按 Ctrl + K。在助手设置中可选「本机剪辑工具」，或选择已安装、已登录的 [Codex](https://developers.openai.com/codex/noninteractive)、[Claude Code](https://code.claude.com/docs/en/cli-reference) 或 [Antigravity CLI](https://antigravity.google/docs/cli/headless/)。外部服务的可用模型、额度和数据处理取决于所用账号及客户端版本。发送请求时会把对话、选定附件和工具结果交给所选服务，助手可以直接修改工程。可在助手里撤回本次操作，落盘的素材副本保留。

- 勾选「允许查看画面」后，助手可以按需获取视频帧和预览图。关闭这一项仍可读取时间线、字幕和口播分析结果。手动添加的附件随请求发送。
- 「外部助手」使用标准输入输出 [MCP](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports) 和 Windows 当前用户专用的命名管道。确认后复制连接说明，只提供给信任的客户端。本次工程关闭后连接失效。
- 内置 39 个与 Mac v0.4.3 同名的工具，另有 Windows 文字工具 `title_add`。可以请求按停顿剪口播、加字幕、编排运镜、插入画面、合成音效或生成 HTML 动画。可用 `sound_create` 在本地合成 24 种动作音效和 13 种合成音色。HTML 可内嵌 `dogsc-sound` 和 `dogsc-samples`，也可附上独立音效。
- 导入在线图片或 CC0 音效时，程序先显示直链和来源页，确认后才下载。支持 HTTPS 直链，PNG、JPEG、WebP 或独立 SVG 图片上限 12 MiB，音效上限 64 MiB。SVG 导入后转为透明 PNG。导入音效前请核对来源页的实际许可，工具只能检查提交的 CC0 链接。不会自动下载配乐。
- 下载会检查重定向和[实际连接地址](https://learn.microsoft.com/en-us/dotnet/api/system.net.http.socketshttphandler.connectcallback?view=net-8.0)，拒绝本机和内网目标。素材箱和共享素材库分别保留副本，可按来源及 SHA-256 复用。工程里保存的来源链接去掉查询参数和片段。分享前请检查素材、链接和授权。

## 数据与差异

本次发布为 Windows x64 预发布版。工程使用 `.dogscwin`，可在 Windows 版中保存、重开和编辑，不支持 Mac 工程互读。Mac v0.4.3 的界面与交互仍有差异，尚未完成全部逐项验收。助手的工具名已对应，部分参数、模板处理和结果格式仍有差别。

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

`publish.ps1` 默认发布自包含 x64 程序到 `Windows/publish/win-x64`。`-WithSpeech` 下载并校验 [whisper.cpp 多语言 small-q5_1 模型](https://huggingface.co/ggerganov/whisper.cpp)，可用 `-ModelPath 文件路径` 提供已下载的同一模型。省略两项可跳过模型。`-FrameworkDependent` 只适用于已安装 .NET 8 Desktop Runtime 的机器。应用内提供可选 FFmpeg 准备流程。执行命令行测试前请先准备组件。

```powershell
# 测试用媒体由程序生成。窗口录制用独立的测试窗口，关闭声音、摄像头和输入采样。
dotnet run --project Windows/Checks -c Release -- --gpu --window --session --html ./checks-out --preview ./checks-out
dotnet run --project Windows/Checks -c Release -- --ui-only --example ./example ./checks-out
# 在空目录生成示例，或从已保存的工程导出成片。已有同名目标时命令行拒绝覆盖。
cd Windows/publish/win-x64
./DogSC.Windows.exe --example ./sample | Out-Null
./DogSC.Windows.exe --export './sample/山野来信 · 相册演示.dogscwin' ./demo.mp4 | Out-Null
# 使用随附模型。输入可换为含口播的 .dogscwin 工程，语言可选 auto、zh、en 或 ja。
./DogSC.Windows.exe --transcribe ./voice.mp4 ./voice.srt zh | Out-Null
```

## 来源与致谢

DogSC 作者及贡献者的 [MIT 许可](../LICENSE) 随应用提供。界面图形、交互音效和算法来自原工程，示例使用[官网源文件](https://github.com/laogou717/dogsc/blob/3345dd2bba9b51e1c031fc47da1c49cc09b695d1/assets/alpine.webp)。内置阿里巴巴普惠体 3.0 见[字体许可](../Resources/Fonts/LICENSE.txt)。NAudio、SkiaSharp、Whisper 等许可见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。WebView2 SDK 许可及第三方声明随应用嵌入。
