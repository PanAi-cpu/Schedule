# 交接说明（给接手的新智能体）

> 1.3.2 热区默认 30 DIP，原 32 及未迁移的 40 按新默认值使用。安装向导、文件属性及随包 COPYRIGHT.txt 使用 PanAi-cpu 署名。发布时核对 licenses 中的运行时许可和第三方声明，详见 CLAUDE.md。

> 1.3.1 一级面板通过日期左右箭头切换，快捷输入按日暂存至面板收起。默认热区 32 DIP。安装程序共用 AutoStart，开机自启新装默认关闭，安装完成即运行可取消。

> 正式版 1.3.0 沿用 preview.4 的界面与 v4 数据格式，正式包不含试用启动脚本。番茄钟使用 settings.json，Python 运行器需本机 Python 3。

> 1.3.0-preview.4 调整工具栏、计时与代码页布局。工具按钮通过 Brush.ToolInk 与 Brush.ToolOnInk 适配系统主题，日程卡片继续使用原来的强调色。

> 1.3.0-preview.3 沿用 MemoPreview 与 v4 数据格式。日记入口移至底栏，移除笔记专用快捷键。PanelTools 管理固定与工具切换，TimerView 仅在倒计时时运行，记录保存在 settings.json。PythonRunner 调用本机解释器，执行用户明确运行的代码，不提供安全隔离。试用包不含 Python。

> 正式版 1.2.1 已沿用 preview.4 的主程序交互。安装向导采用独立绘制的山景和冷色时钟图标。构建步骤见 README，使用干净的发布目录，不打包 Try-Preview.cmd。

> 1.2 preview.4 支持热区左键三击（650ms，点击透传）。DayView 共用日和周时间轴，支持跨列改期。NotesView 负责今日、日、周的双输入区，Ctrl+M 直达备忘录。schema v4 保留 diary，notes 收录 memo、journal、weekMemo，周键取周一。用 Try-Preview.cmd 隔离到 Preview4。解压包已实测跨列改期、缩放时长、跨年切周。

> 1.2 preview.3：DayView 使用开始/结束时间块，空白拖选新建、卡片单击选中/双击编辑、拖动保留时长、底边缩放。15 分钟吸附，原位淡影+目标预览，140ms 落位和 120ms 编辑浮层淡入，系统关闭动画时停用。边缘滚动 timer 只在手势中运行。schema v3 新增 durationMinutes；v1/v2 默认 30 分钟并钳制到当天结束，保存前按来源版本备份。已实测拖选 10:00–11:00、平移到 11:00–12:00、拉长至 12:30、编辑 11:15–12:45、Esc 撤销拖动、重启读回、v2.bak、深浅色、隐藏 3 秒 CPU 增量 0ms。

> 上一正式版本 **v1.1.0**（已完成并验证；旧版 v1.0.0 的桌面文件夹已删除，代码已推送到 GitHub `PanAi-cpu/Schedule`）。
> 请先通读 `CLAUDE.md`（项目规则，持续生效）、本文件、`README.md` 和相关源码，再动手。用户使用中文交流，请用中文回复。

---

## 0. 一句话现状

「今日日程（TodayPanel）」：主屏左上角一块**不可见的 30×30 热区**，鼠标停留 2 秒（默认）从左
上角滑出「今日层」下拉面板（300 DIP 宽），管理当天任务 + 当天日记 + 拖动排序 / 撤销删除；按 `→`
展开为 720 DIP 宽的「详细层」（周/月/年视图，月视图下方是「本月目标」）。不占屏幕、不抢快捷键、
空闲 0 CPU、纯本地存储（单进程 WPF，无任何第三方依赖）。

