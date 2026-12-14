# 设计说明 / EVE-O Preview 对照

本文记录重构依据：我们读了 [Phrynohyas/eve-o-preview](https://github.com/Phrynohyas/eve-o-preview)
的源码，并做了针对性实验，然后按它的架构重写了预览部分。

## 关键结论：DWM 缩略图必须挂在顶层窗口上

初版把缩略图注册到 WPF `HwndHost` 创建的子窗口上，结果缩略图不渲染，窗口"漏"出后面的桌面内容。

对照实验（`thumbtest`，480×270 无边框置顶窗口，源为记事本）：

| destination | 结果 |
| --- | --- |
| 独立顶层窗口自身 HWND | ✅ 实时画面正常 |
| `HwndHost` 子窗口 | ❌ 不绘制，显示为透明洞 |

EVE-O Preview 的 `LiveThumbnailView` 正是每个预览一个 `Form`，注册到 `this.Handle`；
标签和高亮由独立的 `ThumbnailOverlay` 顶层窗口负责。

因此现在每个客户端一个 `PreviewWindow`（顶层、无边框、`WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE`、置顶），
缩略图目标矩形 = 标题条以下的客户区。

## EVE-O Preview 的实现要点（源码笔记）

| 主题 | 他们的做法 | 我们的对应实现 |
| --- | --- | --- |
| 预览载体 | 每客户端一个 `ThumbnailView : Form`，`WS_EX_TOOLWINDOW`，无边框/可选边框 | `Preview/PreviewWindow`（WPF 顶层窗口） |
| 缩略图 | `DwmRegisterThumbnail(form.Handle, client)` + `DWM_TNP_SOURCECLIENTAREAONLY` | `Interop/DwmThumbnail` |
| 标签/高亮 | 独立透明 overlay 窗口；高亮靠缩小缩略图矩形露出背景色 | 标题条放在缩略图矩形之外；边框用窗口背景色 |
| 客户端识别 | `Process.GetProcesses()` 按进程名（`ExeFile`）+ `MainWindowHandle`；标题当客户端 ID | 枚举窗口 + 进程名匹配；槽位（沙盘）作 ID |
| 刷新 | 500ms（300–1000 可调）；每 2 个周期重建缩略图 | 500ms；每 2 个 tick 强制重建 |
| 变暗 | `Form.Opacity`（分层窗口） | DWM 缩略图 opacity 属性（避免分层窗口失效） |
| 激活 | `SetForegroundWindow`，最小化则 `ShowWindowAsync(SW_RESTORE)` | 同上 + `AttachThreadInput` 解锁前台 |
| 悬停放大 | 原地改变窗口大小，9 种锚点，倍率 2–10 | 原地放大，锚点 NW，倍率 1.5–4 |
| 移动/缩放预览 | 自定义鼠标模式：左键拖动移动；右键/左右同按缩放 | 左键拖动移动；右键拖动缩放 |
| 布局 | 每个客户端位置按标题存 JSON；吸附对齐；延迟 2 周期存盘 | 每个槽位存 `PreviewLayout`；12px 吸附 |
| 热键 | 每客户端一个可配热键，`RegisterHotKey` + `IMessageFilter` | 每槽位可录制热键（`RegisterHotKey`，捕获时临时注销）；留空用 `Ctrl+Alt+F2…F12`，宿主机客户端按顺序兜底 |
| 客户端身份 | 窗口标题（EVE 标题带角色名） | 槽位（沙盘）优先，其次是顺序；宿主机进程标记为「主机」 |
| UI 风格 | WinForms 默认控件 | WPF 默认控件（系统主题），简单布局 |
| 关焦点隐藏 | `HideThumbnailsOnLostFocus`，延迟 2 个周期 | `HidePreviewOnLostFocus`，2 个 tick ≈ 1s |
| 兼容模式 | DWM 不可用时 `BitBlt` 抓静态图（`StaticThumbnailView`） | 自动/强制/关闭三档；`PrintWindow` 优先，失败再 `BitBlt`，4 fps |
| 宽高比 | 直接拉伸到目标矩形 | 按源客户区等比计算 letterbox 目标矩形，多余区域留黑边 |
| 单实例 | Mutex | 暂未实现 |

## 竞品调研（2026-12）

在做这两个功能前，先确认了社区已有方案：

- **Tommythebold/Foxhole-MultiBoxer**（AHK v2，持续更新）——功能最全的直接竞品：
  Steam 自动登录（凭据管理器）、自动创建/清理沙盘、workflow 链、每槽位 DWM 预览窗、
  多套布局、预览编辑模式（整体移动/等比缩放/吸附）、窗口与状态 overlay、热键含切槽/上一个号。
  它的预览同样是"每槽位一个顶层 GUI + `DwmRegisterThumbnail`"，直接拉伸不保宽高比，也没有抓图兜底。
  它还有输入类功能（AutoWalk、VSpam、按键广播），本项目刻意不做。
- **wowitsafox/Foxhole-Multibox**——早期 AHK 脚本，只做 `ControlSend` 到 `[#] War` 窗口。
- **SebastienDuruz/sandbox-manager**——通用 Sandboxie 多开启动器（C#/Avalonia/SQLite），无游戏预览。
- **valknarr/bifrost**——EVE Frontier 多角色沙盘管理器（Rust/Tauri），思路同源。
- **EVE-O Preview**——预览架构蓝本。

结论：Foxhole 专用工具存在，但"预览保宽高比 + DWM 失效兜底"目前没人做；这两点作为差异化实现。

## 本项目结构

```
src/FoxholePreview/
  App.xaml(.cs)                入口、设置加载、全局异常
  MainWindow.xaml(.cs)         管理面板：客户端列表 + 沙盘启动 + 托盘 + 热键
  SettingsWindow.xaml(.cs)     设置
  Theme/Dark.xaml              深色主题（无第三方依赖）
  Model/AppSettings.cs         配置（JSON，%APPDATA%\FoxholePreview\settings.json）
  Model/ClientTile.cs          一个运行中的客户端（窗口/PID/槽位/前台状态）
  Model/SandboxStatus.cs       沙盘运行状态
  Services/ClientManager.cs    窗口发现、PID→沙盘绑定、聚焦/轮换/平铺/布局
  Services/PreviewManager.cs   预览窗生命周期、位置记忆、吸附、缩放、可见性
  Preview/PreviewWindow.xaml   单个浮动预览窗（DWM 缩略图 + 鼠标交互）
  Interop/DwmThumbnail.cs      DWM 缩略图封装（注册/更新/注销）
  Interop/SandboxieService.cs  Sandboxie.ini、Start.exe 启动/结束/listpids、路径探测
  Interop/WindowScanner.cs     EnumWindows + 进程名过滤
  Interop/WindowActions.cs     聚焦/最小化/移动/工作区
  Interop/GlobalHotkeys.cs     消息窗口 + RegisterHotKey
  Interop/NativeMethods.cs     全部 P/Invoke
```

## 为什么不用 WinForms

EVE-O 是 WinForms；WPF 的 `WindowChrome` 足以做无边框面板，且主题、列表、菜单的定制成本更低。
预览窗不使用 `Window.Opacity`、`AllowsTransparency`，保持非分层窗口，DWM 缩略图才稳定。

## 已知限制

- DWM 缩略图对独占全屏无效（这是 Windows 的合成机制，不是本程序的问题）。
- 缩略图按目标矩形拉伸，没有保持宽高比（Foxhole 16:9 时通常无感）。
- 预览窗是顶层窗口，会盖住普通窗口；需要时用 `Ctrl+Alt+Insert` 隐藏。
- 槽位与沙盘的对应依赖 `Start.exe /listpids`；如果 Sandboxie 版本不支持该参数，
  会退化为"按发现顺序分配槽位"，可在右键菜单里手动绑定。




