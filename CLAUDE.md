# 项目规则（TodayPanel / 今日日程）

## 版权与发布检查

- 公开署名使用 PanAi-cpu。发布前核对 COPYRIGHT.txt、README 和 Directory.Build.props 的署名、年份及权利范围。未经权利人明确决定，不新增或变更项目授权条款。
- 引入外部代码、图标、字体、图片、音频或 AI 辅助素材前，记录来源、版本、权利人及允许使用和再分发的依据。保留必要的署名、许可原文和修改记录。来源或授权不明的素材不随包发布。
- 参考其他产品时自行设计实现和图形，避免复制品牌标识、原图、代码和专有文案。保留原创设计稿、修改记录与贡献授权证明。
- 自包含安装包和便携包须包含项目版权说明、实际打包版本对应的运行时许可和第三方声明。发布前解包核对，不能仅凭“无第三方 NuGet 依赖”跳过检查。

> 1.2 预览补充：详细层默认 DayView；日时间轴拖动改变开始时间，今日列表拖动仍只调整顺序。DayView 编辑/拖动参与面板收起保护，隐藏时取消捕获并清理视觉。新增界面使用主题资源，不使用 emoji 图标。

> 适用于所有在本项目中工作的人/智能体。**每次会话先读本文件**；功能与交互的权威说明在 `README.md`，
> v1 的架构细节、环境坑与测试方法在 `HANDOFF.md`。修改或新增任何内容都要在本规则的基础上做。

## 1. 项目是什么

主屏左上角不可见热区（停留 2 秒）唤起「今日层」下拉面板的 Windows 桌面常驻工具：C# / .NET 8 / WPF，
单工程 `TodayPanel.csproj`、单进程、中文界面、纯本地。零轮询（全局输入只走 `WH_MOUSE_LL` 钩子）、空闲 0 CPU、
唤起首帧 <200ms、专用工作集目标 <40MB（当前刚启动约 30MB；收起后回收工作集约 8–13MB）。

## 2. 硬性红线（任何改动都不许破坏）

