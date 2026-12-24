# 今日日程（TodayPanel）

一个零视觉常驻、停留唤起、失焦即收的今日日程下拉面板（Windows 11，单进程，本地存储，不联网）。

## 交互速查

### 热区与唤起
- 主屏左上角有一块**不可见的判定区**（默认 40×40 DIP，`settings.json` 可调）。
- 鼠标进入判定区开始计时，角上出现 1px 进度弧；**停留满 2 秒**（可调 0.5–5 秒）面板滑出。
- 离开判定区、或计时期间位移超过 30 DIP（以进入点为锚点）→ 重置计时；快速划过不会触发。
- 面板收起后 500ms 内不重新计时；500ms 后若鼠标仍停在判定区内会重新计时。
- 全屏应用 / 游戏 / 演示模式下热区自动禁用：在**进入判定区那一刻**用 `SHQueryUserNotificationState`（`QUNS_BUSY` / `QUNS_RUNNING_D3D_FULL_SCREEN` / `QUNS_PRESENTATION_MODE`，失败时退回前台窗口几何判断）即时判定，计时途中切进全屏也会放弃；不依赖前台事件钩子，没有延迟也没有瞬时误判。
- 手动在托盘关闭热区时，鼠标钩子会直接卸载（零开销）、重新启用时再挂回。
- 托盘图标左键：唤起 / 收起面板。右键菜单：**启用热区**（临时全局开关）、**开机自启**、**退出**。
- 再次启动 exe 会让已运行的实例直接唤起面板（单实例）。

### 面板收起规则
- 鼠标移出面板 300ms 未返回 → 收起（正在输入框里打字时不收起）。
- 点击面板外任意处 / 窗口失焦 → 立即收起。
- `Esc` → 收起。
- 收起后焦点还给唤起前的窗口；原窗口已关闭则静默；因点击别处导致的收起不抢焦点。

### 今日层
| 操作 | 效果 |
|---|---|
| 单击任务 | 未开始 → 进行中 → 已完成 → 未开始（同一时刻仅一个“进行中”） |
| `↑` `↓` | 选择任务 |
| `Space` | 切换所选任务状态 |
| `Enter` | 行内编辑（`HH:mm 标题`，Enter 保存 / Esc 取消 / Tab 保存并返回） |
| `Delete` | 删除所选任务（无确认） |
| `Tab` | 跳到快捷输入框（输入框内再按 Tab 回列表） |
| `→` / 点顶部或展开图标 | 进入详细层（周视图） |
| `Esc` | 收起 |

- 快捷输入行：`14:00 标题`（也支持全角冒号 `14：00`）；不写时间默认当前整点；回车添加并保持焦点。
- 输入法组合输入中：回车不提交（交给 IME），Esc 先取消组合。
- 已完成任务灰显 + 删除线；进行中任务左侧有强调色条。
- 列表放不下时自动把已完成折叠为“已完成 (k)”，点击展开；今天没有任务时显示空状态。
- 面板开着跨过 00:00 会自动切到新的一天。
- 点“回到今天”可从被下钻查看的其它日期返回今天。

### 详细层（同窗口内，宽度 720）
| 操作 | 效果 |
|---|---|
| `←` `→` | 切换 Tab：周 / 月 / 年 |
| `Esc` | 逐层返回：年 → 月 → 周 → 今日层 → 收起 |
| `PageUp` / `PageDown` 或 `‹` `›` | 上一 / 下一周期（周 / 月 / 年） |
| 点“今天” | 回到当前周期 |

- **周视图**（默认）：7 列 × 24 小时时间轴，任务按开始分钟定位为短条（同一列重叠时自动并排分道），当前时间一条强调色横线，打开时自动滚到当前时间附近。点短条 → 回到该日的今日层并选中该任务。
- **月视图**：周一为首的 6×7 网格，每格 日期 + 最多 2 条任务标题 + `+N`。点某日 → 切到该日今日层。
- **年视图**：12 个月热力格（0 / 1–2 / 3–5 / 6+ 四档）+ 任务数。点某月 → 下钻到该月月视图。

## 数据与配置

