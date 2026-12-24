# 交接说明（给接手的新智能体）

> 你接手的是一个**已经完成并端到端验证过的 v1.0.0** Windows 桌面软件（中文界面）。
> 请先通读 `CLAUDE.md`（项目规则，持续生效）、本文件、`README.md` 和相关源码，再动手。用户使用中文交流，请用中文回复。
> 本文件 = 项目现状 + 关键约束 + 本轮任务。任务以「一、本轮任务」为准；一切修改都要遵守 `CLAUDE.md`。

---

## 0. 一句话背景

「今日日程（TodayPanel）」：主屏左上角一块**不可见的 40×40 热区**，鼠标停留 2 秒（默认）从左
上角滑出「今日层」下拉面板（300 DIP 宽），可管理当天任务；按 `→` 展开为 720 DIP 宽的「详细层」
（周/月/年视图）。不占屏幕、不抢快捷键、空闲 0 CPU、纯本地存储（单进程 WPF，无任何第三方依赖）。

- 项目根目录：`E:\Pan Ai\Desktop\日程表软件`（**不是 git 仓库**）
- 源码：C# / .NET 8 (`net8.0-windows`) / WPF，单工程 `TodayPanel.csproj`
- 成品：`dist\TodayPanel-1.0.0-win-x64.zip`（自包含，解压后双击 `TodayPanel.exe`）
- 数据目录：`%LOCALAPPDATA%\TodayPanel\`（已清空，首次运行自动生成）

## 1. 环境与构建（必读，有坑）

- 本机**没有**系统级 .NET。用户级 SDK 在 `C:\Users\Pan Ai\.dotnet`（`dotnet.exe` 不在 PATH，用户级环境变量 `DOTNET_ROOT` 已设置）。bash 里：
  ```powershell
  # 首次在当前 shell 里需要：
  $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"

  # 构建（Debug）
  & "$env:USERPROFILE\.dotnet\dotnet.exe" build -c Debug
  # 发布（自包含，输出到 publish\）
  & "$env:USERPROFILE\.dotnet\dotnet.exe" publish -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish
  ```
- 直接运行非自包含产物（`bin\...\TodayPanel.exe`）需要 `DOTNET_ROOT` 指向上述目录；`publish\` 或 `dist\` 里的自包含版不需要。
- `README.md` 是面向用户的权威说明：交互速查、键盘表、settings.json、数据与恢复、实测数据等，**改功能后要同步更新它**。
- **PowerShell 5.1 脚本编码坑**：含中文的 `.ps1` 必须保存为 UTF-8 **with BOM**，否则按 ANSI 解析会直接语法错误。`tools/` 里的脚本保持纯 ASCII 最省事。`tests` 类临时脚本放在 `%TEMP%` 下即可（上一轮已清理，`tools/test-lib.ps1` 保留着可复用）。
- **不要用 `File.Replace` / 移动覆盖写数据文件**：`%LOCALAPPDATA%` 在本机启用了 EFS 加密，`ReplaceFile` 必报 `ERROR_UNABLE_TO_REMOVE_REPLACED (0x80070497)`。现有存储策略（先 `File.Copy` 出 `.bak`，再原地 `FileMode.Create` 覆盖 + `Flush(true)`，重试 5 次）已验证可靠，**不要改回 Replace**。
- 本机屏幕：1920×1080 @125%（1 DIP = 1.25 px），系统当前是**深色主题**（浅色配色代码在但没人工验过）。

## 2. 代码地图

```
App.xaml(.cs)            启动；单实例（Mutex "TodayPanel.SingleInstance" + EventWaitHandle "TodayPanel.ShowEvent"，
                         第二次启动会 toggle 面板）；隐藏消息窗口（托盘回调 / TaskbarCreated /
                         WM_SETTINGCHANGE→SystemTheme.Refresh + hotzone.UpdateScale / WM_DISPLAYCHANGE）；
                         DispatcherUnhandledException 写 diag "UNHANDLED"
Models/TaskItem.cs       TaskItem{ Id, Date "yyyy-MM-dd", Time "HH:mm", Title, State(Todo=0/Doing=1/Done=2,
                         序列化为 camelCase 字符串), CreatedAt DateTime }；[JsonIgnore] Day, MinuteOfDay