1. **不引入第三方依赖**：不加 NuGet 包 / 框架 / UI 库 / 网络库 / WebView。只用 BCL + WPF + P/Invoke。
2. **不联网、无登录、无遥测**；数据只写 `%LOCALAPPDATA%\TodayPanel\`（`tasks.json` / `tasks.json.bak` /
   `tasks.corrupt-*.json` / `settings.json` / `diag.log`）。
3. **零轮询**：不得新增周期轮询；计时器只在热区计时、动画、面板可见期间（时钟/当前时间线）运行，隐藏即停。
   任何后台线程/定时器都要能在空闲时完全静止（空闲 CPU 必须仍为 0%）。
4. **唤起与隐藏**：面板启动时预热、隐藏不销毁；`ShowPanel()` 只做显示+激活；不要走"新建窗口/重建界面"。
5. **唤起体验与收起规则**（见 `README.md`）：快速划过不触发、停留 `dwellMs` 触发、指针顶在 `(0,0)` 角落也能触发
   （`InZone` 容差 + 计时期间按实际光标复核）、移出 300ms 收起、点面板外/失焦立即收起（`_showAge<300ms` 瞬时失活
   只做宽限，`_deactCheckTimer` 复核后仍失焦则收起）、Esc 收起、主动收起归还焦点、`_awaitingReenter` 处理面板缩小后的
   "假移出"、`IsTyping` 或 `IsDragging` 时不移出收起；手动收起（Esc/点外/托盘）时若指针仍在判定区，必须先离开再进入才重新计时；
   跨 00:00 时若正在输入/拖动要推迟换日；锁屏/解锁/唤醒后 `ResetState` 复位热区。
6. **存储**：
   - `TaskStore.SaveNow` 的写法不要动：先 `File.Copy` 出 `.bak` → 原地 `FileMode.Create` 覆盖 + `Flush(true)` + 重试。
     **不要改回 `File.Replace` / 移动覆盖**（本机 `AppData\Local` 开了 EFS 加密，`ReplaceFile` 必报
     `0x80070497`）。`.bak` 复制失败不阻断主写入；主写入重试耗尽要在界面可见提示（`SaveError`）并自动重试。
   - 当前 schema 为 **v3**（`version: 3`：tasks 增加 `durationMinutes`，旧数据默认 30 分钟且不超过当天末尾；保留 `order`、`monthGoals`、`diary`）。任何 schema 变更：`FileModel.Version`
     升版本号，**兼容读取旧文件**（缺字段→默认值），`ReadFile` 不能把旧文件误判为损坏（tasks 严格校验保持；
     新增可选集合宽容：单条坏只丢该条并计入 `LoadNotice`）；升级前按来源保留 `tasks.json.v1.bak` 或 `tasks.json.v2.bak`；
     读到 `version > SchemaVersion` 进入只读保护（不覆盖、不改名）；损坏恢复顺序保持：改名 `tasks.corrupt-<时间戳>.json`
     → 试 `.bak` → 空列表+提示。
   - 已拍板的产品决策不要悄悄改：任务永远属于创建那天（不滚动）；同一时刻仅一个"进行中"；删除=选中按 `Delete`
     无确认（现有 6 秒撤销条 + `Ctrl+Z` 是补充，不要换成确认框）；主题跟随系统；日期 `yyyy-MM-dd` / 时间 `HH:mm` /
     state 为 `todo|doing|done`；手动顺序只影响今日列表、周视图仍按时间；新任务按时间插入；折叠中的已完成任务排在可见任务之后。
7. **不碰用户/系统环境**：不写开机自启默认项、不改系统级环境变量、不装全局软件（需要 SDK 只装到
   `%USERPROFILE%\.dotnet`）；不删用户数据目录（只有测试后清理 `%LOCALAPPDATA%\TodayPanel` 的测试数据可以）。
8. **不要留下垃圾**：测试脚本/截图放 `%TEMP%`（或 `tools/` 且测试后清理）；结束必须停掉 `TodayPanel` 进程。

## 3. 文件放在哪里、怎么命名

| 目录 | 放什么 | 约定 |
|---|---|---|
| `Models/` | 纯数据模型（可 JSON 序列化） | 计算属性加 `[JsonIgnore]`；不引用 UI/Win32 |
| `Services/` | 无 UI 的服务：存储、设置、主题、自启、日志 | 不引用 `Window`；对外用事件/方法，注意线程=UI 线程 |
| `Native/` | P/Invoke 与 Win32 封装 | `DllImport` 统一放 `NativeMethods.cs`；一个能力一个类；实现 `IDisposable` 释放钩子/句柄；delegate 字段要持久引用防 GC |
| `Core/` | 无窗口的状态机/控制器 | 如 `HotZoneController`；不直接引用窗口控件，用事件对外 |
| `UI/` | 窗口与面板代码 | 主面板 `PanelWindow.xaml(.cs)`；`ProgressArcWindow.cs`；共用扩展/小工具放 `Ui.cs` |
| `UI/Views/` | 详细层子视图 | `WeekView` / `MonthView` / `YearView`，代码构建 UI，命名空间 `TodayPanel.UI.Views` |
| `tools/` | 开发辅助脚本 | PowerShell 5.1：**纯 ASCII，或 UTF-8 with BOM**（无 BOM 的中文脚本会解析失败） |
| `Assets/` | 图标等资源 | `app.ico` 由 `tools/gen-icon.ps1` 生成 |
| `dist/`、`publish/`、`bin/`、`obj/` | 产物 | 不进 git（见 `.gitignore`） |

- C# 命名空间跟随目录：`TodayPanel` / `TodayPanel.Models` / `TodayPanel.Services` / `TodayPanel.Native` /
  `TodayPanel.Core` / `TodayPanel.UI` / `TodayPanel.UI.Views`。
- 新 C# 文件：`nullable enable`、ImplicitUsings、file-scoped namespace、4 空格、类 `sealed`（除需继承）。
- 注意 `Path` 歧义：同时用 `System.IO` 与 `System.Windows.Shapes.Path` 时用 alias（如 `using ShapesPath = ...`）。
- 注释：只写"为什么/隐藏约束"（如 EFS、焦点、钩子超时、WPF 的已知怪癖），不写复述代码的注释；关键状态变化
  用 `Diag.Log(...)` 记录（`diag.log` 是排查第一手资料，已有行格式可增不可删）。

## 4. UI 改动规则（WPF）

- **颜色只用主题资源**：代码里 `el.SR(DependencyProperty, "Brush.Xxx")`（`SetResourceReference`），XAML 里
  `{DynamicResource Brush.Xxx}`。**新增颜色 key 必须同时在 `Services/SystemTheme.cs` 的深/浅两套里定义**，
  不要写死颜色（阴影/透明除外）。
- **不要依赖 WPF 的 `IsMouseOver` / `MouseLeave`** 判断鼠标进出面板：用全局钩子转发的 `OnGlobalMouseMove(pt)`
  + `IsPointOverPanel()`（屏幕坐标）。面板可能出现在静止鼠标下方。
- **焦点**：不要用 `Window.Focus()` 把焦点从 TextBox 挪走（窗口已激活时无效）。今日层焦点落点是 `TodayScroll`，
  详细层是 `DetailFocus`，统一走 `FocusSelf()`；新的可聚焦区域要明确它的焦点落点和 `Tab` 去向。
- **键盘**：`Window_PreviewKeyDown` 先放行 `Key.ImeProcessed` 和 `TextBox` 来源；新输入框自己处理
  Enter/Esc/Tab，且首行 `if (e.Key == Key.ImeProcessed) return;`（输入法组合中回车不提交、Esc 先取消组合）。
  今日层 Tab 链：列表 → `QuickInput` → `DiaryBox` → 列表；`Alt+↑↓` 调整顺序（WPF 里 Alt 组合是 `Key.System`，
  `HandleTodayKey` 取 `e.SystemKey`）；详细层月视图 `HandleDetailKey` 最前调用 `_month.HandleKey(e)`，`Tab` 切换
  `DetailFocus` ↔ 目标区；日记 / 目标输入框的 `PageUp/PageDown` 翻月、`Esc` 先退输入再逐层返回。
- **`TaskList` 的行每次变化都会被 `RefreshTodayList()` 全量重建**：需要跨重建保持状态的东西（拖动、输入框、
  光标、动画目标）要放在命名的 XAML 元素或窗口字段里，**不要塞进 `TaskList`**，也不要在重建时重置其文本/焦点。
  日记 `DiaryBox` 是独立命名元素，不随任务重建；拖动期间禁止重建，松手一次提交（`CommitDragOrder`）。
  `SetDiary` / 目标操作不触发 `Changed`，避免重建今日列表/月视图。
- **尺寸预算**：今日层宽 `TodayW = settings.PanelWidthPx`（280–320），高 ≤ 屏 60%（动态算，见 `RefreshTodayList`
  的常量 `HeaderBlockH/FooterBlockH/DiaryBlockH/UndoBlockH/NoticeBlockH/RowH/FoldRowH/ListPadH`）；详细层宽 720、高 ≤ 屏 80%
  （封顶 668 DIP）；月视图 `MinTotalH 506`（月历 338 + 目标区 168），小于此高度内部滚动。
  往今日层加内容或往详细层加区域必须把高度算进预算/滚动，不能撑破或挤没已有区域。
- **动画**：轻量（Storyboard 或 `AnimateWindowTo` / 手动 timer），时长 90–200ms、缓动 cubic-out；**隐藏时必须停**；
  不要在空闲时留任何动画/渲染循环（拖动让位/落位 110ms、状态图标弹入 130ms 都是一次性的）。
- **常驻内存**：收起面板时（`FinishCollapse`）会释放详细层视图内容（`ClearContent`）、必要时 GC，并
  `TrimHiddenWorkingSet()`（`SetProcessWorkingSetSize(-1,-1)`）；不要删掉，否则用过的视图会让常驻内存超过 40MB。
- 窗口结构、`SlidingHost`、阴影留白 16 DIP、`Left=-16` 等启动细节见 `HANDOFF.md §2`，别随意改。

## 5. 修改或添加功能的流程

1. **先读**：`README.md`（交互权威）+ `HANDOFF.md` 对应章节 + 要改的文件；确认改动不触碰第 2 节红线。
2. **明确设计**：新交互先定好鼠标 / 键盘 / IME / 焦点 / 收起规则 / 高度与主题（深+浅）这几件事；数据变更先定
   schema 兼容方案（旧 v1 文件、`.bak` 恢复路径）。
3. **实现**：沿用现有结构（不改架构、不做无关重构、不加不需要的抽象）；新视图走 `UI/Views/`；新服务走
   `Services/`；新 Win32 能力走 `Native/` 并在 `Dispose` 里释放。
4. **验证**（见 `HANDOFF.md §5`）：`dotnet build -c Debug` 0 错误 → E2E（真实 SendInput + 截图 + `diag.log`）→
   基线回归（第 2 节 + README）+ 新功能验收；再量一次空闲 CPU / 专用工作集。
   - SDK 在 `%USERPROFILE%\.dotnet\dotnet.exe`（不在 PATH；运行非自包含 exe 需 `DOTNET_ROOT`）。
   - 测试会真实移动鼠标键盘 1–2 分钟：脚本要连续完成；结束停进程、清 `%LOCALAPPDATA%\TodayPanel` 测试数据。
5. **收尾**：同步 `README.md`（交互/数据/settings）；有产品决策变化时更新 `HANDOFF.md`；重新
   `publish -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish` 并生成新的
   `dist\TodayPanel-<版本>-win-x64.zip`（版本号与 `TodayPanel.csproj` 同步），从 zip 解压启动实测一次。

## 6. 不要做的事

- 不要提交/推送 git（除非用户明确要求）；不要修改 `.gitignore` 去忽略源码、`Assets/`、`tools/`、文档。
- 不要在项目根目录留一次性脚本、截图、日志、`.tmp`（`%LOCALAPPDATA%` 的数据文件本来就不在项目里）。
- 不要为了"顺手"改用户已确认的交互（见 README 与 HANDOFF 的"已拍板"条目）；有分歧先问用户。
- 不要增加遥测、联网请求、自动更新；不要引入后台常驻线程。
