using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using TodayPanel.Native;
using TodayPanel.Services;
using TodayPanel.UI;

namespace TodayPanel.Core;

/// <summary>
/// 热区状态机：
///   主屏左上角不可见判定区 → 进入开始计时（进度弧）→ 停留满 dwellMs 触发面板
///   - 离开判定区 / 位移超过 MoveResetPx 均重置（位移以进入点为锚点）
///   - 面板可见期间不响应；面板收起后 cooldownMs 内不重新计时
///   - 全屏 / 游戏 / 演示模式：在进入判定区那一刻用 SHQueryUserNotificationState 即时判定，不触发
///   - 手动关闭热区（托盘）时卸载钩子，彻底零开销
/// 所有输入都来自 WH_MOUSE_LL 回调（事件驱动），没有定时轮询。
/// </summary>
public sealed class HotZoneController : IDisposable
{
    enum State { Idle, Timing, Triggered, Cooldown }

    readonly AppSettings _settings;
    readonly MouseHook _hook = new();
    readonly ProgressArcWindow _arc;
    readonly DispatcherTimer _dwellTimer;
    readonly DispatcherTimer _cooldownTimer;
    readonly Stopwatch _sw = new();

    // 指针贴到屏幕最左上角时底层坐标可能报 -1/-2，按少量容差仍算在判定区内
    const double EdgeTol = 2.5;

    State _state = State.Idle;
    Point _anchor;
    double _scale = 1.0;
    bool _manualEnabled = true;
    bool _panelVisible;
    bool _disposed;
    bool _blockedLogged;
    // 手动收起（Esc/点外/托盘）后指针可能仍停在判定区内：必须先离开再进入才重新计时，避免“关不掉”
    bool _requireReenter;
    int _clickCount;
    long _firstClick;

    public event Action? Triggered;

    /// <summary>所有全局鼠标移动（屏幕物理像素），供面板判断“鼠标是否还在面板上”。</summary>
    public event Action<Point>? GlobalMouseMove;

    public bool ManualEnabled => _manualEnabled;
    public bool EffectiveEnabled => _manualEnabled && !_disposed;