Services/TaskStore.cs    tasks.json 读写/恢复、Changed 事件、400ms 防抖保存、Flush。
                         FileModel{ Version=1, Tasks }（私有嵌套类，JSON 根）。
                         ForDate(day) 排序：MinuteOfDay → CreatedAt；带 EnforceSingleDoing；
                         Add / CycleState / Update / Remove；LoadNotice（损坏提示文案）
Services/SystemTheme.cs  读注册表 AppsUseLightTheme + DWM AccentColor → 刷新 Application 资源画刷
                         （键名 "Brush.*"，见文件）；Changed 事件。代码里用 el.SR(prop, "Brush.X") 做动态引用
Services/AppSettings.cs  settings.json：dwellMs 2000 / hotZoneSizePx 40 / arcRadiusPx 16 / moveResetPx 30 /
                         cooldownMs 500 / collapseDelayMs 300 / panelWidthPx 300（280–320，启动时生效）
Services/AutoStart.cs    HKCU\...\Run 值 "TodayPanel"（托盘菜单可切）
Services/Diag.cs         %LOCALAPPDATA%\TodayPanel\diag.log（64KB 滚动）——排查问题的第一手资料
Native/MouseHook.cs      WH_MOUSE_LL 只观察不拦截，MouseMove(Point 物理像素) 事件
Native/FullscreenWatcher.cs  static IsBlockingFullscreen()：SHQueryUserNotificationState(2/3/4) + 几何兜底
Native/Acrylic.cs        SetWindowCompositionAttribute 亚克力；失败自动降级纯色半透明
Native/TrayIcon.cs       Shell_NotifyIcon；左键 toggle 面板；右键菜单：1 启用热区 / 2 开机自启 / 3 退出
Native/NativeMethods.cs  所有 P/Invoke
Core/HotZoneController.cs 热区状态机 Idle/Timing/Triggered/Cooldown。InZone = [0, size)²（屏幕物理像素，
                         主屏左上角固定 (0,0)；size = HotZoneSizePx × 系统 DPI 缩放）；
                         TryBeginInZone() 在进入判定区那一刻做全屏检测；DwellTick 33ms 仅计时期间运行；
                         Triggered / GlobalMouseMove(每次鼠标移动都转发，面板用它做"移出收起")；
                         OnPanelHidden() 进入 Cooldown；手动关闭时卸载钩子
UI/ProgressArcWindow.cs  独立点击穿透分层窗口（Topmost/NoActivate/Transparent），ArcVisual.OnRender 画 1/4 圆弧
UI/Ui.cs                 Ui.Weekdays / StartOfWeek（周一为首）/ WeekdayName / SR 扩展 / FindBrush；
                         QuickParser.TryParse（"14:00 标题"、全角"："、无时间→默认整点；只有时间没标题=无效）
UI/PanelWindow.xaml(.cs) 主面板（重点，见下）
UI/Views/WeekView.cs     周视图：7 列 × 24h 时间轴（总高 1440 DIP，小时=60 DIP），任务按分钟定位为短条，
                         同列 24px 内重叠自动分道并行；当前时间横线；SetWeek(start, map, today, scrollToNow)
UI/Views/MonthView.cs    月视图：7 列；行 = 26px 星期头 + 6 个等分周行；每格 日期徽章 + 最多 2 条标题 + "+N"；
                         SetMonth(monthStart, store, today, focus)；DayClicked 事件
