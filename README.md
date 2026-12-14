# Foxhole Preview

受 **EVE-O Preview** 启发的 Foxhole 多开窗口管理器，面向 **Sandboxie** 多开工作流。

每个 Foxhole 客户端都会得到一个独立的、始终浮在游戏上方的**实时预览小窗**（Windows DWM 硬件合成，
几乎不占 CPU），点击即可切换客户端；旁边还有一个管理面板，用来启动/结束沙盘、管理槽位和设置。

```
┌──────────── 管理面板 ────────────┐        ┌── 预览窗 ──┐
│ 1  客户端 1   game1   在线  [预览]│        │ 客户端 1 game1 │
│    无标题 - 记事本               │        ├──────────────┤
│                                  │        │              │
│ 沙盘                             │        │  实时画面     │
│  ● game1   3 个进程  [启动][结束]│        │              │
└──────────────────────────────────┘        └──────────────┘
```

## 功能

- **浮动预览窗**：每个客户端一个无边框置顶窗口，DWM 实时缩略图，可自由拖动/缩放，位置按槽位保存。
- **宿主机 + 沙盘一起管**：沙盘里的 `War.exe` 和宿主机直接启动的 `War.exe` 都会自动发现、预览、可点击切前台。
- **保持宽高比**：预览窗随便拉成什么形状，画面都按游戏比例 letterbox，不会被拉扁。
- **DWM 抓图兜底**：DWM 注册失败（或强制兼容模式）时自动改用 `PrintWindow`/`BitBlt` 抓图，仍能看画面。
- **每客户端自定义热键**：每个槽位可以单独录制组合键（默认 `Ctrl+Alt+F2…F12`），在设置里点一下热键框按下即可。
- **一眼看清所有号**：非当前客户端自动变暗，当前客户端高亮边框；可单独开关某个客户端的预览。
- **点击切换**：左键点预览 = 切到该客户端（最小化时自动还原）；`Ctrl+左键` = 最小化该客户端。
- **悬停放大**：鼠标停留时原地放大 2 倍（倍率可调），移开自动还原。
- **全局热键**：`Ctrl+Alt+F2…F12` 直接切客户端，Home/End 轮换，一整套窗口操作。
- **沙盘管理**：读取 `Sandboxie.ini` 的沙盘列表，一键在指定沙盘里启动/结束 Foxhole；
  通过 `Start.exe /box:x /listpids` 把每个游戏窗口精确对应到它的沙盘。
