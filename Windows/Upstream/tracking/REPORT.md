# 上游更新待办

本表只记录当前移植范围以后的变动。[维护说明](../README.md)介绍如何刷新、补充处理依据、验证和推进基准。

- 当前基准 [v0.4.3（28） · f57b46968b81](https://github.com/laogou717/dogsc/commit/f57b46968b81fbf4bed287fe6e5ee68eb65639bc)
- 检测到的目标 [v0.4.4（29） · 81b45fb3f581](https://github.com/laogou717/dogsc/commit/81b45fb3f5818812ffa73ea0c754b34aabda4469)
- [区间差异](https://github.com/laogou717/dogsc/compare/f57b46968b81fbf4bed287fe6e5ee68eb65639bc...81b45fb3f5818812ffa73ea0c754b34aabda4469) 共 2 次提交，最终涉及 87 个文件。
- 共 15 项，其中 15 项尚未处理完毕。

## 后续任务

### [e087a32755e7](https://github.com/laogou717/dogsc/commit/e087a32755e778acc847fbce23ee3e8435f84188) Add the project library and stabilize editor startup, playback and quit

| 编号 | 模块与文件数 | 状态 | 处理依据与 Windows 提交 |
| --- | --- | --- | --- |
| `e087a32755e7-agent` | AI 助手、CLI 与 MCP（11） | 待评估 |  |
| `e087a32755e7-canvas` | 画布、布局、装饰与场景（6） | 待评估 |  |
| `e087a32755e7-capture` | 录制来源、许可、控制条与录制生命周期（5） | 待评估 |  |
| `e087a32755e7-design` | 主题、图标、控件、字体与动画（6） | 待评估 |  |
| `e087a32755e7-media` | 素材、收藏、分组与导入（28） | 待评估 |  |
| `e087a32755e7-motion` | 运镜、缩放、跟随、3D 与质感（2） | 待评估 |  |
| `e087a32755e7-overlays` | 贴图、标题、HTML 动效和开场（1） | 待评估 |  |
| `e087a32755e7-preview` | 监视器、播放与预渲染（6） | 待评估 |  |
| `e087a32755e7-project` | 项目管理、工程持久化与恢复（33） | 待评估 |  |
| `e087a32755e7-release` | 构建、发行、文档与许可（2） | 待评估 |  |
| `e087a32755e7-render` | 合成、媒体处理与帧调度（2） | 待评估 |  |
| `e087a32755e7-shell` | 主窗口、设置、引导与快捷键（19） | 待评估 |  |
| `e087a32755e7-timeline` | 时间线、选区、修剪与标记（2） | 待评估 |  |

### [81b45fb3f581](https://github.com/laogou717/dogsc/commit/81b45fb3f5818812ffa73ea0c754b34aabda4469) chore&#40;release&#41;: prepare DogSC v0.4.4 &#40;29&#41;

| 编号 | 模块与文件数 | 状态 | 处理依据与 Windows 提交 |
| --- | --- | --- | --- |
| `81b45fb3f581-release` | 构建、发行、文档与许可（2） | 待评估 |  |
| `81b45fb3f581-shell` | 主窗口、设置、引导与快捷键（1） | 待评估 |  |

## Windows 对照位置和检查套件

一处源文件可以影响多个模块。文件位置是排查起点，功能范围需结合实际改动判断。未匹配路径归入人工评估。

| 模块 | 建议核对位置 | 回归套件 |
| --- | --- | --- |
| 录制来源、许可、控制条与录制生命周期 | [ScreenRecording.cs](../../DogSC/ScreenRecording.cs)、[CaptureRun.cs](../../DogSC/Capture/CaptureRun.cs)、[WindowFrames.cs](../../DogSC/Capture/WindowFrames.cs)、[RecorderIsland.cs](../../DogSC/Ui/RecorderIsland.cs)、[RecorderPanels.cs](../../DogSC/Ui/RecorderPanels.cs)、[RecordingSession.cs](../../DogSC/Ui/RecordingSession.cs)、[TargetPicker.cs](../../DogSC/Ui/TargetPicker.cs)、[AreaSelector.cs](../../DogSC/AreaSelector.cs) | desktop、window、session |
| AI 助手、CLI 与 MCP | [AssistantSession.cs](../../DogSC/Agent/AssistantSession.cs)、[ToolCatalog.cs](../../DogSC/Agent/ToolCatalog.cs)、[AssistantMedia.cs](../../DogSC/Agent/AssistantMedia.cs)、[RemoteMedia.cs](../../DogSC/Agent/RemoteMedia.cs)、[RemoteDecode.cs](../../DogSC/Agent/RemoteDecode.cs)、[RemoteImport.cs](../../DogSC/Agent/RemoteImport.cs)、[AssistantCli.cs](../../DogSC/Agent/AssistantCli.cs)、[AssistantBridge.cs](../../DogSC/Agent/AssistantBridge.cs)、[Assistant.cs](../../DogSC/Ui/Assistant.cs)、[AssistantSetup.cs](../../DogSC/Ui/AssistantSetup.cs) | assistant |
| 项目管理、工程持久化与恢复 | [ProjectFile.cs](../../DogSC/Editing/ProjectFile.cs)、[Recordings.cs](../../DogSC/Editing/Recordings.cs)、[RecoveryDraft.cs](../../DogSC/Editing/RecoveryDraft.cs)、[HomeWindow.cs](../../DogSC/Ui/HomeWindow.cs)、[ProjectActions.cs](../../DogSC/Ui/ProjectActions.cs)、[RecordingImport.cs](../../DogSC/Ui/RecordingImport.cs) | bin、shell、preview |
| 素材、收藏、分组与导入 | [MediaIndex.cs](../../DogSC/Editing/MediaIndex.cs)、[MediaCopy.cs](../../DogSC/Editing/MediaCopy.cs)、[MediaShelf.cs](../../DogSC/Ui/MediaShelf.cs)、[MediaOrganization.cs](../../DogSC/Ui/MediaOrganization.cs)、[MediaCards.cs](../../DogSC/Ui/MediaCards.cs)、[Library.cs](../../DogSC/Ui/Library.cs) | bin、preview |
| 时间线、选区、修剪与标记 | [TimelineView.cs](../../DogSC/TimelineView.cs)、[TimelineGestures.cs](../../DogSC/TimelineGestures.cs)、[TimelineRows.cs](../../DogSC/TimelineRows.cs)、[TimelineDrag.cs](../../DogSC/TimelineDrag.cs)、[TimelineMarkers.cs](../../DogSC/TimelineMarkers.cs)、[Movie.cs](../../DogSC/Editing/Movie.cs)、[Selection.cs](../../DogSC/Ui/Selection.cs)、[BatchSelection.cs](../../DogSC/Ui/BatchSelection.cs) | preview |
| 监视器、播放与预渲染 | [Preview.cs](../../DogSC/Preview.cs)、[ComposedPreview.cs](../../DogSC/Ui/ComposedPreview.cs)、[MonitorControls.cs](../../DogSC/Ui/MonitorControls.cs)、[TimelinePreview.cs](../../DogSC/Editing/TimelinePreview.cs)、[PreviewPiece.cs](../../DogSC/Composition/PreviewPiece.cs) | preview、prerender |
| 画布、布局、装饰与场景 | [AppearancePages.cs](../../DogSC/Ui/AppearancePages.cs)、[CanvasInput.cs](../../DogSC/Ui/CanvasInput.cs)、[CanvasArtwork.cs](../../DogSC/Ui/CanvasArtwork.cs)、[ScenePresets.cs](../../DogSC/Ui/ScenePresets.cs)、[StudioInspect.cs](../../DogSC/Ui/StudioInspect.cs)、[CanvasDecor.cs](../../DogSC/Composition/CanvasDecor.cs) | style、composition、preview |
| 运镜、缩放、跟随、3D 与质感 | [CameraPlan.cs](../../DogSC/Editing/CameraPlan.cs)、[SceneCamera.cs](../../DogSC/Composition/SceneCamera.cs)、[ScreenGlass.cs](../../DogSC/Composition/ScreenGlass.cs)、[SpatialGrips.cs](../../DogSC/Ui/SpatialGrips.cs)、[MotionPages.cs](../../DogSC/Ui/MotionPages.cs)、[OpticsPanel.cs](../../DogSC/Ui/OpticsPanel.cs) | motion、optics |
| 贴图、标题、HTML 动效和开场 | [VideoFraming.cs](../../DogSC/Editing/VideoFraming.cs)、[VideoInspector.cs](../../DogSC/Ui/VideoInspector.cs)、[Layers.cs](../../DogSC/Composition/Layers.cs)、[MotionDocument.cs](../../DogSC/Composition/MotionDocument.cs)、[MotionSoundScore.cs](../../DogSC/Editing/MotionSoundScore.cs)、[OpeningRenderer.cs](../../DogSC/Composition/OpeningRenderer.cs)、[StickerTrack.cs](../../DogSC/Composition/StickerTrack.cs)、[TitlePlate.cs](../../DogSC/Editing/TitlePlate.cs)、[TitleInspector.cs](../../DogSC/Ui/TitleInspector.cs)、[HtmlInspector.cs](../../DogSC/Ui/HtmlInspector.cs) | html、opening、titles、assistant |
| 合成、媒体处理与帧调度 | [FrameComposer.cs](../../DogSC/Composition/FrameComposer.cs)、[FramePipeline.cs](../../DogSC/Composition/FramePipeline.cs)、[RenderGraph.cs](../../DogSC/Editing/RenderGraph.cs)、[RenderPlan.cs](../../DogSC/Editing/RenderPlan.cs) | composition、preview |
| 主窗口、设置、引导与快捷键 | [WorkspaceShell.cs](../../DogSC/Ui/WorkspaceShell.cs)、[HomeWindow.cs](../../DogSC/Ui/HomeWindow.cs)、[Studio.cs](../../DogSC/Ui/Studio.cs)、[SettingsWindow.cs](../../DogSC/Ui/SettingsWindow.cs)、[ShortcutMap.cs](../../DogSC/Ui/ShortcutMap.cs)、[EditorLesson.cs](../../DogSC/Ui/EditorLesson.cs)、[MainWindow.xaml](../../DogSC/MainWindow.xaml) | shell、preview |
| 主题、图标、控件、字体与动画 | [Styles.xaml](../../DogSC/Styles.xaml)、[Sky.cs](../../DogSC/Ui/Sky.cs)、[StudioKit.cs](../../DogSC/Ui/StudioKit.cs)、[InkPaths.cs](../../DogSC/Ui/InkPaths.cs)、[FloatingCard.cs](../../DogSC/Ui/FloatingCard.cs) | shell、style |
| 构建、发行、文档与许可 | [DogSC.Windows.csproj](../../DogSC/DogSC.Windows.csproj)、[publish.ps1](../../publish.ps1)、[README.md](../../README.md)、[THIRD-PARTY-NOTICES.txt](../../THIRD-PARTY-NOTICES.txt) | core |

## 后续版本的回归记录

尚未验证此更新。当前 Windows 基准版的回归记录单独保存。

## 每次提交的文件明细

<details><summary>e087a32755e7 · 85 个文件</summary>

| 改动 | 上游文件 | 关联模块 |
| --- | --- | --- |
| M | README.md | release |
| M | Resources/Agent/DogSC-Skill.md | agent |
| A | Resources/Support/FolderArt/Marks/badge-bolt.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-film.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-pico.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-sound.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-spark.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-sun.svg | media、project |
| A | Resources/Support/FolderArt/Marks/badge-tiny.svg | media、project |
| A | Resources/Support/FolderArt/Stickers/camera.webp | media、project |
| A | Resources/Support/FolderArt/Stickers/dog.webp | media、project |
| A | Resources/Support/FolderArt/Stickers/ideas.webp | media、project |
| A | Resources/Support/FolderArt/Stickers/outdoors.webp | media、project |
| A | Resources/Support/FolderArt/Stickers/visor.webp | media、project |
| A | Resources/Support/FolderArt/Stickers/workshop.webp | media、project |
| A | Resources/Support/FolderArt/motifs.json | media、project |
| M | Resources/en.lproj/Localizable.strings | design、shell |
| M | Sources/DogSCAgentProtocol/AgentBridgeEndpoint.swift | agent |
| A | Sources/DogSCAgentProtocol/AgentBridgeRoute.swift | agent |
| M | Sources/DogSCAgentProtocol/AgentToolCatalog.swift | agent |
| M | Sources/DogSCApp/Agent/AgentBridgeServer.swift | agent |
| M | Sources/DogSCApp/Agent/AgentChat.swift | agent |
| A | Sources/DogSCApp/Agent/AgentProjectCommands.swift | agent |
| M | Sources/DogSCApp/Agent/AppSettingsAIPage.swift | agent、shell |
| M | Sources/DogSCApp/Agent/EditorAIInspector.swift | agent |
| M | Sources/DogSCApp/App/AppAboutSettingsView.swift | shell |
| M | Sources/DogSCApp/App/AppIdentity.swift | shell |
| M | Sources/DogSCApp/App/AppModel+CaptureLifecycle.swift | capture、shell |
| M | Sources/DogSCApp/App/AppModel+ProjectCommands.swift | project、shell |
| M | Sources/DogSCApp/App/AppModel.swift | shell |
| M | Sources/DogSCApp/App/AppUpdateController.swift | shell |
| M | Sources/DogSCApp/App/AppUpdateUserDriver.swift | shell |
| M | Sources/DogSCApp/App/DogSCApp.swift | shell |
| M | Sources/DogSCApp/App/DogSCApplicationDelegate.swift | shell |
| M | Sources/DogSCApp/App/UpdateDialog.swift | shell |
| M | Sources/DogSCApp/Capture/RecorderConfigurationViews.swift | capture |
| M | Sources/DogSCApp/Capture/RecorderEditorShortcut.swift | capture |
| M | Sources/DogSCApp/Capture/RecorderViews.swift | capture |
| M | Sources/DogSCApp/DesignSystem/AppLineIcon.swift | design |
| M | Sources/DogSCApp/DesignSystem/AppPageMotion.swift | design、motion |
| M | Sources/DogSCApp/DesignSystem/AppSettingsRows.swift | design |
| M | Sources/DogSCApp/Editor/Canvas/EditorCanvasOverlayQuickControls.swift | canvas、overlays |
| M | Sources/DogSCApp/Editor/Canvas/EditorCanvasRatioSelector.swift | canvas |
| M | Sources/DogSCApp/Editor/Inspector/EditorInspectorSection.swift | canvas |
| M | Sources/DogSCApp/Editor/Inspector/EditorInspectorSwipe.swift | canvas |
| M | Sources/DogSCApp/Editor/Inspector/EditorSettingsOverview.swift | canvas、shell |
| M | Sources/DogSCApp/Editor/Inspector/MotionInspectorViews.swift | canvas、motion |
| M | Sources/DogSCApp/Editor/Library/EditorLibraryPanel.swift | media |
| M | Sources/DogSCApp/Editor/Library/EditorLibraryRail.swift | media |
| M | Sources/DogSCApp/Editor/Library/EditorRecentProjects.swift | media |
| M | Sources/DogSCApp/Editor/Playback/EditorPlaybackController.swift | preview |
| M | Sources/DogSCApp/Editor/Playback/EditorPlaybackInitialFrameWaiter.swift | preview |
| M | Sources/DogSCApp/Editor/Playback/EditorPlaybackPausedFrames.swift | preview |
| M | Sources/DogSCApp/Editor/Playback/EditorPlaybackScrubbing.swift | preview |
| M | Sources/DogSCApp/Editor/Shell/EditorChromeComponents.swift | design、shell |
| M | Sources/DogSCApp/Editor/Shell/EditorMenuBridge.swift | shell |
| M | Sources/DogSCApp/Editor/Shell/EditorSessionContext.swift | shell |
| M | Sources/DogSCApp/Editor/Shell/EditorShortcuts.swift | shell |
| M | Sources/DogSCApp/Editor/Shell/EditorView.swift | shell |
| M | Sources/DogSCApp/Editor/Timeline/EditorTimelineLayout.swift | timeline |
| M | Sources/DogSCApp/Editor/Timeline/EditorTimelineView.swift | timeline |
| M | Sources/DogSCApp/MediaEngine/PlayerSynchronization.swift | preview、render |
| M | Sources/DogSCApp/MediaEngine/SharedPreviewEngine.swift | preview、render |
| M | Sources/DogSCApp/Onboarding/PermissionOnboardingContent.swift | capture、shell |
| M | Sources/DogSCApp/Persistence/ProjectOpening.swift | project |
| M | Sources/DogSCApp/Persistence/ProjectRepository.swift | project |
| M | Sources/DogSCApp/Persistence/ProjectSessionPersistenceController.swift | project |
| M | Sources/DogSCApp/Persistence/ProjectStore+Catalog.swift | project |
| M | Sources/DogSCApp/Persistence/ProjectStore.swift | project |
| M | Sources/DogSCApp/Persistence/ProjectWorkspace.swift | project |
| M | Sources/DogSCApp/Persistence/RecordingProjectEditor.swift | project |
| A | Sources/DogSCApp/ProjectLibrary/FolderArtwork.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/LibraryNavigation.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/LibraryProjectDrag.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/LibrarySelection.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/LibrarySheets.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/LibraryTiles.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/ProjectCreation.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/ProjectLibraryIndex.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/ProjectLibraryWindow.swift | media、project |
| A | Sources/DogSCApp/ProjectLibrary/ProjectTrace.swift | media、project |
| A | Sources/DogSCMCP/InstalledApplication.swift | agent |
| M | Sources/DogSCMCP/main.swift | agent |
| M | Sources/RecorderCore/ProjectMediaModel.swift | media、project |
| M | docs/design-system.md | design、release |

</details>

<details><summary>81b45fb3f581 · 2 个文件</summary>

| 改动 | 上游文件 | 关联模块 |
| --- | --- | --- |
| A | .github/release-notes/v0.4.4.md | release |
| M | Resources/Info.plist | release、shell |

</details>