- 项目根目录：`E:\Pan Ai\Desktop\日程表软件`（git 仓库，远程 `origin git@github.com:PanAi-cpu/Schedule.git`）
- 源码：C# / .NET 8 (`net8.0-windows`) / WPF，单工程 `TodayPanel.csproj`（Version 1.3.2）
- 产物：`dist\TodayPanel-1.3.2-win-x64.zip`（便携，解压双击 `TodayPanel.exe`）；`dist\TodayPanel-1.3.2-Setup.exe`（安装包）
- 数据目录：`%LOCALAPPDATA%\TodayPanel\`（当前 schema v4，旧版首次保存前备份）

## 1. 环境与构建（必读，有坑）

- 用户级 SDK 在 `C:\Users\Pan Ai\.dotnet`（`dotnet.exe` 不在 PATH，`DOTNET_ROOT` 已设置）。bash 里：
  ```powershell
  $env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
  & "$env:USERPROFILE\.dotnet\dotnet.exe" build -c Debug
  & "$env:USERPROFILE\.dotnet\dotnet.exe" publish -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish
  ```
- 直接运行 `bin\...\TodayPanel.exe` 需要 `DOTNET_ROOT`；`publish\` / `dist\` 自包含版不需要。
- **PowerShell 5.1 编码坑**：含中文的 `.ps1` 必须 UTF-8 **with BOM**；最省事的做法是脚本保持纯 ASCII，项目路径通过环境变量传入（如 `TP_PROJ='E:\Pan Ai\Desktop\日程表软件'`）。注意 PowerShell 5.1 的 `Remove-Item -Recurse` 在 8.3 短路径（含 `~`，如 `C:\Users\PANAI~1\...`）上可能报错，用 `[System.IO.Directory]::Delete($p, $true)`。
- **不要用 `File.Replace` / 移动覆盖写数据文件**：本机 `%LOCALAPPDATA%` 启用了 EFS，`ReplaceFile` 必报 `0x80070497`。现有策略（`File.Copy` `.bak` → 原地 `FileMode.Create` + `Flush(true)`，重试 5 次）不要改。
- 本机屏幕 1920×1080 @125%，系统当前深色主题。浅色主题已用 `TODAYPANEL_FORCE_LIGHT=1` 截图验证过。
- **测试会真实移动鼠标键盘并弹出面板**：会打断用户操作，跑之前心里有数；测试一律用 `TODAYPANEL_DATA_DIR` 隔离数据目录，别碰用户真实 `%LOCALAPPDATA%\TodayPanel`（测试后核对真实 `tasks.json` / `settings.json` 未变）。
- 用户曾要求：不能悄悄改已拍板交互；不引入第三方依赖 / 联网 / 遥测；git 提交推送只在用户明确要求时做。

## 2. 代码地图

```
App.xaml(.cs)            启动；单实例（Mutex "TodayPanel.SingleInstance" + EventWaitHandle "TodayPanel.ShowEvent"）；
                         隐藏消息窗口（托盘回调 / TaskbarCreated / WM_SETTINGCHANGE→SystemTheme.Refresh +
                         hotzone.UpdateScale / WM_DISPLAYCHANGE / WM_WTSSESSION_CHANGE 锁屏解锁 /
                         WM_POWERBROADCAST 唤醒→ResetAfterSessionChange、WTSRegisterSessionNotification）；
                         Diag 写 "data dir: ..."；DispatcherUnhandledException 写 diag "UNHANDLED"
Models/TaskItem.cs       TaskItem{ Id, Date "yyyy-MM-dd", Time "HH:mm", Title, State(Todo=0/Doing=1/Done=2 camelCase),
                         CreatedAt, Order(int?, 同一天手动顺序，缺失时读取后按时间补齐) }；[JsonIgnore] Day, MinuteOfDay