- **布局记忆**：游戏窗口平铺 + 保存/恢复；预览窗位置、大小、显示状态全部持久化。
- **托盘常驻**：关闭面板不影响预览，`Ctrl+Alt+\` 随时呼出。
- **内置帮助与关于**：面板右上角「关于」或托盘菜单打开——预览窗操作速查、热键表、常见问题、版本与配置文件路径。

## 快速开始

1. 需要 Windows 10/11 x64，以及 [Sandboxie](https://sandboxie-plus.com/)（Classic / Plus 都行）和 .NET 9 桌面运行时。
2. 启动 `FoxholePreview.exe`。首次运行会自动探测：
   - Sandboxie `Start.exe`（从正在运行的 `SbieCtrl`/`SbieSvc` 推断）
   - Steam 路径（注册表 `HKCU\Software\Valve\Steam`）
   - Foxhole 的 `War.exe`（Steam 库 `steamapps\common\Foxhole\War.exe`）
   - `Sandboxie.ini` 里启用的沙盘 → 自动生成槽位
3. 在右侧「沙盘」点 **启动**（或在设置里给每个槽位配好沙盘后点 **启动全部**）。
4. 游戏窗口出现后，预览窗自动出现在屏幕右上角，一个客户端一个。

> 游戏请使用 **窗口化 / 无边框窗口** 模式。独占全屏时 Windows 不会合成缩略图，预览会变黑。

## 预览窗操作

| 操作 | 行为 |
| --- | --- |
| 左键单击 | 切到该客户端（最小化则还原） |
| `Ctrl` + 左键 | 最小化该客户端 |
| 按住左键拖动 | 移动预览窗（松手吸附屏幕边缘/其它预览） |
| 按住右键拖动 | 缩放预览窗（保持宽高比，画面自动留黑边） |
| 拖动标题栏右下角 `◢` | 缩放预览窗 |
| 鼠标悬停 | 原地放大到设定倍率（锚点可调），移开还原 |
| 右键单击 | 菜单：聚焦 / 最小化 / 显示预览 / 移到右上角 / 绑定沙盘 / 重启 / 关闭 |

## 热键

默认组合刻意避开了 Foxhole 的默认键位（数字=武器/表情、`Ctrl+1..4`=换座位、`P` 截图、`H` 呼叫菜单、
`T` 本地语音、`M` 地图、`PgUp/PgDn` 观战、`F1` 玩家列表、`F8` HUD），改用游戏没有绑定的基础键：

| 组合 | 行为 |
| --- | --- |
| `Ctrl+Alt+F2…F7, F9…F12` | 聚焦第 1…10 个槽位（没有对应槽位时按客户端顺序） |
| 槽位自定义热键 | 在设置 →「客户端槽位」里点热键框，按下组合键即可；退格清除 |
| `Ctrl+Alt+Home` / `End` | 上一个 / 下一个客户端 |
| `Ctrl+Alt+Insert` | 显示/隐藏全部预览窗 |
| `Ctrl+Alt+K` | 把所有游戏窗口平铺到主显示器 |
| `Ctrl+Alt+-` | 最小化全部客户端 |
| `Ctrl+Alt+\` | 显示/隐藏管理面板 |

热键可在设置里整体关闭；被其它程序占用时面板日志会提示。

## 沙盘与 Steam

默认启动命令（设置里可改模板）：

```
"F:\sandie\Start.exe" /box:game1 /silent "D:\steam\steam.exe" -applaunch 505460
```

即**在每个沙盘里各跑一个 Steam**，由沙盘内的 Steam 拉起 Foxhole。这样每个客户端是独立的 Steam
会话/账号，互不干扰。可用占位符：`{box}` `{steam}` `{game}` `{appid}`。

「结束沙盘」执行 `Start.exe /box:<box> /terminate`，只影响该沙盘内的进程。

## 设置项

- **预览窗尺寸 / 非激活透明度 / 置顶 / 标题条 / 悬停放大倍率与锚点 / 拖动吸附**
- **保持宽高比**：按游戏客户端画面比例显示，多余区域留黑边
- **抓图兜底**：自动（DWM 注册失败时才用 PrintWindow）/ 强制（兼容模式）/ 关闭
- **刷新频率**：300–1500 ms（默认 500 ms，越小越跟手）
- **切走时最小化**：切到另一个客户端时最小化上一个；槽位标了「优先」的不动
- **隐藏当前预览**：正在操作的客户端不显示预览
- **失去焦点隐藏**：切到其它程序约 1 秒后隐藏全部预览
- **面板置顶 / 沙盘侧栏**
- **客户端槽位**：名称、绑定沙盘、强调色、顺序（= 热键顺序）、启用状态
- **识别进程名**：默认 `War, War-Win64-Shipping, Foxhole`（Foxhole 真正的游戏进程是 `War-Win64-Shipping.exe`，
  `War.exe` 只是启动壳）。支持 `*` / `?` 通配符，例如 `War*`。
- **启动路径与参数模板**

## 工作原理（简述）

- 预览窗是**顶层窗口**，`DwmRegisterThumbnail(预览窗 HWND, 游戏窗口)` 把实时画面合成到窗口里。
  这一点很关键：DWM **不会**往子窗口（HwndHost）里画缩略图，EVE-O Preview 也是每个预览一个顶层窗口。
- 客户端发现：枚举顶层窗口，按进程名匹配（`War.exe`），排除工具窗口/无标题窗口。
  沙盘里的进程和宿主机直接启动的进程一视同仁；对不上任何沙盘的窗口标记为「主机 / 未沙盘」，同样有预览和热键。
- 沙盘归属：`Start.exe /box:<box> /listpids` 拿每个沙盘的 PID 集合，PID → 沙盘 → 槽位，标签和颜色才对得上。
  沙盘扫描不可用时才退化为「按发现顺序分配槽位」。
- 每 500ms 刷新状态，每 2 个周期强制重建一次缩略图（EVE-O 的防黑屏技巧）。
- 缩略图变暗用的是 DWM 缩略图自带的 opacity 属性，不用 `Window.Opacity`
  （分层窗口会让 DWM 缩略图失效）。
- 保持宽高比靠"DWM 目标矩形 letterbox"实现：根据源窗口客户区尺寸算出等比矩形，居中传给
  `DwmUpdateThumbnailProperties`，窗口背景色就是黑边。
- 抓图兜底：`PrintWindow(PW_RENDERFULLCONTENT)` 优先，失败再 `BitBlt`；4 fps，后台线程抓、
  WPF `Image` 显示，标题条会亮起橙色「抓图」标记。

## 同类工具

| 项目 | 说明 |
| --- | --- |
| [Foxhole-MultiBoxer](https://github.com/Tommythebold/Foxhole-MultiBoxer) | 最完整的 Foxhole 多开工具（AHK v2）：Steam 自动登录、沙盘自动配置、workflow、预览窗+多布局、overlay、输入相关热键。我们没做账号密码托管和输入广播。 |
| [Foxhole-Multibox](https://github.com/wowitsafox/Foxhole-Multibox) | 早期 AHK 小脚本，只做按键 `ControlSend` 到 `[#] War` 窗口。 |
| [sandbox-manager](https://github.com/SebastienDuruz/sandbox-manager) | 通用 Sandboxie 多开启动器（C#/Avalonia，SQLite profile），没有游戏预览。 |
| [bifrost](https://github.com/valknarr/bifrost) | EVE Frontier 多开管理器（Rust/Tauri），每角色一个沙盘环境。 |
| [EVE-O Preview](https://github.com/Phrynohyas/eve-o-preview) | 本项目预览架构的蓝本：每客户端一个顶层窗口 + DWM 缩略图。 |

更多实现细节与 EVE-O Preview 的对照见 [DESIGN.md](DESIGN.md)。

## 构建

```powershell
# 依赖框架的单文件 exe（体积小，需要 .NET 9 桌面运行时）
.\build.ps1

# 自包含单文件（体积大，拷贝即用）
.\build.ps1 -SelfContained
```

产物在 `dist\FoxholePreview.exe`。开发时直接 `dotnet run --project src\FoxholePreview`。

## 配置与目录

- 配置：`%APPDATA%\FoxholePreview\settings.json`
  （若 exe 同目录存在 `settings.json`，则优先使用它，实现"绿色版"）
- 日志：面板右下角显示最近一条操作结果

## 注意事项

- 本工具**只做窗口管理**：预览、切换、平铺、启动/结束沙盘。不注入游戏、不模拟键鼠、不读取游戏内存。
- 沙盘多开是否允许取决于游戏与平台条款，请自行确认。
- 独占全屏、部分 HDR/多显卡混合输出环境可能导致缩略图异常且预览无法置顶；切回无边框窗口即可
  （客户端处于独占全屏时，列表会显示「独占全屏」，预览窗标题条会出现红色「全屏」标记）。
- 预览窗是置顶窗口，会盖在所有普通窗口上（EVE-O 的行为）；不想看时按 `Ctrl+Alt+Insert` 全部隐藏。

## 常见问题

**看不到客户端？**

1. Foxhole 的游戏进程叫 `War-Win64-Shipping.exe`（`War.exe` 只是启动壳）。设置 →「热键」→
   「识别进程名」里确认包含 `War-Win64-Shipping`，或者直接写成 `War*`。
2. 游戏必须已经出现过主窗口（登录器/启动器窗口不算）。
3. 用「刷新」按钮强制重扫；沙盘归属依赖 `Start.exe /listpids`，Sandboxie 版本太老时会退化为按顺序分配。

**预览是黑的 / 预览窗被游戏盖住？** 游戏在独占全屏；换成窗口化/无边框窗口。客户端处于独占全屏时，列表会显示
「独占全屏」，预览标题条会有红色「全屏」标记——这是 Windows 合成机制的限制，任何悬浮窗（包括 EVE-O Preview）
都无法盖在独占全屏上。若 DWM 注册失败，标题条会出现橙色「抓图」标记，说明已切到 PrintWindow/BitBlt 兜底（4 fps）。

## 路线图

- [ ] 多套预览布局（MultiBoxer 的"布局下拉"）
- [ ] 多显示器下按显示器记忆预览布局
- [ ] 一键"跟随当前客户端"整组预览换位（EVE-O 的 per-client layout）
- [ ] 预览窗整体移动/等比缩放的编辑模式