均在 `%LOCALAPPDATA%\TodayPanel\`：

| 文件 | 说明 |
|---|---|
| `tasks.json` | 全部任务，单文件。任务永远属于创建那天（不自动顺延） |
| `tasks.json.bak` | 上一次成功保存的版本（每次写入前复制留下） |
| `tasks.corrupt-*.json` | 检测到损坏时原文件的备份 |
| `settings.json` | 可调参数，首次运行写入默认值 |
| `diag.log` | 本地诊断日志（启动 / 唤起延迟 / 热区与全屏状态切换） |

写入：修改后 400ms 防抖 → 先 `File.Copy` 把上一份好文件留作 `tasks.json.bak` → 再原地覆盖 `tasks.json` 并 `Flush(true)`；退出前同步落盘；失败自动重试。

> 没有用 `File.Replace`：在启用 EFS 加密的目录（部分机器的 `AppData\Local`）上 `ReplaceFile` 会稳定报 `ERROR_UNABLE_TO_REMOVE_REPLACED`。当前策略在“写一半崩溃”时同样由 `Load` 从 `.bak` 恢复，崩溃安全性等价。

损坏恢复：`tasks.json` 解析失败 → 原文件改名为 `tasks.corrupt-<时间戳>.json` → 先尝试从 `tasks.json.bak` 恢复（恢复成功会在面板内提示）；`.bak` 也无效则空列表启动并提示。提示条可点“知道了”关闭。

### settings.json

```json
{
  "dwellMs": 2000,
  "hotZoneSizePx": 40,
  "arcRadiusPx": 16,
  "moveResetPx": 30,
  "cooldownMs": 500,
  "collapseDelayMs": 300,
  "panelWidthPx": 300
}
```

修改后重启程序生效（`panelWidthPx` 限制在 280–320）。

## 主题与毛玻璃

- 深浅色跟随系统，强调色取系统强调色；系统主题变化时实时刷新（`WM_SETTINGCHANGE`）。
- 毛玻璃优先走 `SetWindowCompositionAttribute` 亚克力；不可用或失败时自动降级为纯色半透明，不报错。

## 实测（本机 1920×1080 @125%，publish 自包含版）

| 指标 | 实测 |
|---|---|
| 唤起到首帧 | 热区停留满后全程 ~2.05s；其中面板显示 + 首帧 15–60ms（目标 <200ms） |
| 面板宽度 | 今日层 415px / 详细层 940px（= 300 / 720 DIP × 1.25） |
| 鼠标移出面板 → 收起 | ~400ms（300ms 延时 + 90ms 动画） |
| 点击面板外 / Esc → 收起 | 50–80ms |
| 空闲 CPU | 0.0ms / 8s（0%） |
| 常驻内存 | 专用工作集（任务管理器“内存”）~29MB；私有提交 ~45MB；总工作集 ~107MB（其余为 .NET 共享运行时页） |

## 构建与运行

需要 .NET 8 SDK（Windows）。在项目目录执行：

```powershell
# 调试运行（apphost 需要 DOTNET_ROOT 指向 SDK 所在目录）
$env:DOTNET_ROOT = "$env:USERPROFILE\.dotnet"
& "$env:USERPROFILE\.dotnet\dotnet.exe" run -c Debug

# 发布（自包含单目录，可直接拷走运行，不依赖本机 .NET）
& "$env:USERPROFILE\.dotnet\dotnet.exe" publish -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish
```

发布包：`dist\TodayPanel-1.0.0-win-x64.zip`（约 62MB，自包含；解压后双击 `TodayPanel.exe` 即可，不依赖本机 .NET）。上面的 publish 命令可随时重新生成 `publish\` 目录。首次运行会在托盘出现图标、在 `%LOCALAPPDATA%\TodayPanel\` 生成 `settings.json`。

> `tools/` 下是开发辅助脚本：`gen-icon.ps1` 生成图标、`install-dotnet.ps1` 安装用户级 .NET 8 SDK、`test-lib.ps1` 是 E2E 输入模拟/截图测试库（PowerShell 5.1 对无 BOM 的 UTF-8 脚本按 ANSI 解析，含中文的脚本请保存为 UTF-8 with BOM）。

## 目录结构

```
App.xaml(.cs)            启动、单实例、消息窗口、托盘与热区装配
Models/TaskItem.cs       任务模型（id / date / time / title / state / createdAt）
Services/                TaskStore（存储与恢复）、SystemTheme、AppSettings、AutoStart、Diag
Native/                  MouseHook(WH_MOUSE_LL)、FullscreenWatcher、TrayIcon、Acrylic、P/Invoke
Core/HotZoneController   热区状态机（计时 / 位移重置 / 冷却 / 全屏与手动禁用）
UI/PanelWindow          面板壳、今日层、详细层、键盘流、焦点归还、动画
UI/ProgressArcWindow    独立轻量进度弧层
UI/Views/               WeekView / MonthView / YearView
```