UI/Views/YearView.cs     年视图：UniformGrid 3 行 × 4 列；热力档 0 / ≤2 / ≤5 / 6+；MonthClicked(year, month)
```

### PanelWindow 要点（改 UI 前必读）

- 窗口：`WindowStyle=None, AllowsTransparency=True, Topmost, ShowInTaskbar=False`，四周 16 DIP 阴影留白（窗口 `Left=Top=-16`，
  Surface 实际贴屏幕 (0,0)）。结构：`Root → SlideHost(受 TranslateTransform SlideTransform + Opacity 控制/带宽度高度) →
  SurfaceBg(背景+DropShadow) + Surface(内容) → TodayLayer | DetailLayer`。
- 尺寸：`DetailWidth=720`，今日宽 `TodayW = settings.PanelWidthPx`；高度上限 `TodayMaxRatio=0.60` / `DetailMaxRatio=0.80`
  （`SystemParameters.WorkArea.Height`），详细层封顶 668 DIP。`ApplyPanelSize(w,h)` 设置 SlideHost 与 Window（+2*Pad）；
  `AnimateWindowTo(w,h)` 用 15ms DispatcherTimer 手写 cubic-out 过渡（165ms）。
- 今日层：`Header(DateText/ClockText/BackTodayBtn/ExpandBtn)`、`NoticeBar(NoticeText)`、`TodayScroll(Focusable) → TaskList(StackPanel)`、
  底部 `QuickInput + QuickPlaceholder`。**TaskList 的行每次状态/数据变化都会被 `RefreshTodayList()` 全量重建**（`BuildRow /
  BuildStateIcon / BuildFoldRow / BuildEditRow`）；`_rowByTaskId` 记录行 Border。折叠规则：条数 > 容量且未展开时把已完成折叠成一行
  "已完成 (k) · 点击展开"（`_forceShowAll`）。
- 键盘焦点：**不要用 `Window.Focus()` 从 TextBox 里挪走焦点（窗口已激活时无效）**。今日层焦点落点是 `TodayScroll`（Focusable，
  FocusVisualStyle=null），详细层是 0 尺寸的 `DetailFocus`；`FocusSelf()` 按 `_layer` 选。QuickInput 回车添加后**保持焦点**
  （`Tab` 回列表）；行内编辑框/QuickInput 的 KeyDown 都要先 `if (e.Key == Key.ImeProcessed) return;`；Window_PreviewKeyDown
  对 `TextBox` 来源直接放行。今日层 `↑↓ Space Enter(编辑) Delete Tab →(展开) Esc(收起)`；详细层 `←→ 切 Tab、Esc 逐层
  年→月→周→今日→收起、PageUp/PageDown 或 ‹› 换周期`。
- 悬停/出入逻辑：**不要依赖 WPF 的 IsMouseOver/MouseLeave**（面板可能出现在静止鼠标下方、或缩小后不派发事件）。
  `OnGlobalMouseMove(pt物理)`（来自全局钩子）用 `IsPointOverPanel()`（`Surface.PointToScreen` 矩形）判断在不在面板上，维护
  `_leaveTimer`(300ms)。`IsTyping`（QuickInput 或 _editBox 有键盘焦点）时不移出收起。
  `BeginAwaitReenter(targetTodayHeightDip)`：从详细层/月视图切回更小的今日层后，若指针在新面板外，先等指针重新进入
  （或 4s 超时 `_reenterTimer`）再恢复"移出收起"。
- 焦点/前台：`ShowPanel()` 顺序 = 重置状态 → `RefreshTodayList()` → `ApplyPanelSize` → `_showAge.Restart()` →
  `Show(); Activate(); ForceForeground(_hwnd)`（直接 SetForegroundWindow → AttachThreadInput 重试 → SwitchToThisWindow）→
  `FocusSelf()` → 下一拍 Input 优先级再抓一次前台+焦点 → 120ms 入场动画；`Collapse(reason)` 90ms 收起动画 → `FinishCollapse`：
  **先把焦点还给 `_prevForeground`（仅 Esc/MouseLeave/Programmatic；`Hide()` 之前做，否则前台锁会拒绝）**，再 `Hide()`，
  `Keyboard.ClearFocus()` + `FocusManager.SetFocusedElement(this,null)`，清空 QuickInput，复位状态，触发 `Collapsed` 事件。
  `Window_Deactivated` 里 `<300ms`（`_showAge`）的瞬时失活直接忽略；`Root_PreviewMouseDown` 点阴影/留白 = 点面板外。
- 主题：`SystemTheme.Changed → OnThemeChanged()`：今天层重新 `RefreshTodayList()+ApplyPanelSize`，详细层 `RefreshDetail()`；
  `ApplyBackdrop()` 重新套亚克力/降级画刷。代码构建的元素一律用 `SetResourceReference`/`.SR()`，不要写死颜色（新 UI 也要提供
  深/浅两套画刷 key）。

## 3. 数据与持久化约定

- `tasks.json`：`{ "version": 1, "tasks": [ ... ] }`，**单一文件存全部历史**（年热力图需要全年数据）。
- 约束（v1 用户已拍板，别悄悄改）：任务永远属于创建那一天（**不做跨天滚动**）；同一时刻仅一个"进行中"；删除 = 选中按 `Delete`
  无确认；主题跟随系统；恢复顺序：原文件损坏 → 改名 `tasks.corrupt-<时间戳>.json` → 尝试 `.bak` 恢复（面板提示）→ 否则空列表启动（提示）。
- `TaskStore.ReadFile` 校验是**严格**的（日期/时间格式、state 枚举），任何异常 = 整个文件判损坏。加字段时请向后兼容
  （缺字段 → 默认值；建议 `Version` 升到 2 并接受 1），别让旧的 v1 文件被判成损坏。
- 写入防抖 400ms + 退出 `Flush()`；`OnSessionEnding` 也会 Flush。
- 保存前会先把当前好文件复制为 `.bak`。

## 4. 验收标准（v1 基线，新功能不得回归）

1. 快速划过左上角不触发；停留满 dwell 触发（全程 ≈ dwell + ≤200ms，diag 里 "first frame after show" 15–60ms）。
2. 鼠标移出面板 300ms 收起；点面板外/失焦立即收起；Esc 收起；收起后焦点还给唤起前窗口（主动收起时）。
3. 空闲 CPU 0%（事件驱动，无轮询；计时器只在计时/动画/面板可见时的时钟里跑）。
4. 常驻内存：专用工作集（任务管理器"内存"）~29MB，私有提交 ~45MB——**目标 <40MB 且不要明显变胖**。
5. 详细层 Esc 逐层返回不误关；断网/重启数据完整；损坏可降级。
6. 数据全本地，不联网、无登录、无遥测。

## 5. 测试方法（重要：这是用户的真实桌面）

- 上一轮 E2E 的做法（可复用 `tools/test-lib.ps1` 的 SendInput / 窗口枚举 / 截图函数）：
  PowerShell 脚本 `Add-Type` 调 `SendInput` 做真实鼠标键盘事件；建一个 WinForms 小窗口作为"用户正在用的前台窗口"并用
  `AttachThreadInput` 抢前台；**等待时用 DoEvents 泵消息**（否则宿主窗口 5 秒无响应被 DWM ghost，点击失效）；
  触发用 `MoveAbs(14,14)` 进热区；`diag.log` 核对 trigger / show / first frame / collapse / force 结果；
  `CopyFromScreen` 截图后人工看图；`Get-Counter '\Process(TodayPanel)\Working Set - Private'` 量内存。
- 注意 DPI：测试进程先 `SetProcessDpiAwarenessContext(-4)`，屏幕坐标是物理像素（1920×1080）。
- 每轮测试结束：`Stop-Process -Name TodayPanel -Force`；删除/恢复 `%LOCALAPPDATA%\TodayPanel`（别把测试数据留给用户）；
  不要留下开机自启项；不要让热点/钩子进程残留。测试会占用鼠标键盘 1–2 分钟，脚本里尽量连续完成。
- 截图里如果出现桌面其他窗口 = 用户把你的面板操作打断了（失焦收起），别误判为 bug。
- `diag.log` 关键行：`app start`、`hotzone start:`、`acrylic=on dark=...`、`hotzone triggered after Xms`、
  `hotzone blocked: fullscreen/game/presentation mode`、`show: fgIsSelf=True (force=True) ...`、`show prepared in Xms`、
  `first frame after show: Xms`、`collapsed reason=...`、`deactivated: fgCls=...`、`ignore transient deactivated (+Xms)`、
  `load notice:`、`save attempt N failed: ...`、`UNHANDLED`。可以扩展这些日志，但别删。

---

# 一、本轮任务（用户原话 → 需求拆解）

## 0）先修 Bug：鼠标停在屏幕最左上角时热区没反应

**现象（用户报告）**：把鼠标划到电脑屏幕最左上角（正角落，指针顶死不再移动），热区**没有任何响应**；必须把鼠标
往右下方移动几 px 才会开始计时触发。

**现状代码**：`Core/HotZoneController.cs` 的 `InZone(Point p)` 是
`p.X >= 0 && p.Y >= 0 && p.X < size && p.Y < size`（`p` 是 `WH_MOUSE_LL` 回调里的 `MSLLHOOKSTRUCT.pt`，
屏幕物理像素；size = 40 DIP × 缩放 = 50px）。

**排查方向（先复现、拿数据再改）**：
- 用真实/绝对坐标输入把指针顶到 (0,0)，在钩子里打印实际收到的 `pt`（是否出现负值如 `(-1,-1)`、或最后一个
  事件的坐标不是 (0,0)）；也要考虑"顶到角落后再没有 WM_MOUSEMOVE 事件"的情况——要保证**进入角落的那一次
  移动事件**就足以开始计时。
- 疑似根因：指针贴边时底层坐标可能越界/为负，被 `>= 0` 拒绝；或夹紧逻辑导致坐标差 1px。
- 期望修复：指针停在**正角落 (0,0)** 静止不动，也能在 dwell 后弹出（进度弧也要出现）。可考虑对坐标做少量
  容差（例如负的几 px 也算在内）或基于 `GetCursorPos` 兜底，具体以复现结论为准。
- 回归：快速划过不触发；停留触发；面板出现在光标在角落时也不能立刻被判"移出"（注意 `BeginAwaitReenter`/
  `IsPointOverPanel`/`IsCursorOverPanel` 这类用屏幕坐标的地方对负坐标的容忍度）。

## 1）今日层：任务拖动排序 + 动效

用户要求「在今日功能这里，增加拖动功能与动效」。

- 在同一天的今日列表里**拖动任务调整顺序**，顺序要持久化（重启后保持）。
- 动效：拖动时被拖行跟随/浮起、其他行平滑让位、放置时落位动画、状态切换/完成的小动效等；轻量（今日层
  高度 ≤60% 屏高、列表可滚动时要处理边缘自动滚动）、隐藏时不能有任何动画在跑。
- 注意冲突与取舍：
  - 现在"单击行 = 循环状态"，拖动需要用阈值（如按下后移动 >5px 才算拖动）或拖动手柄区分，别破坏单击换状态、
    悬停、键盘选中/↑↓/Space/Enter/Delete/Tab 流程；
  - 当前排序是 `TaskStore.ForDate` 按 `(MinuteOfDay, CreatedAt)` 派生出来的 → 需要引入显式顺序字段（例如
    `order`），设计好新任务插入位置、拖后重排、旧数据（无 order）兼容、`.bak` 恢复路径；
  - `RefreshTodayList()` 会全量重建 TaskList 行——拖动交互要绕开重建抖动（在拖动过程中不要重建，或在拖动层
    做视觉反馈，松手后一次提交并重建）；
  - 折叠行（已完成折叠）上的拖动语义要明确（建议不可拖或自动展开）。
- 何时/如何调用 store、如何写 JSON，按第 3 节约定。

## 2）月视图：月计划 / 本月目标

用户要求「在月计划下面可以写，这个月需要达到的有哪些？」。

- 在**月视图**的月历网格**下方**加一个"本月目标 / 月计划"区域：能写多条这个月要达到的目标；建议支持
  添加（输入框回车）、勾选完成、行内编辑、删除；按月份（`yyyy-MM`）持久化；翻月（PageUp/PageDown、‹›、
  点年视图下钻）时随之切换；给空状态文案。
- 月视图当前是 `Grid`：26px 星期头 + 6 个等分周行铺满 `ViewHost`（688 宽，可用高度 ≈ 668−52−14≈600 DIP）。
  加目标区需要重新分配高度（网格 + 目标区，比如目标区固定高度内部滚动、或整月视图可滚动），保持在 720 宽、
  详细层高度 ≤80% 屏高内，别让日历格子挤到看不清。
- 数据放 `tasks.json`（schema 升到 2，向后兼容 v1），例如 `monthGoals: { "2026-12": [ { id, text, done, createdAt } ] }`；
  输入框的 IME/回车/Esc/Tab 行为参考今日层 QuickInput 与行内编辑；鼠标点到目标区输入框时，`←→/Esc` 等键
  不要被详细层的导航键抢走（参考 `Window_PreviewKeyDown` 对 `TextBox` 来源放行的现有机制）。

## 3）今日层底部：今日日记

用户要求「在今日最下面可以写一个日记，记录一下」。

- 在今日层**最下面**加一个按日期记录的日记输入区（多行文本，支持中文输入法），`yyyy-MM-dd` 为键持久化
  （同文件 `diary: { "2026-12-24": "..." }` 或等价结构），输入防抖自动保存（collapse/退出时 Flush）；
  查看其他日期（回到今天 / 下钻）时显示对应日期的日记，空时显示占位文案。
- 布局与既有高度逻辑：今日层结构是 Header → Notice → TodayScroll(任务列表) → 快捷输入行；高度 `RefreshTodayList()`
  动态算、上限 60% 屏高（空列表 84、行高 34、折叠行 30…）。加日记后要一起算进高度预算/滚动，别把面板撑破或让
  任务列表挤没（例如日记区可设固定较小高度或可滚动，具体你来定）。
- 关键坑：
  - 日记 `TextBox` **不能**放进每次重建的 `TaskList` 里；做成独立的命名 XAML 元素，`RefreshTodayList()` 不要动它的
    文本/焦点（否则打字打到一半任务列表重建就会丢光标）；
  - `IsTyping` 要包含日记框（正在写字时鼠标移出不能 300ms 收起）；
  - Enter 在日记里是换行不是提交；Esc 收起面板（非组合输入时）；Tab 离开（回收发关系你定）；焦点在日记框时
    今日层其他快捷键不要误触发；
  - 切换日期、跨 00:00 自动换日（`UpdateClock`）时同步切换日记文本，程序赋值时不要触发保存循环。

## 4）其它功能与优化（用户说"很多功能"）

用户希望继续加有价值的功能，但没有列具体清单。请你在读完代码后先给用户/自己列一份**精简的候选清单和取舍**
（例如：双击编辑、撤销删除、置顶、快捷输入增强、周视图任务条拖动到别的时间、设置界面、托盘菜单增强、浅色主题
验证、导出/导入备份…），从中挑 2–4 个高价值、低风险、符合产品定位（"零视觉常驻、不打扰"）的做掉。**别破坏**第 4 节
的基线验收标准，也别引入第三方依赖/联网/遥测。

---

## 交付要求（完成时自查）

- [ ] 角落 Bug 修复并验证：指针顶在屏幕 (0,0) 静止 dwell 后应弹出（含进度弧）；回归快速划过/停留触发。
- [ ] 拖动排序 + 动效：可拖、可持久化（重启后顺序保持）、单击/键盘行为不回归、拖动时无卡顿。
- [ ] 月计划：月视图下方可增删改勾选，按月份保存，切换月份正确显示，v1 数据文件不损坏。
- [ ] 日记：今日层底部可写、自动保存、按日期区分、打字时不收起、不挤坏布局。
- [ ] 所有既有验收标准回归通过（见第 4 节与 README），并在深色主题下截图确认 UI 不破（浅色主题也尽量验一下）。
- [ ] `README.md` 同步更新（新交互、新数据字段、settings 若有新增）。
- [ ] 验证完把 `%LOCALAPPDATA%\TodayPanel` 测试数据清掉、不要留测试进程；`tools/` 里不要留一次性垃圾。
- [ ] 重新 `publish` 并生成新的 `dist\` 打包（版本号/文件名同步，例如 `TodayPanel-1.0.1-win-x64.zip`），从 zip 解压后启动实测一次。
- [ ] 报告里写清楚：改了什么、怎么验证的（命令与结果）、哪些没验证到、数据迁移/兼容说明。