    public HotZoneController(AppSettings settings, ProgressArcWindow arc)
    {
        _settings = settings;
        _arc = arc;

        _dwellTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _dwellTimer.Tick += DwellTick;

        _cooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1, settings.CooldownMs)) };
        _cooldownTimer.Tick += CooldownTick;

        _hook.MouseMove += OnMouseMove;
        _hook.LeftReleased += OnLeftReleased;
    }

    public void Start()
    {
        UpdateScale();
        UpdateHook();
        Diag.Log($"hotzone start: dwell={_settings.DwellMs}ms zone={_settings.HotZoneSizePx}dip reset={_settings.MoveResetPx}dip cooldown={_settings.CooldownMs}ms scale={_scale:0.##}");
    }

    public void UpdateScale()
    {
        try { _scale = NativeMethods.GetDpiForSystem() / 96.0; }
        catch { _scale = 1.0; }
        _arc.Configure(_settings.ArcRadiusPx, 2.0);
    }

    public void SetManualEnabled(bool enabled)
    {
        _clickCount = 0;
        _manualEnabled = enabled;
        if (!enabled) StopTiming();
        UpdateHook();
        Diag.Log($"hotzone manual={(enabled ? "on" : "off")}");
    }

    public void OnPanelShown()
    {
        _clickCount = 0;
        _panelVisible = true;
        if (_state == State.Timing) StopTiming();
    }

    public void OnPanelHidden(bool requireReenter)
    {
        _panelVisible = false;
        if (_disposed) return;
        if (requireReenter)
        {
            // 手动收起：不进入冷却自动重计；仅当收起瞬间指针仍停在判定区内时，才要求先离开再进入
            _cooldownTimer.Stop();
            if (_state is State.Triggered or State.Cooldown) _state = State.Idle;
            _requireReenter = NativeMethods.GetCursorPos(out var cur) && InZone(new Point(cur.X, cur.Y));
            return;
        }
        if (_state == State.Triggered)
        {
            _state = State.Cooldown;
            _cooldownTimer.Stop();
            _cooldownTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, _settings.CooldownMs));
            _cooldownTimer.Start();
        }
    }

    /// <summary>锁屏/解锁/休眠恢复后强制复位，丢弃残留的计时与冷却状态。</summary>
    public void ResetState()
    {
        if (_disposed) return;
        _dwellTimer.Stop();
        _cooldownTimer.Stop();
        _arc.HideArc();
        _state = State.Idle;
        _clickCount = 0;
        _requireReenter = true;
        _blockedLogged = false;
    }

    void UpdateHook()
    {
        try
        {
            if (EffectiveEnabled)
            {
                _hook.Install();
            }
            else
            {
                StopTiming();
                _hook.Uninstall();
            }
        }
        catch (Exception ex)
        {
            Diag.Log("UpdateHook failed: " + ex.Message);
        }
    }

    bool InZone(Point p)
    {
        double size = _settings.HotZoneSizePx * _scale;
        // 主屏左上角在屏幕坐标系中固定为 (0,0)；贴边时坐标可能略小于 0，给少量容差
        return p.X >= -EdgeTol && p.Y >= -EdgeTol && p.X < size && p.Y < size;
    }

    /// <summary>进入判定区：全屏 / 游戏 / 演示模式下不触发，否则开始计时。</summary>
    bool TryBeginInZone(Point p)
    {
        if (FullscreenWatcher.IsBlockingFullscreen())
        {
            if (!_blockedLogged)
            {
                _blockedLogged = true;
                Diag.Log("hotzone blocked: fullscreen/game/presentation mode");
            }
            return false;
        }
        _blockedLogged = false;
        StartTiming(p);
        return true;
    }

    void OnLeftReleased(Point p)
    {
        if (!EffectiveEnabled || _panelVisible || !InZone(p) || FullscreenWatcher.IsBlockingFullscreen())
        {
            _clickCount = 0;
            return;
        }
        long now = Environment.TickCount64;
        if (_clickCount == 0 || now - _firstClick > 650)
        {
            _firstClick = now;
            _clickCount = 0;
        }
        if (++_clickCount < 3) return;
        _clickCount = 0;
        // 等第三次抬键送达原窗口后再激活，避免误点面板。
        _arc.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!EffectiveEnabled || _panelVisible || FullscreenWatcher.IsBlockingFullscreen()
                || !NativeMethods.GetCursorPos(out var pos) || !InZone(new Point(pos.X, pos.Y))) return;
            StopTiming();
            _cooldownTimer.Stop();
            _state = State.Triggered;
            Diag.Log("hotzone triggered by triple click");
            Triggered?.Invoke();
        }));
    }

    void OnMouseMove(Point p)
    {
        if (_disposed) return;
        GlobalMouseMove?.Invoke(p);
        if (!EffectiveEnabled) return;
        if (_panelVisible) return;

        bool inside = InZone(p);
        if (!inside) { _requireReenter = false; _clickCount = 0; }
        if (_state == State.Idle)
        {
            if (inside && !_requireReenter && !_cooldownTimer.IsEnabled) TryBeginInZone(p);
            return;
        }

        if (_state == State.Timing)
        {
            if (!inside)
            {
                StopTiming();
                return;
            }
            double reset = _settings.MoveResetPx * _scale;
            if ((p - _anchor).Length > reset) StartTiming(p); // 重置锚点与计时
        }
    }

    void StartTiming(Point p)
    {
        _state = State.Timing;
        _anchor = p;
        _sw.Restart();
        _arc.ShowArc();
        _arc.SetProgress(0);
        _dwellTimer.Start();
    }

    void StopTiming()
    {
        if (_state != State.Timing) return;
        _dwellTimer.Stop();
        _arc.HideArc();
        _state = State.Idle;
    }

    void DwellTick(object? sender, EventArgs e)
    {
        if (_state != State.Timing)
        {
            _dwellTimer.Stop();
            return;
        }
        if (!EffectiveEnabled || _panelVisible)
        {
            StopTiming();
            return;
        }
        // 计时途中若切进全屏/游戏/演示模式也立即放弃
        if (FullscreenWatcher.IsBlockingFullscreen())
        {
            StopTiming();
            return;
        }

        // 指针顶在角落静止时可能不再有鼠标移动事件：计时期间直接按当前实际光标位置判定
        if (NativeMethods.GetCursorPos(out var cur))
        {
            var p = new Point(cur.X, cur.Y);
            if (!InZone(p))
            {
                StopTiming();
                return;
            }
            double resetPx = _settings.MoveResetPx * _scale;
            if ((p - _anchor).Length > resetPx)
            {
                StartTiming(p); // 锚点与计时都重置
                return;
            }
        }

        double elapsed = _sw.Elapsed.TotalMilliseconds;
        double dwell = Math.Max(1, _settings.DwellMs);
        _arc.SetProgress(Math.Min(1, elapsed / dwell));

        if (elapsed >= dwell)
        {
            _dwellTimer.Stop();
            _arc.HideArc();
            _state = State.Triggered;
            Diag.Log($"hotzone triggered after {elapsed:0}ms");
            Triggered?.Invoke();
        }
    }

    void CooldownTick(object? sender, EventArgs e)
    {
        _cooldownTimer.Stop();
        if (_state != State.Cooldown) return;
        _state = State.Idle;
        if (_panelVisible || !EffectiveEnabled) return;
        // 冷却结束后若鼠标仍停在判定区内，直接重新开始计时
        if (_requireReenter) return;
        if (NativeMethods.GetCursorPos(out var pt))
        {
            var p = new Point(pt.X, pt.Y);
            if (InZone(p)) TryBeginInZone(p);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _dwellTimer.Stop();
        _cooldownTimer.Stop();
        _hook.Dispose();
    }
}
