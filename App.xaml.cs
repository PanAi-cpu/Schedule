using System.IO;
using System.Windows;
using System.Windows.Interop;
using TodayPanel.Core;
using TodayPanel.Native;
using TodayPanel.Services;
using TodayPanel.UI;

namespace TodayPanel;

public partial class App : Application
{
    const int WM_SETTINGCHANGE = 0x001A;
    const int WM_DISPLAYCHANGE = 0x007E;
    const int WM_CLOSE = 0x0010;

    Mutex? _mutex;
    EventWaitHandle? _showEvent;
    HwndSource? _msgSource;
    PanelWindow? _panel;
    ProgressArcWindow? _arc;
    HotZoneController? _hotzone;
    TaskStore? _store;
    TrayIcon? _tray;
    AppSettings _settings = null!;
    uint _wmTaskbarCreated;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        // 测试/隔离用：TODAYPANEL_DATA_DIR 可覆盖数据目录（正常使用不设置）
        var dataOverride = Environment.GetEnvironmentVariable("TODAYPANEL_DATA_DIR");
        Diag.Log($"data dir: {AppPaths.DataDir}{(string.IsNullOrEmpty(dataOverride) ? "" : " (override)")}");

        DispatcherUnhandledException += (_, ex) =>
        {
            Diag.Log("UNHANDLED: " + ex.Exception);
            ex.Handled = true;
        };

        // 单实例：第二次启动时让已运行的实例直接唤起面板
        _mutex = new Mutex(true, "TodayPanel.SingleInstance", out bool createdNew);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "TodayPanel.ShowEvent");
        if (!createdNew)
        {
            try { _showEvent.Set(); } catch { /* ignore */ }
            Shutdown();
            return;
        }

        try { Directory.CreateDirectory(AppPaths.DataDir); } catch { /* ignore */ }
        Diag.Log($"app start (pid={Environment.ProcessId})");

        SystemTheme.Init();
        _settings = AppSettings.Load(Path.Combine(AppPaths.DataDir, "settings.json"));
        _store = new TaskStore(AppPaths.DataDir);
        _store.Load();
        if (_store.LoadNotice != null) Diag.Log("load notice: " + _store.LoadNotice);

        // 隐藏消息窗口：接收托盘回调、TaskbarCreated、WM_SETTINGCHANGE 等广播
        var p = new HwndSourceParameters("TodayPanel.MessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP，不显示
        };
        _msgSource = new HwndSource(p);
        _msgSource.AddHook(WndProc);
        _wmTaskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        try { NativeMethods.WTSRegisterSessionNotification(_msgSource.Handle, 0); } catch { /* ignore */ }

        // 面板：预先构建并隐藏，唤起时只 Show + 激活
        _panel = new PanelWindow(_store, _settings);
        _panel.Shown += () => _hotzone?.OnPanelShown();
        _panel.Collapsed += reason => _hotzone?.OnPanelHidden(reason != CollapseReason.MouseLeave);

        // 进度弧：独立轻量层
        _arc = new ProgressArcWindow();
        _arc.Configure(_settings.ArcRadiusPx, 2.0);
        _arc.EnsureReady();

        // 热区
        _hotzone = new HotZoneController(_settings, _arc);
        _hotzone.Triggered += () => _panel.ShowPanel();
        _hotzone.GlobalMouseMove += p => _panel.OnGlobalMouseMove(p);
        _hotzone.Start();

        // 托盘
        _tray = new TrayIcon(_msgSource.Handle, "今日日程 — 鼠标停在屏幕左上角停留片刻");
        _tray.HotzoneEnabled = _hotzone.ManualEnabled;
        _tray.AutoStartEnabled = AutoStart.IsEnabled();
        _tray.LeftClick += () => _panel.ToggleFromTray();
        _tray.ToggleHotzoneRequested += on =>
        {
            _hotzone.SetManualEnabled(on);
            _tray.HotzoneEnabled = _hotzone.ManualEnabled;
        };
        _tray.ToggleAutoStartRequested += on =>
        {
            AutoStart.Set(on, AppPaths.ExePath);
            _tray.AutoStartEnabled = AutoStart.IsEnabled();
        };
        _tray.ExitRequested += () => Shutdown();

        _panel.Tray = _tray;
        _panel.WarmUp();

        // 监听“第二实例唤起”事件
        var listener = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    if (!_showEvent.WaitOne()) continue;
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_panel.IsOpen) _panel.Collapse(CollapseReason.Programmatic);
                        else _panel.ShowPanel();
                    }));
                }
                catch
                {
                    break;
                }
            }
        })
        { IsBackground = true, Name = "ShowEventListener" };
        listener.Start();
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg == _wmTaskbarCreated)
        {
            _tray?.OnTaskbarCreated();
            handled = true;
            return IntPtr.Zero;
        }
        if (_tray != null && _tray.TryHandleMessage(msg, wParam, lParam))
        {
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WM_SETTINGCHANGE)
        {
            SystemTheme.Refresh();
            _hotzone?.UpdateScale();
        }
        else if (msg == WM_DISPLAYCHANGE)
        {
            _hotzone?.UpdateScale();
        }
        else if (msg == NativeMethods.WM_WTSSESSION_CHANGE)
        {
            int ev = wParam.ToInt32();
            if (ev == NativeMethods.WTS_SESSION_LOCK || ev == NativeMethods.WTS_SESSION_UNLOCK)
            {
                Diag.Log($"session change: {(ev == NativeMethods.WTS_SESSION_LOCK ? "lock" : "unlock")}");
                ResetAfterSessionChange();
            }
        }
        else if (msg == NativeMethods.WM_POWERBROADCAST && wParam.ToInt32() == NativeMethods.PBT_APMRESUMEAUTOMATIC)
        {
            Diag.Log("power resume");
            ResetAfterSessionChange();
        }
        else if (msg == WM_CLOSE)
        {
            // 会话结束 / 注销时由系统发来
            Shutdown();
            handled = true;
        }
        return IntPtr.Zero;
    }

    void ResetAfterSessionChange()
    {
        // 锁屏/解锁/唤醒后丢弃残留的计时、冷却与展开状态，避免解锁或唤醒瞬间弹出面板
        if (_panel != null && _panel.IsOpen) _panel.Collapse(CollapseReason.Deactivated);
        _panel?.ResumeTimer();
        _hotzone?.ResetState();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        try { _store?.Flush(); } catch { /* ignore */ }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _panel?.ForceClose(); } catch { /* ignore */ }
        try { _store?.Flush(); } catch { /* ignore */ }
        try { _hotzone?.Dispose(); } catch { /* ignore */ }
        try { _tray?.Dispose(); } catch { /* ignore */ }
        try { if (_msgSource != null) NativeMethods.WTSUnRegisterSessionNotification(_msgSource.Handle); } catch { /* ignore */ }
        try { _msgSource?.Dispose(); } catch { /* ignore */ }
        try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
        try { _mutex?.Dispose(); } catch { /* ignore */ }
        Diag.Log("app exit");
        base.OnExit(e);
    }
}