Models/MonthGoal.cs       MonthGoal{ Id, Text, Done, CreatedAt }
Services/TaskStore.cs    tasks.json v2 读写/恢复/迁移、Changed / SaveStateChanged 事件。
                         FileModel{ Version=2, Tasks, MonthGoals?, Diary? }；
                         ForDate 按 (Order, MinuteOfDay, CreatedAt)；Add 按时间插入并重排 order；
                         ApplyOrder(day, ids) 拖后重排；Restore(task, index) 撤销删除；
                         GoalsForMonth / AddGoal / ToggleGoal / UpdateGoal / RemoveGoal（不触发 Changed）；
                         DiaryFor / SetDiary（不触发 Changed，900ms 防抖，上限 20000 字）；
                         SaveNow：首次 v2 写入前复制 tasks.json.v1.bak；.bak 复制失败不阻断主保存；
                         写失败 5 次后设 SaveError 并每 3s 重试、触发 SaveStateChanged；
                         ReadFile：tasks 严格校验；monthGoals/diary 宽容（缺省空、单条坏丢弃并计入 LoadNotice）；
                         version > 2 → 只读保护（不覆盖不改名，提示 LoadNotice）
Services/SystemTheme.cs  读注册表 AppsUseLightTheme + DWM AccentColor；测试开关 TODAYPANEL_FORCE_LIGHT=1/0
Services/AppSettings.cs  settings.json（字段同 v1，无新增）
Services/Diag.cs         日志；AppPaths.DataDir 支持 TODAYPANEL_DATA_DIR 覆盖（测试隔离用）
Services/AutoStart.cs    HKCU\...\Run 值 "TodayPanel"
Native/MouseHook.cs      WH_MOUSE_LL 只观察不拦截
Native/FullscreenWatcher.cs  SHQueryUserNotificationState(2/3/4) + 几何兜底
Native/Acrylic.cs / TrayIcon.cs / NativeMethods.cs（含 WTSRegisterSessionNotification、GetCurrentProcess、SetProcessWorkingSetSize）
Core/HotZoneController.cs 状态机 Idle/Timing/Triggered/Cooldown。
                         InZone：p >= -2.5 容差 && p < size；DwellTick(33ms) 每拍用 GetCursorPos 复核位置/位移
                         （指针顶在 (0,0) 静止也能计时完成）；OnPanelHidden(bool requireReenter)：
                         requireReenter 时仅当收起瞬间光标在判定区内才要求“先离开再进入”；
                         ResetState() 供锁屏/唤醒复位；进度弧粗细 2.0
UI/ProgressArcWindow.cs  点击穿透分层窗口，2px 圆弧
UI/Ui.cs                 Weekdays / StartOfWeek / WeekdayName / SR / FindBrush；QuickParser.TryParse
UI/PanelWindow.xaml(.cs) 主面板（见下）
UI/Views/WeekView.cs     周视图；ClearContent() 收起时释放视觉
UI/Views/MonthView.cs    月视图：6×7 网格 + 下方本月目标区（168 DIP，整体可滚动，MinTotalH 506）。
                         目标行 Focusable；HandleKey/IsGoalFocusWithin/IsTyping/FocusGoals/PrepareLeave/
                         ResetInput/ClearContent；事件 DayClicked / LeaveGoalsRequested / ShiftRequested
