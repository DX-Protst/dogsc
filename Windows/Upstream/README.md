# 跟进 DogSC 上游

本轮 Windows 移植以 [Mac v0.4.3，构建 28](https://github.com/laogou717/dogsc/commit/f57b46968b81fbf4bed287fe6e5ee68eb65639bc) 为准。上游新增的功能放入[后续待办](tracking/REPORT.md)，不改变本轮验收范围。Windows 使用自己的工程格式，保留保存、重开和继续编辑。Mac 工程文件兼容不在移植范围内。

## 基准从哪里来

| 依据 | 核对结果 |
| --- | --- |
| 首个 Windows 提交 | [954f4b4](https://github.com/DX-Protst/dogsc/commit/954f4b484dfb32f790b38f2afe7e20285ea7a8e8) 的父提交为 `f57b46968b81fbf4bed287fe6e5ee68eb65639bc` |
| 原作者发行标签 | [v0.4.3](https://github.com/laogou717/dogsc/releases/tag/v0.4.3) 的附注标签对象是 `6c37496da25b9842c564641a28120752b62ce454`，解引用得到同一提交 |
| 版本和构建 | [当时的 Info.plist](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/Resources/Info.plist) 分别为 `0.4.3`、`28` |
| Git 文件树 | `b8b3f4d9711ad81f90a1b2026bbfd40588d3e116` |
| 设计与使用指南 | [设计约定](https://github.com/laogou717/dogsc/blob/f57b46968b81fbf4bed287fe6e5ee68eb65639bc/docs/design-system.md) 和 [gh-pages 截图、指南快照](https://github.com/laogou717/dogsc/tree/3345dd2bba9b51e1c031fc47da1c49cc09b695d1) 分属不同分支。若有出入，以当时 Mac 源码为准。 |

[original.json](original.json) 保留最初来源。[baseline.json](baseline.json) 是以后计算差异的起点。锁定起点只说明移植范围，实际完成程度看 [Windows 说明](../README.md) 和 `validation/` 下的回归记录。

## 读取和刷新待办

在完整的 `windows-prototype` Git 工作区内执行以下命令。需要 Git、.NET 8 SDK。源码压缩包可用于编译程序，跟踪工具还需要 Git 历史。

```powershell
dotnet run --project Windows/Upstream -- check
dotnet run --project Windows/Upstream -- test
dotnet run --project Windows/Upstream -- scan
dotnet run --project Windows/Upstream -- status
dotnet run --project Windows/Upstream -- show e087a32755e7-capture
```

- `check` 校验最初父提交、文件树、版本信息、本地已存在的发行标签和映射目标。`test` 只在临时仓库演练扫描、拦截、归档和推进。
- `scan` 按需读取原作者 `laogou717/dogsc` 的 `main`，使用 `.git/dogsc-upstream.git` 下的独立裸仓库，只请求提交、目录树与版本文件。没有切换、合并、重置、推送或执行上游脚本的步骤。首次拉取后本地即可查看 `status` 和 `show`。更换电脑后先执行一次 `scan` 建立缓存。
- 需要固定下一轮范围时，在 `scan` 后传入上游完整提交号。它必须位于基准与原作者当前主线之间。已记录的待办只能沿祖先关系向前扩展。若上游改写历史、版本文件异常或目标回退，工具会停止并保留原记录。
- [tracking/pending.json](tracking/pending.json) 保存每次提交相对第一父提交的路径变更和整个区间的净差异。改名以删、增两条记录表示。合并提交可能与分支提交涉及相同路径。回改不会抹去中间提交。报告包含上游提交和完整差异链接。
- [modules.json](modules.json) 将源文件路径映射到 Windows 代码和检查套件。同一路径可影响多个模块。匹配不到的路径和空提交进入人工评估。编号由提交号前 12 位和模块名组成，重复扫描保留处理意见。更改映射后应重新扫描并核对任务。
- 按需运行，没有后台定时任务。可单独提交 `Windows/Upstream/tracking`，让协作者接手同一份记录。

## 处理下一轮

以下是工作流程示例。先用 `show` 阅读改动和建议位置，再按实际情况填写处理依据。请将 Windows 修改和回归用例提交后再记录完成状态。

```powershell
$task = 'e087a32755e7-capture'
dotnet run --project Windows/Upstream -- show $task
dotnet run --project Windows/Upstream -- mark $task started '正在核对来源选择和录制生命周期'
```

| 状态 | 含义 | 可进入整体验证 |
| --- | --- | --- |
| `pending` | 尚未评估 | 否 |
| `started` | 正在处理 | 否 |
| `blocked` | 记录阻塞条件和复现方法 | 否 |
| `ported` | 已移植，注明 Windows 实现和对应测试 | 是 |
| `covered` | 现有实现已覆盖，说明依据和测试 | 是 |
| `na` | 经核对不适用，填写具体平台差异或排除原因 | 是 |

每条状态记录都关联本地 Windows 提交号。尚未补齐的功能应保留为待处理或受阻。请保留并检查历史记录，避免直接编辑自动生成的状态和报告。

## 分别验证两个版本

```powershell
# 验证当前基准，结果只写入 validation/<基准 SHA>.json
dotnet run --project Windows/Upstream -- verify-current

# 下一轮全部待办处理后，对固定的目标和当前 Windows 代码验证
dotnet run --project Windows/Upstream -- verify
```

两个验证命令都可在最后加本地 Whisper 模型路径，启用实际离线识别。需要可运行 Windows 版的环境、桌面会话、完整 FFmpeg 和 WebView2。回归使用合成媒体、专用测试窗口和模拟助手。涉及录制时会创建测试窗口及短暂注册快捷键。音频设备与摄像头只做枚举。单独的进程声音和长时间压力测试见 [Windows 说明](../README.md)。

`verify-current` 跑当前代码的全部常规套件。`verify` 使用各任务套件的并集，加上基础测试与零警告构建。两者分开存储。测试会记录目标提交、Windows 提交、UTC 时间、各套件结果、通过的检查组数与耗时。完整日志和截图保留在本机 `Windows/checks-out/upstream/`，不随 Git 提交。缺少检查、跳过、构建失败或回归失败都会阻止推进。用户界面、真实设备或供应商账号的专项实测仍需在对应任务的处理依据中说明。

## 推进基准

确认目标版本的测试和人工核对都已完成，再显式执行下列步骤。传入的 SHA 必须与待办中固定的完整目标一致。

```powershell
$reviewed = (Get-Content Windows/Upstream/tracking/pending.json -Raw | ConvertFrom-Json).target.sha
dotnet run --project Windows/Upstream -- advance $reviewed
git diff -- Windows/Upstream
git status --short
```

工具重新计算待办并核对版本，检查各任务的状态与理由、所有相关套件的最新结果、受测提交与当前源码。修改任务结论、追加上游提交或改动受测代码后，需要重新验证。仅提交跟踪记录和说明不会使通过的代码验证失效。

通过后，旧基准、目标、逐项依据和验证结果归档至 `history/<目标 SHA>.json`，随后更新 `baseline.json` 并清空已归档区间的待办。初始来源保留。以上变更仅在工作区写入，需由维护者检查后提交。