UI/Views/YearView.cs     年视图；ClearContent() 收起时释放视觉
```

### PanelWindow 要点（改 UI 前必读）

- 窗口结构同 v1（`Root → SlideHost → SurfaceBg + Surface → TodayLayer | DetailLayer`，16 DIP 阴影留白，`Left=Top=-16`）。
- 今日层 `TodayLayer` 行：`Header` / `NoticeStack(NoticeBar + UndoBar)` / `TodayScroll(Focusable) → TaskList` / `QuickInput` / `DiaryBlock`。
  高度常量：`HeaderBlockH 44 / FooterBlockH 42 / DiaryBlockH 88 / UndoBlockH 34 / NoticeBlockH 40 / ListPadH 6 / RowH 34 / FoldRowH 30`。
  `TaskList` 仍会被 `RefreshTodayList()` 全量重建；**DiaryBox 是独立命名 XAML 元素**，不随重建重置文本/焦点；日记用 `_diaryLoading` + `_diaryShownDate` 防循环保存。
- **拖动排序**（状态字段：`_pendingRow/_pendingTask/_dragActive/_dragSettling/_dragId/_dragRow/_dragTransform/_dragGrab/_dragOffset/_dragFrom/_dragTo/_scrollTimer`）：
  - 行 `PreviewMouseLeftButtonDown` 捕获鼠标但不切换状态；移动超过 `DragThreshold=6` DIP 才进拖动；`MouseUp` 未拖动才算单击（循环状态 + `_stateAnimId` 弹入动效）。
  - 拖动时：被拖行 `TranslateTransform` 跟手 + `DragShadow` + `Panel.ZIndex=50`；其他行 `AnimateDragShifts`（110ms cubic-out）；不调用 store、不重建列表；`Esc` / `LostMouseCapture` 取消并重建；松手先 110ms 落位动画再 `CommitDragOrder`（`_suppressFoldReset` 防止折叠状态被重置）；收起时 `AbortDragForCollapse`（落位中则立即提交）。
  - 折叠语义：折叠中的已完成任务排在可见任务之后；折叠行不可拖。
  - 键盘 `Alt+↑/↓` → `MoveSelectedOrder`（注意 Alt 组合在 WPF 里是 `Key.System`，HandleTodayKey 已取 `e.SystemKey`）。
  - 拖动期间 `IsDragging` 让移出收起 / MaybeCollapse / reenter tick 全部跳过；结束调用 `ResumeLeaveIfOutside()`。
- **撤销删除**：`DeleteTask` 记录 `_undoTask/_undoIndex` 并启动 6s `_undoTimer`，`UndoBar` 显示；`Ctrl+Z` 或点“撤销”→ `PerformUndo` → `store.Restore`；切换日期 / 展开详细层 / 收起时 `ClearUndo`。
- **日记**：`LoadDiaryForViewDate()` 在所有 `_viewDate` 变更处调用（ShowPanel / FinishCollapse / BackToday / CollapseToTodayFromDetail / OnWeekTaskClicked / OnMonthDayClicked / ApplyDayRollover）；`DiaryBox_KeyDown` 处理 IME/Esc/Tab；`IsTyping` 包含 `DiaryBox.IsKeyboardFocused`；`OnTextInputLostFocus` 里 Flush + 尝试补做跨日切换 + 恢复移出计时。
- **Tab 焦点链**：列表 → `QuickInput` → `DiaryBox` → 列表。详细层月视图：`DetailFocus` ↔ `MonthView` 目标区（`HandleKey` 在 `HandleDetailKey` 最前拦截；TextBox 自身处理输入与 PageUp/PageDown→`ShiftRequested`）。
- **收起 / 焦点**：
  - `Collapsed` 事件现在是 `Action<CollapseReason>`；App 里以 `reason != CollapseReason.MouseLeave` 作为 `OnPanelHidden(requireReenter)`。
  - `Window_Deactivated`：`_showAge<300ms` 只记日志并启动 `_deactCheckTimer`（约 340ms 后复核前台，仍非本面板则立即收起）；`Activated` 时停表。
  - `FinishCollapse`：先把焦点还给 `_prevForeground`（Esc/MouseLeave/Programmatic）→ Hide → 清焦点 → 复位状态 → `LoadDiaryForViewDate` → 若 `_detailUsed` 则清空详细层三视图内容 + 下一个 ApplicationIdle 里 `GC.Collect` 并 `TrimHiddenWorkingSet()`（`SetProcessWorkingSetSize(-1,-1)`），否则直接 idle 时 Trim → `Collapsed(reason)`。**这是内存目标 <40MB 的关键**（收起后专用工作集 ~8–13MB），不要删掉。
  - 跨 00:00：`UpdateClock` 若 `IsTyping || IsDragging` 则设 `_pendingDayRollover`，在失焦/拖动结束 `TryApplyDayRollover`。
  - 保存失败提示复用 `NoticeBar`（`NoticeDismissBtn` 在保存失败时隐藏）；`OnStoreSaveStateChanged` 刷新高度。
- **主题**：新元素全部用 `SR(..., "Brush.*")` / DynamicResource，未新增颜色 key；深浅两套已截图确认。拖动阴影用 `DropShadowEffect`（允许）。
- 尺寸：`DetailWidth 720`，详细层高度 `min(WorkArea*0.80, 668)`；月视图 `MinTotalH 506`（月历 338 + 目标 168），小于此高度内部滚动。
- `ShowPanel` 开始时 `_isOpen=true` 然后 `ClearUndo / ResetDragState / LoadDiaryForViewDate`；`WarmUp` 仍保持预热隐藏不销毁。

## 3. 数据与持久化约定（v3）

- `tasks.json`：`{ "version": 3, "tasks": [...], "monthGoals": { "yyyy-MM": [...] }?, "diary": { "yyyy-MM-dd": "..." }? }`。tasks 新增 durationMinutes；UpdateRange 原子修改起止时间并触发一次 Changed；沿用原有写盘流程。
- 已拍板约束保持：任务属于创建那天（不滚动）；同一时刻仅一个进行中（加载时 EnforceSingleDoing，新 Doing 会把旧 Doing 改 Todo）；删除无确认（现增加了 6s 撤销条，不是确认框）；主题跟随系统。
- schema 变更规则：`Version` 升版本号、兼容读旧 v1（缺 `order` 按时间补齐；缺新字段=空）；`ReadFile` 对 tasks 保持严格、对新增可选集合宽容；损坏恢复顺序不变（改名 corrupt → 试 .bak → 空列表提示）；读到未来版本只读保护。
- 写入防抖：任务/目标 400ms，日记 900ms；`Flush()` 在收起、失焦、退出、`OnSessionEnding` 调用；`SetDiary/目标操作` 不触发 `Changed`（避免重建今日列表/月视图）。
- 首次旧版→v3 写入前按来源版本复制 `tasks.json.v1.bak` / `tasks.json.v2.bak`（`.bak` 仍保留上一份好文件）。

## 4. 验收基线（v1.1.0 实测）

1. 角落：指针顶在 `(0,0)` 静止满 dwell → 弹出（进度弧可见）；光标在角落不判移出；快速划过不触发；手动收起（Esc/点外/托盘）后指针仍在判定区不自动重开，离开再进入可再次触发。
2. 收起：移出 300ms 收起；点外/失焦立即；Esc 收起；主动收起焦点归还；唤起 300ms 后真实失焦会收起；输入/拖动中不移出收起。
3. 跨日：正在打字/拖动时推迟到忙完再切日。
4. 今日层：单击循环状态、`↑↓`、`Space`、`Enter`、`Delete`+撤销、`Tab` 链、`→` 展开；拖动排序 + `Alt+↑↓` 持久化；单击/键盘无回归；新任务按时间插入；折叠行不可拖。
5. 日记：按日期保存、多行、打字不收起、失焦/收起即落盘、切换日期同步、独立元素不被 TaskList 重建影响。
6. 月目标：月视图下方 168 DIP、添加/勾选/编辑/删除、键盘流完整、翻月切换、v1 文件无损迁移。
7. 空闲 CPU 0.0ms（静止 5–8s）；常驻：刚启动专用工作集 ~29.8MB / 私有提交 ~45MB；今日层打开 ~36MB；**收起后专用工作集 ~8–13MB**；首帧 23–65ms（回收工作集后再唤起 36ms）。
8. 详细层 Esc 逐层返回不误关；断网/重启数据完整；损坏可降级；未来版本只读；数据全本地。

## 5. 测试方法

- 数据层自动测试（不碰鼠标）：在 `%TEMP%` 建临时控制台工程（`net8.0-windows` + `UseWPF`）链接 `Models\*.cs`、`Services\TaskStore.cs`、`Services\Diag.cs`，覆盖：v1 读取与 order 补全、v1→v2 往返与 `v1.bak`、按时间插入、ApplyOrder、Remove/Restore、目标/日记往返、宽容丢弃、主/双损坏恢复、未来版本只读。当前 45 项通过。（运行时设置 `TODAYPANEL_DATA_DIR` 指向临时目录，避免污染真实 `diag.log`。）
- E2E：复用 `tools/test-lib.ps1`（SendInput / 枚举窗口 / 截图 / Wait-Pump）。启动 publish 或 Debug exe 前设置 `TODAYPANEL_DATA_DIR=%TEMP%\tp-e2e-data`（另可选 `TODAYPANEL_FORCE_LIGHT=1` 验浅色）。脚本放 `%TEMP%`。已覆盖：角落触发、快速划过、停留触发、移出/点外/Esc 收起、焦点、日记、撤销、拖动（含拖出面板不收起）、Alt+↑↓、快捷输入、月目标全键盘流、Esc 链、空闲 CPU、内存、首帧。
- 注意坑：PowerShell 5.1 脚本避免中文（用环境变量传中文路径）；轻量测试前先删 `tp-e2e-data` 或确认 diag 基线行数（否则 `Wait-For` 会立刻命中旧日志）；Wait-Pump 要泵消息；单实例 Mutex 会阻止第二个进程，测试前先 `Stop-Process -Name TodayPanel -Force`。
- 每轮结束：停掉 `TodayPanel` 进程；清理 `%TEMP%` 下的测试数据/脚本/截图（或保留给排查）；核对真实 `%LOCALAPPDATA%\TodayPanel\tasks.json` 与 `settings.json` 未被测试改动。

## 6. v1.1.0 本轮已完成 / 未覆盖

已完成（详见 README）：
- 角落热区 Bug；手动收起防自动重开；进度弧 2px。
- v2 数据层（order / monthGoals / diary）+ v1 迁移备份 + 宽容新字段 + 未来版本只读 + 写失败提示 + 测试目录覆盖。
- 今日层：拖动排序（含动效、边缘滚动、取消、折叠语义）、`Alt+↑↓`、状态切换小动效、撤销删除（撤销条 + Ctrl+Z）、底部日记、跨日推迟、Tab 循环。
- 月视图：本月目标区（增删改勾选 + 键盘流 + 翻月保留/切换）。
- 其它：失活宽限复核、锁屏/解锁/唤醒复位、隐藏后释放详细层视觉 + 回收工作集、`TODAYPANEL_FORCE_LIGHT` 测试开关。

未自动验证（逻辑已审阅，建议真机手测）：
- 真实锁屏/解锁、UAC 安全桌面、休眠唤醒后的复位（E2E 没有真的锁屏）；
- 跨 00:00 时的推迟切日（没有改系统时钟）；
- 真实中文输入法组合下日记/目标输入框的 Enter/Esc（只验证了 `ImeProcessed` 放行逻辑，E2E 用 unicode 直输）；
- 安装包在干净机器上的双击安装（已做沙盒目录解压验证，见下）。

## 7. 分发

- 便携包 `dist\TodayPanel-1.3.2-win-x64.zip`：从独立正式发布目录打包，含顶层目录 `TodayPanel-1.3.2-win-x64\`。
- 安装包 `dist\TodayPanel-1.3.2-Setup.exe`：自包含 WinForms 安装器，内嵌 payload zip；源码在 `tools\installer\`（`TodayPanelSetup.csproj` + `Program.cs` + `Wizard.cs` + `app.ico`），用 `tools\build-installer.ps1`（纯 ASCII，先生成 `payload.zip` 再发布单文件）重建。
  - 默认安装到 `%LOCALAPPDATA%\Programs\TodayPanel`（无需管理员），安装位置文本框可编辑，也可点“浏览…”选空文件夹 / 已有安装目录（非空且不是已有安装目录会被拒绝）；
  - 点“安装”直接开始写入；“取消”按钮与 Esc 正常关闭窗口；
  - 安装前提示退出正在使用的目标版本。安装只覆盖包中同名文件，不再结束旧进程或清空目录。可选桌面和开始菜单快捷方式，完成页可启动程序。
  - `TP_SETUP_SANDBOX=<dir>` 做无副作用解压验证（不结束进程、不建快捷方式、不删旧版、不启动）。
