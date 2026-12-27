using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using TodayPanel.Models;
using TodayPanel.Native;
using TodayPanel.Services;
using TodayPanel.UI.Views;
using Ellipse = System.Windows.Shapes.Ellipse;
using Shape = System.Windows.Shapes.Shape;
using ShapesPath = System.Windows.Shapes.Path;

namespace TodayPanel.UI;

public enum CollapseReason { Esc, MouseLeave, Deactivated, Programmatic }

public partial class PanelWindow : Window
{
    const double Pad = 16;
    const double DetailWidth = 720;
    const double DetailMaxRatio = 0.80;
    const double TodayMaxRatio = 0.60;
    const double RowH = 34;
    const double FoldRowH = 30;
    const double HeaderBlockH = 44;
    const double FooterBlockH = 42;
    const double QuickOptionsH = 38;
    const double NoticeBlockH = 40;
    const double UndoBlockH = 34;
    const double DiaryBlockH = 88;
    const double ListPadH = 6;
    const double DragThreshold = 6;
    const double AutoScrollEdge = 24;
    const double AutoScrollStep = 8;

    static readonly DropShadowEffect DragShadow = new()
    {
        Color = Colors.Black,
        BlurRadius = 10,
        ShadowDepth = 2,
        Direction = 270,
        Opacity = 0.28,
    };

    enum Layer { Today, Detail }
    enum DetailTab { Week = 0, Month = 1, Year = 2 }

    readonly TaskStore _store;
    readonly AppSettings _settings;
    IntPtr _hwnd;
    bool _isOpen;
    bool _closing;
    Layer _layer = Layer.Today;
    DetailTab _tab = DetailTab.Week;
    DateOnly _viewDate = DateOnly.FromDateTime(DateTime.Now);
    DateOnly _focusDate = DateOnly.FromDateTime(DateTime.Now);
    bool _viewIsToday = true;
    string? _selectedId;
    string? _editingId;
    TextBox? _editBox;
    IntPtr _prevForeground;
    bool _noticeVisible;
    bool _noticeDismissed;
    bool _forceShowAll;
    double _panelW;
    double _panelH;
    bool _acrylic;
    bool _awaitingReenter;
    bool _quickExpanded;
    bool _quickCalendarOpen;
    bool _quickHasError;

    readonly List<TaskItem> _visibleTasks = new();
    readonly Dictionary<string, Border> _rowByTaskId = new();

    // 删除撤销
    TaskItem? _undoTask;
    int _undoIndex;
    readonly DispatcherTimer _undoTimer;

    // 日记
    bool _diaryLoading;
    DateOnly _diaryShownDate;

    // 拖动排序
    Border? _pendingRow;
    TaskItem? _pendingTask;
    Point _pendingStart;
    bool _dragActive;
    bool _dragSettling;
    string? _dragId;
    Border? _dragRow;
    TranslateTransform? _dragTransform;
    double _dragGrab;
    double _dragOffset;
    int _dragFrom;
    int _dragTo;
    int _scrollDir;
    DispatcherTimer? _scrollTimer;
    string? _stateAnimId;

    // 跨日自动切换被输入/拖动推迟
    bool _pendingDayRollover;
    bool _suppressFoldReset;
    bool _detailUsed;

    readonly DispatcherTimer _leaveTimer;
    readonly DispatcherTimer _reenterTimer;
    readonly DispatcherTimer _clockTimer;
    readonly DispatcherTimer _deactCheckTimer;
    readonly Stopwatch _showAge = new();
    DispatcherTimer? _sizeTimer;
    Stopwatch? _sizeSw;
    double _sizeW0, _sizeH0, _sizeW1, _sizeH1;
    int _sizeDur;

    readonly WeekView _week;
    readonly MonthView _month;
    readonly YearView _year;

    public event Action? Shown;
    public event Action<CollapseReason>? Collapsed;
    public bool IsOpen => _isOpen;
    double TodayW => _settings.PanelWidthPx;

    public PanelWindow(TaskStore store, AppSettings settings)
    {
        _store = store;
        _settings = settings;
        InitializeComponent();
        _panelW = settings.PanelWidthPx;
        _panelH = 200;

        _leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(settings.CollapseDelayMs) };
        _leaveTimer.Tick += (_, _) => { _leaveTimer.Stop(); MaybeCollapseOnLeave(); };

        // 从详细层切回今日层后面板变小、指针落在面板外：等指针重新进入面板（或超时 4 秒）再恢复“移出收起”
        _reenterTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _reenterTimer.Tick += (_, _) =>
        {
            _reenterTimer.Stop();
            _awaitingReenter = false;
            if (_isOpen && !IsCursorOverPanel() && !IsTyping && !IsDragging && !_leaveTimer.IsEnabled) StartLeaveTimer();
        };

        _clockTimer = new DispatcherTimer();
        _clockTimer.Tick += (_, _) => { _clockTimer.Stop(); UpdateClock(); UpdateNowLine(); RescheduleClock(); };

        _deactCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _deactCheckTimer.Tick += DeactCheckTick;

        _undoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _undoTimer.Tick += (_, _) =>
        {
            _undoTimer.Stop();
            if (_undoTask == null) return;
            _undoTask = null;
            if (_isOpen && _layer == Layer.Today)
            {
                double h = RefreshTodayList();
                AnimateWindowTo(TodayW, h);
            }
        };

        _week = new WeekView(DetailWidth - 32);
        _month = new MonthView();
        _year = new YearView();
        _week.Visibility = Visibility.Collapsed;
        _month.Visibility = Visibility.Collapsed;
        _year.Visibility = Visibility.Collapsed;
        ViewHost.Children.Add(_week);
        ViewHost.Children.Add(_month);
        ViewHost.Children.Add(_year);

        _week.TaskClicked += OnWeekTaskClicked;
        _month.DayClicked += OnMonthDayClicked;
        _month.LeaveGoalsRequested += () => DetailFocus.Focus();
        _month.ShiftRequested += dir => { if (_layer == Layer.Detail && _tab == DetailTab.Month) ShiftPeriod(dir); };
        _year.MonthClicked += OnYearMonthClicked;

        _store.Changed += OnStoreChanged;
        _store.SaveStateChanged += OnStoreSaveStateChanged;
        SystemTheme.Changed += OnThemeChanged;
        Activated += (_, _) => _deactCheckTimer.Stop();

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            ex |= NativeMethods.WS_EX_TOOLWINDOW;
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)ex);
            ApplyBackdrop();
        };

        Surface.MouseEnter += (_, _) =>
        {
            _leaveTimer.Stop();
            _awaitingReenter = false;
            _reenterTimer.Stop();
        };
        Surface.MouseLeave += (_, _) => OnSurfaceMouseLeave();
        QuickInput.LostKeyboardFocus += (_, _) => OnTextInputLostFocus();
        DiaryBox.LostKeyboardFocus += (_, _) => OnTextInputLostFocus();
        _diaryShownDate = DateOnly.FromDateTime(DateTime.Now);
    }

    void OnTextInputLostFocus()
    {
        _store.Flush();
        TryApplyDayRollover();
        if (_isOpen && _layer == Layer.Today && !_awaitingReenter && !IsCursorOverPanel() && !IsTyping) StartLeaveTimer();
    }

    // ======================= 生命周期 =======================

    /// <summary>启动时预热一次（隐藏不销毁），保证首次唤起的首帧延迟。</summary>
    public void WarmUp()
    {
        if (_hwnd == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
        ShowActivated = false;
        Opacity = 0.01;
        Show();
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (!_isOpen && !_closing)
            {
                Hide();
                Opacity = 1;
                ShowActivated = true;
            }
        }));
    }

    public void ShowPanel()
    {
        if (_isOpen || _closing) return;
        var sw = Stopwatch.StartNew();

        _isOpen = true;
        _prevForeground = CapturePreviousForeground();
        var today = DateOnly.FromDateTime(DateTime.Now);
        _viewDate = today;
        _focusDate = today;
        _viewIsToday = true;
        _selectedId = null;
        _editingId = null;
        _editBox = null;
        _forceShowAll = false;
        _awaitingReenter = false;
        _pendingDayRollover = false;
        _reenterTimer.Stop();
        _deactCheckTimer.Stop();
        ClearUndo();
        ResetDragState();
        _layer = Layer.Today;
        _tab = DetailTab.Week;

        TodayLayer.Visibility = Visibility.Visible;
        DetailLayer.Visibility = Visibility.Collapsed;
        TodayLayer.Opacity = 1;
        DetailLayer.Opacity = 1;

        RefreshNotice();
        LoadDiaryForViewDate();
        double h = RefreshTodayList();
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideHost.BeginAnimation(OpacityProperty, null);
        SlideTransform.Y = -26;
        SlideHost.Opacity = 0;
        ApplyPanelSize(TodayW, h);

        _showAge.Restart();
        Show();
        Activate();
        bool self = ForceForeground(_hwnd);
        FocusSelf();
        // 焦点/前台可能在激活完成后被“恢复上次焦点/上一窗口激活”覆盖，下一拍再补一次
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (!_isOpen) return;
            if (NativeMethods.GetForegroundWindow() != _hwnd) ForceForeground(_hwnd);
            if (_layer == Layer.Today && !IsTyping) FocusSelf();
        }));
        StartClock();
        BeginShowAnimation();
        {
            var fgNow = NativeMethods.GetForegroundWindow();
            Diag.Log($"show: fgIsSelf={(fgNow == _hwnd)} (force={self}) fgCls={ClassOfWindow(fgNow)}");
        }

        Shown?.Invoke();
        Diag.Log($"show prepared in {sw.ElapsedMilliseconds}ms");
        var showSw = sw;
        EventHandler? onRendering = null;
        onRendering = (_, _) =>
        {
            CompositionTarget.Rendering -= onRendering;
            if (_isOpen) Diag.Log($"first frame after show: {showSw.ElapsedMilliseconds}ms");
        };
        CompositionTarget.Rendering += onRendering;
    }

    public void ToggleFromTray()
    {
        if (_isOpen)
        {
            Collapse(CollapseReason.Programmatic);
        }
        else if (!_closing)
        {
            ShowPanel();
        }
    }

    public void Collapse(CollapseReason reason)
    {
        if (!_isOpen) return;
        _isOpen = false;
        _closing = true;
        _leaveTimer.Stop();
        _clockTimer.Stop();
        _sizeTimer?.Stop();
        _deactCheckTimer.Stop();
        _undoTimer.Stop();
        AbortDragForCollapse();
        try { _store.Flush(); } catch { /* ignore */ }

        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideHost.BeginAnimation(OpacityProperty, null);
        double y0 = SlideTransform.Y;
        double o0 = SlideHost.Opacity;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = TimeSpan.FromMilliseconds(90);
        var animY = new DoubleAnimation(y0, -20, dur) { EasingFunction = ease };
        var animO = new DoubleAnimation(o0, 0, dur);
        animO.Completed += (_, _) => FinishCollapse(reason);
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, animY);
        SlideHost.BeginAnimation(OpacityProperty, animO);
    }

    void FinishCollapse(CollapseReason reason)
    {
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        SlideHost.BeginAnimation(OpacityProperty, null);
        SlideTransform.Y = 0;
        SlideHost.Opacity = 1;

        var prev = _prevForeground;
        _prevForeground = 0;
        // 只有因为“主动收起”（Esc / 移出 / 托盘）才把焦点还给唤起前的窗口；
        // 因点击别处而失焦时，前台已经是用户点的那个窗口，不再抢焦点。原窗口已关闭时静默。
        // 必须在 Hide() 之前归还：此时本进程仍是前台，SetForegroundWindow 才不会被前台锁拒绝。
        if (reason is CollapseReason.Esc or CollapseReason.MouseLeave or CollapseReason.Programmatic)
        {
            if (prev != IntPtr.Zero && prev != _hwnd && NativeMethods.IsWindow(prev) && NativeMethods.IsWindowVisible(prev))
                ForceForeground(prev);
        }

        Hide();
        try
        {
            // 忘掉上次的焦点元素，避免下次唤起时 WPF 把焦点恢复到快捷输入框
            Keyboard.ClearFocus();
            FocusManager.SetFocusedElement(this, null);
        }
        catch
        {
            // ignore
        }

        // 还原到首次打开的状态，但只隐藏不销毁
        _layer = Layer.Today;
        _tab = DetailTab.Week;
        _editingId = null;
        _editBox = null;
        _selectedId = null;
        _viewDate = DateOnly.FromDateTime(DateTime.Now);
        _focusDate = _viewDate;
        _viewIsToday = true;
        _pendingDayRollover = false;
        TodayLayer.Visibility = Visibility.Visible;
        DetailLayer.Visibility = Visibility.Collapsed;
        if (QuickInput.Text.Length > 0) QuickInput.Text = "";
        CloseQuickComposer();
        ClearUndo();
        ResetDragState();
        _month.ResetInput();
        LoadDiaryForViewDate();
        _awaitingReenter = false;
        _reenterTimer.Stop();
        if (_detailUsed)
        {
            // 详细层用过后收起：释放其视觉对象，避免常驻内存随使用次数/视图增长
            _detailUsed = false;
            _week.ClearContent();
            _month.ClearContent();
            _year.ClearContent();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (_isOpen) return;
                try
                {
                    GC.Collect(2, GCCollectionMode.Forced, true, true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Forced, true, true);
                }
                catch
                {
                    // ignore
                }
                TrimHiddenWorkingSet();
            }));
        }
        else
        {
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (!_isOpen) TrimHiddenWorkingSet();
            }));
        }

        _closing = false;
        Diag.Log($"collapsed reason={reason}");
        Collapsed?.Invoke(reason);
    }

    /// <summary>隐藏期间把工作集页交还系统（页面仍在待命内存里，下次唤起只做软缺页）。</summary>
    static void TrimHiddenWorkingSet()
    {
        try { NativeMethods.SetProcessWorkingSetSize(NativeMethods.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1)); }
        catch { /* ignore */ }
    }

    public void ForceClose()
    {
        _isOpen = false;
        _closing = false;
        _leaveTimer.Stop();
        _reenterTimer.Stop();
        _clockTimer.Stop();
        _sizeTimer?.Stop();
        _deactCheckTimer.Stop();
        _undoTimer.Stop();
        StopAutoScroll();
        _store.Changed -= OnStoreChanged;
        _store.SaveStateChanged -= OnStoreSaveStateChanged;
        SystemTheme.Changed -= OnThemeChanged;
        Close();
    }

    // ======================= 动画与尺寸 =======================

    void ApplyPanelSize(double w, double h)
    {
        _panelW = w;
        _panelH = h;
        SlideHost.Width = w;
        SlideHost.Height = h;
        Width = w + Pad * 2;
        Height = h + Pad * 2;
    }

    void AnimateWindowTo(double w, double h, int durationMs = 165)
    {
        if (!IsVisible || durationMs <= 0)
        {
            ApplyPanelSize(w, h);
            return;
        }
        _sizeSw = Stopwatch.StartNew();
        _sizeW0 = _panelW;
        _sizeH0 = _panelH;
        _sizeW1 = w;
        _sizeH1 = h;
        _sizeDur = durationMs;
        if (_sizeTimer == null)
        {
            _sizeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
            _sizeTimer.Tick += SizeTick;
        }
        _sizeTimer.Start();
    }

    void SizeTick(object? sender, EventArgs e)
    {
        if (_sizeSw == null || _sizeTimer == null) return;
        double t = Math.Min(1, _sizeSw.Elapsed.TotalMilliseconds / _sizeDur);
        double k = 1 - Math.Pow(1 - t, 3);
        ApplyPanelSize(_sizeW0 + (_sizeW1 - _sizeW0) * k, _sizeH0 + (_sizeH1 - _sizeH0) * k);
        if (t >= 1)
        {
            _sizeTimer.Stop();
            ApplyPanelSize(_sizeW1, _sizeH1);
        }
    }

    void BeginShowAnimation()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SlideTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-26, 0, TimeSpan.FromMilliseconds(120)) { EasingFunction = ease });
        SlideHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
    }

    // ======================= 焦点 =======================

    static IntPtr CapturePreviousForeground()
    {
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return IntPtr.Zero;
        var sb = new StringBuilder(128);
        NativeMethods.GetClassName(fg, sb, sb.Capacity);
        var cls = sb.ToString();
        // 任务栏 / 开始菜单 / 桌面等外壳窗口不算“需要归还的窗口”
        if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW"
            or "MultitaskingViewFrame" or "ForegroundStaging" or "Windows.UI.Core.CoreWindow"
            or "XamlExplorerHostIslandWindow")
            return IntPtr.Zero;
        return fg;
    }

    static bool ForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (NativeMethods.GetForegroundWindow() == hwnd) return true;

        // 先直接试：进程持有全局鼠标钩子时通常可以直接成功
        NativeMethods.BringWindowToTop(hwnd);
        NativeMethods.SetForegroundWindow(hwnd);
        if (NativeMethods.GetForegroundWindow() == hwnd) return true;

        // 被前台锁拒绝时：短暂附到当前前台线程的输入队列再试（用完立即分离）
        var fg = NativeMethods.GetForegroundWindow();
        uint fgThread = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;
        uint cur = NativeMethods.GetCurrentThreadId();
        bool attached = false;
        if (fgThread != 0 && fgThread != cur) attached = NativeMethods.AttachThreadInput(cur, fgThread, true);
        NativeMethods.BringWindowToTop(hwnd);
        NativeMethods.SetForegroundWindow(hwnd);
        if (attached) NativeMethods.AttachThreadInput(cur, fgThread, false);
        if (NativeMethods.GetForegroundWindow() == hwnd) return true;

        try { NativeMethods.SwitchToThisWindow(hwnd, true); } catch { /* ignore */ }
        return NativeMethods.GetForegroundWindow() == hwnd;
    }

    /// <summary>把键盘焦点放到当前层的“列表焦点落点”（不能依赖 Window.Focus：窗口已激活时它不会把焦点从内部控件移走）。</summary>
    void FocusSelf()
    {
        try
        {
            if (_layer == Layer.Today)
                TodayScroll.Focus();
            else
                DetailFocus.Focus();
        }
        catch (Exception ex)
        {
            Diag.Log("FocusSelf ex: " + ex.Message);
        }
    }

    // ======================= 主题 / 毛玻璃 =======================

    void ApplyBackdrop()
    {
        if (_hwnd == IntPtr.Zero) return;
        _acrylic = Acrylic.TryEnable(_hwnd, SystemTheme.IsDark);
        Diag.Log($"acrylic={(_acrylic ? "on" : "off")} dark={SystemTheme.IsDark}");
        ApplySurfaceBrush();
    }

    void ApplySurfaceBrush()
    {
        if (_acrylic)
        {
            // 系统毛玻璃已经糊了一层，表面只留薄薄一层色调
            var c = SystemTheme.IsDark
                ? Color.FromArgb(0x7A, 0x1E, 0x1F, 0x22)
                : Color.FromArgb(0x7A, 0xFF, 0xFF, 0xFF);
            SurfaceBg.Background = new SolidColorBrush(c);
        }
        else
        {
            SurfaceBg.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        }
    }

    void OnThemeChanged()
    {
        if (_hwnd != 0)
        {
            // 重新读取主题后再套一次
            ApplyBackdrop();
        }
        if (!_isOpen) return;
        if (_layer == Layer.Today)
        {
            double h = RefreshTodayList();
            ApplyPanelSize(TodayW, h);
        }
        else
        {
            RefreshDetail();
        }
    }

    // ======================= 今日层 =======================

    bool IsTyping => QuickInput.IsKeyboardFocused
        || QuickTime.IsKeyboardFocused
        || QuickDate.IsKeyboardFocusWithin
        || _quickCalendarOpen
        || DiaryBox.IsKeyboardFocused
        || (_editBox != null && _editBox.IsKeyboardFocused)
        || (_layer == Layer.Detail && _month.IsTyping);

    bool IsDragging => _dragActive || _dragSettling;

    void RefreshNotice()
    {
        string? saveErr = _store.SaveError;
        string? text = saveErr != null
            ? saveErr
            : (!_noticeDismissed && !string.IsNullOrEmpty(_store.LoadNotice) ? _store.LoadNotice : null);
        bool show = text != null;
        _noticeVisible = show;
        NoticeBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) NoticeText.Text = text!;
        NoticeDismissBtn.Visibility = saveErr != null ? Visibility.Collapsed : Visibility.Visible;
    }

    void OnStoreSaveStateChanged()
    {
        if (!_isOpen) return;
        RefreshNotice();
        if (_layer == Layer.Today)
        {
            double h = RefreshTodayList();
            AnimateWindowTo(TodayW, h);
        }
    }

    void UpdateHeader()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        DateText.Text = _viewDate.Year == today.Year
            ? $"{_viewDate.Month}月{_viewDate.Day}日 {Ui.WeekdayName(_viewDate)}"
            : $"{_viewDate.Year}年{_viewDate.Month}月{_viewDate.Day}日 {Ui.WeekdayName(_viewDate)}";
        BackTodayBtn.Visibility = _viewDate != today ? Visibility.Visible : Visibility.Collapsed;
        ClockText.Text = DateTime.Now.ToString("HH:mm");
    }

    /// <summary>重建今日列表并返回期望的今日层面板高度（DIP）。</summary>
    double RefreshTodayList()
    {
        UpdateHeader();
        _visibleTasks.Clear();
        _rowByTaskId.Clear();
        TaskList.Children.Clear();
        _editBox = null;

        UpdateDiaryUi();
        UndoBar.Visibility = _undoTask != null ? Visibility.Visible : Visibility.Collapsed;
        if (_undoTask != null) UndoText.Text = $"已删除「{Shorten(_undoTask.Title, 14)}」";

        var tasks = _store.ForDate(_viewDate);
        double workH = SystemParameters.WorkArea.Height;
        double maxH = Math.Max(200, workH * TodayMaxRatio);
        double noticeBlock = _noticeVisible ? NoticeBlockH : 0;
        double undoBlock = _undoTask != null ? UndoBlockH : 0;
        double fixedH = HeaderBlockH + FooterBlockH + (_quickExpanded ? QuickOptionsH : 0) + (_quickHasError ? 17 : 0) + DiaryBlockH + noticeBlock + undoBlock;

        int capacity = Math.Max(1, (int)Math.Floor((maxH - fixedH - ListPadH) / RowH));
        bool foldDone = false;
        List<TaskItem> visible = tasks;
        if (tasks.Count > capacity && !_forceShowAll)
        {
            var done = tasks.Where(t => t.State == TaskState.Done).ToList();
            if (done.Count > 0)
            {
                foldDone = true;
                visible = tasks.Where(t => t.State != TaskState.Done).ToList();
            }
        }
        if (foldDone && _selectedId != null && visible.All(t => t.Id != _selectedId)) _selectedId = null;

        double listH;
        if (tasks.Count == 0)
        {
            listH = 84;
            var empty = new StackPanel { Margin = new Thickness(0, 16, 0, 12), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new TextBlock
            {
                Text = _viewIsToday ? "今天还没有任务" : "这一天还没有任务",
                FontSize = 12.5,
                HorizontalAlignment = HorizontalAlignment.Center,
            }.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary"));
            empty.Children.Add(new TextBlock
            {
                Text = "点下方添加日程，先写标题",
                FontSize = 11,
                Margin = new Thickness(0, 5, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            }.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary"));
            TaskList.Children.Add(empty);
        }
        else
        {
            foreach (var t in visible)
            {
                _visibleTasks.Add(t);
                Border row = _editingId == t.Id ? BuildEditRow(t) : BuildRow(t);
                _rowByTaskId[t.Id] = row;
                TaskList.Children.Add(row);
            }
            if (foldDone)
            {
                int doneCount = tasks.Count(t => t.State == TaskState.Done);
                TaskList.Children.Add(BuildFoldRow(doneCount));
            }
            listH = visible.Count * RowH + (foldDone ? FoldRowH : 0) + ListPadH;
        }

        double desired = Math.Min(fixedH + listH, maxH);
        desired = Math.Max(desired, 132);
        return Math.Ceiling(desired);
    }

    Border BuildRow(TaskItem t)
    {
        bool selected = t.Id == _selectedId;
        var row = new Border
        {
            Height = RowH,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 0, 6, 0),
            Background = Brushes.Transparent,
            Tag = t,
            Cursor = Cursors.Hand,
        };
        if (selected) row.SR(Border.BackgroundProperty, "Brush.Selected");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });

        // 进行中的左侧强调色条
        var bar = new Border
        {
            Width = 3,
            Height = 16,
            CornerRadius = new CornerRadius(1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = t.State == TaskState.Doing ? Visibility.Visible : Visibility.Collapsed,
        }.SR(Border.BackgroundProperty, "Brush.Accent");
        Grid.SetColumn(bar, 0);
        grid.Children.Add(bar);

        var time = new TextBlock
        {
            Text = t.Time,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        }.SR(TextBlock.ForegroundProperty, t.State == TaskState.Done ? "Brush.TextTertiary" : "Brush.TextSecondary");
        Typography.SetNumeralAlignment(time, FontNumeralAlignment.Tabular);
        Grid.SetColumn(time, 1);
        grid.Children.Add(time);

        var title = new TextBlock
        {
            Text = t.Title,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(4, 0, 4, 0),
        }.SR(TextBlock.ForegroundProperty, t.State == TaskState.Done ? "Brush.Done" : "Brush.Text");
        if (t.State == TaskState.Done) title.TextDecorations = TextDecorations.Strikethrough;
        Grid.SetColumn(title, 2);
        grid.Children.Add(title);

        var icon = BuildStateIcon(t.State);
        Grid.SetColumn(icon, 3);
        grid.Children.Add(icon);
        if (_stateAnimId == t.Id)
        {
            _stateAnimId = null;
            icon.RenderTransformOrigin = new Point(0.5, 0.5);
            var st = new ScaleTransform(0.55, 0.55);
            icon.RenderTransform = st;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(130);
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1, dur) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, 1, dur) { EasingFunction = ease });
        }

        row.Child = grid;

        row.MouseEnter += (_, _) =>
        {
            if (_dragActive && _dragId == t.Id) return;
            row.SR(Border.BackgroundProperty, t.Id == _selectedId ? "Brush.Selected" : "Brush.Hover");
        };
        row.MouseLeave += (_, _) =>
        {
            if (_dragActive && _dragId == t.Id) return;
            if (t.Id == _selectedId) row.SR(Border.BackgroundProperty, "Brush.Selected");
            else row.Background = Brushes.Transparent;
        };
        row.PreviewMouseLeftButtonDown += (_, e) => OnRowMouseDown(row, t, e);
        row.PreviewMouseMove += (_, e) => OnRowMouseMove(row, t, e);
        row.PreviewMouseLeftButtonUp += (_, e) => OnRowMouseUp(row, t, e);
        row.LostMouseCapture += (_, _) => OnRowLostCapture(row, t);
        return row;
    }

    // ======================= 拖动排序 =======================

    void OnRowMouseDown(Border row, TaskItem t, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_editingId == t.Id) return;
        if (IsTyping) FocusSelf(); // 把键盘焦点从输入框收回列表
        _selectedId = t.Id;
        ApplySelectionVisuals();
        if (_dragSettling) return;
        _pendingRow = row;
        _pendingTask = t;
        _pendingStart = e.GetPosition(TaskList);
        row.CaptureMouse();
    }

    void OnRowMouseMove(Border row, TaskItem t, MouseEventArgs e)
    {
        if (_dragActive && _dragId == t.Id)
        {
            UpdateDrag();
            return;
        }
        if (!ReferenceEquals(_pendingRow, row) || !ReferenceEquals(_pendingTask, t)) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ClearPending();
            return;
        }
        if (_dragActive) return;
        var pos = e.GetPosition(TaskList);
        if ((pos - _pendingStart).Length < DragThreshold) return;
        BeginDrag(row, t, pos);
        UpdateDrag();
    }

    void OnRowMouseUp(Border row, TaskItem t, MouseButtonEventArgs e)
    {
        if (_dragActive && _dragId == t.Id)
        {
            e.Handled = true;
            if (_dragSettling) return;
            FinishDrag();
            return;
        }
        if (!ReferenceEquals(_pendingRow, row)) return;
        e.Handled = true;
        ClearPending();
        if (row.IsMouseCaptured) row.ReleaseMouseCapture();
        _selectedId = t.Id;
        if (_editingId == t.Id) return;
        _editingId = null;
        _stateAnimId = t.Id;
        _store.CycleState(t); // 触发 Changed → 重建列表
    }

    void OnRowLostCapture(Border row, TaskItem t)
    {
        if (ReferenceEquals(_pendingRow, row) && !_dragActive) ClearPending();
        else if (_dragActive && _dragId == t.Id) CancelDrag();
    }

    void ClearPending()
    {
        _pendingRow = null;
        _pendingTask = null;
    }

    void ApplySelectionVisuals()
    {
        foreach (var kv in _rowByTaskId)
        {
            if (kv.Key == _selectedId) kv.Value.SR(Border.BackgroundProperty, "Brush.Selected");
            else if (!ReferenceEquals(kv.Value, _dragRow)) kv.Value.Background = Brushes.Transparent;
        }
    }

    void EnsureRowTranslate(Border row)
    {
        if (row.RenderTransform is not TranslateTransform || row.RenderTransform.IsFrozen)
            row.RenderTransform = new TranslateTransform(0, 0);
    }

    void BeginDrag(Border row, TaskItem t, Point pos)
    {
        int from = _visibleTasks.FindIndex(x => x.Id == t.Id);
        if (from < 0) { ClearPending(); return; }
        ClearPending();
        _dragActive = true;
        _dragSettling = false;
        _dragId = t.Id;
        _dragRow = row;
        _dragFrom = from;
        _dragTo = from;
        _dragGrab = pos.Y - from * RowH; // 指针在行内的抓取偏移
        _dragOffset = 0;
        _selectedId = t.Id;

        foreach (var r in _rowByTaskId.Values) EnsureRowTranslate(r);
        _dragTransform = (TranslateTransform)row.RenderTransform;
        _dragTransform.Y = 0;
        Panel.SetZIndex(row, 50);
        row.SR(Border.BackgroundProperty, "Brush.Selected");
        row.Effect = DragShadow;
        try { row.Cursor = Cursors.SizeNS; } catch { /* ignore */ }
        // 拖动开始：取消任何待触发的移出收起
        _leaveTimer.Stop();
        Diag.Log($"drag begin: idx={from}");
    }

    void UpdateDrag()
    {
        if (!_dragActive || _dragRow == null || _dragTransform == null || _visibleTasks.Count == 0) return;
        int n = _visibleTasks.Count;
        var p = Mouse.GetPosition(TaskList);
        double raw = p.Y - _dragGrab - _dragFrom * RowH;
        double minOffset = -_dragFrom * RowH;
        double maxOffset = (n - 1 - _dragFrom) * RowH;
        _dragOffset = Math.Clamp(raw, minOffset, maxOffset);
        _dragTransform.Y = _dragOffset;

        double center = _dragFrom * RowH + _dragOffset + RowH / 2;
        int to = (int)Math.Floor(center / RowH);
        to = Math.Clamp(to, 0, n - 1);
        if (to != _dragTo)
        {
            _dragTo = to;
            AnimateDragShifts();
        }
        UpdateAutoScroll();
    }

    void AnimateDragShifts()
    {
        if (!_dragActive) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(110);
        for (int i = 0; i < _visibleTasks.Count; i++)
        {
            var t = _visibleTasks[i];
            if (t.Id == _dragId) continue;
            if (!_rowByTaskId.TryGetValue(t.Id, out var row)) continue;
            EnsureRowTranslate(row);
            if (row.RenderTransform is not TranslateTransform tt) continue;
            double target = 0;
            if (_dragTo > _dragFrom && i > _dragFrom && i <= _dragTo) target = -RowH;
            else if (_dragTo < _dragFrom && i >= _dragTo && i < _dragFrom) target = RowH;
            double fromY = tt.Y;
            if (Math.Abs(fromY - target) < 0.01 && tt.HasAnimatedProperties == false) continue;
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, target, dur) { EasingFunction = ease });
        }
    }

    void UpdateAutoScroll()
    {
        if (!_dragActive) { StopAutoScroll(); return; }
        var sp = Mouse.GetPosition(TodayScroll);
        int dir = 0;
        if (sp.Y < AutoScrollEdge && TodayScroll.VerticalOffset > 0) dir = -1;
        else if (sp.Y > TodayScroll.ActualHeight - AutoScrollEdge && TodayScroll.VerticalOffset < TodayScroll.ScrollableHeight) dir = 1;
        if (dir == 0) { StopAutoScroll(); return; }
        _scrollDir = dir;
        if (_scrollTimer == null)
        {
            _scrollTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _scrollTimer.Tick += AutoScrollTick;
        }
        if (!_scrollTimer.IsEnabled) _scrollTimer.Start();
    }

    void AutoScrollTick(object? sender, EventArgs e)
    {
        if (!_dragActive)
        {
            StopAutoScroll();
            return;
        }
        double target = Math.Clamp(TodayScroll.VerticalOffset + _scrollDir * AutoScrollStep, 0, TodayScroll.ScrollableHeight);
        TodayScroll.ScrollToVerticalOffset(target);
        UpdateDrag();
    }

    void StopAutoScroll()
    {
        if (_scrollTimer != null && _scrollTimer.IsEnabled) _scrollTimer.Stop();
        _scrollDir = 0;
    }

    void FinishDrag()
    {
        if (!_dragActive) return;
        StopAutoScroll();
        int from = _dragFrom, to = _dragTo;
        if (from == to || _dragTransform == null)
        {
            // 没换位置：直接还原视觉
            var rr = _dragRow;
            _dragActive = false;
            _dragSettling = false;
            if (rr != null && rr.IsMouseCaptured) rr.ReleaseMouseCapture();
            ResetDragState();
            RebuildTodayVisuals();
            ResumeLeaveIfOutside();
            return;
        }
        _dragActive = false;
        _dragSettling = true;
        if (_dragRow != null && _dragRow.IsMouseCaptured) _dragRow.ReleaseMouseCapture();

        var anim = new DoubleAnimation(_dragTransform.Y, (to - from) * RowH, TimeSpan.FromMilliseconds(110))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        anim.Completed += (_, _) =>
        {
            if (!_dragSettling) return;
            CommitDragOrder(from, to);
            ResetDragState();
            ResumeLeaveIfOutside();
            Diag.Log($"drag end: {from}->{to}");
        };
        _dragTransform.BeginAnimation(TranslateTransform.YProperty, anim);
    }

    void CancelDrag()
    {
        if (!_dragActive && !_dragSettling && _pendingRow == null) return;
        var rr = _dragRow;
        _dragActive = false;
        _dragSettling = false;
        ClearPending();
        if (rr != null && rr.IsMouseCaptured) rr.ReleaseMouseCapture();
        ResetDragState();
        RebuildTodayVisuals();
        ResumeLeaveIfOutside();
        Diag.Log("drag cancel");
    }

    void CommitDragOrder(int from, int to)
    {
        var visibleIds = _visibleTasks.Select(t => t.Id).ToList();
        if (from < 0 || from >= visibleIds.Count || to < 0 || to >= visibleIds.Count) return;
        string movedId = visibleIds[from];
        visibleIds.RemoveAt(from);
        visibleIds.Insert(to, movedId);
        var full = _store.ForDate(_viewDate).ToList();
        var visibleSet = new HashSet<string>(visibleIds);
        // 折叠中的已完成任务维持在可见任务之后，保持原有相对顺序
        var doneIds = full.Where(t => t.State == TaskState.Done && !visibleSet.Contains(t.Id)).Select(t => t.Id);
        _selectedId = movedId;
        _suppressFoldReset = true;
        _store.ApplyOrder(_viewDate, visibleIds.Concat(doneIds).ToList()); // Changed → 重建列表
    }

    void MoveSelectedOrder(int delta)
    {
        var t = SelectedTask();
        if (t == null) return;
        int from = _visibleTasks.FindIndex(x => x.Id == t.Id);
        int to = from + delta;
        if (from < 0 || to < 0 || to >= _visibleTasks.Count) return;
        var visibleIds = _visibleTasks.Select(x => x.Id).ToList();
        visibleIds.RemoveAt(from);
        visibleIds.Insert(to, t.Id);
        var full = _store.ForDate(_viewDate).ToList();
        var visibleSet = new HashSet<string>(visibleIds);
        var doneIds = full.Where(x => x.State == TaskState.Done && !visibleSet.Contains(x.Id)).Select(x => x.Id);
        _selectedId = t.Id;
        _suppressFoldReset = true;
        _store.ApplyOrder(_viewDate, visibleIds.Concat(doneIds).ToList());
        Diag.Log($"keyboard move: {from}->{to}");
    }

    void ResetDragState()
    {
        StopAutoScroll();
        ClearPending();
        _dragActive = false;
        _dragSettling = false;
        _dragId = null;
        _dragRow = null;
        _dragTransform = null;
        _dragGrab = 0;
        _dragOffset = 0;
        _dragFrom = 0;
        _dragTo = 0;
    }

    void AbortDragForCollapse()
    {
        bool settlingWithMove = _dragSettling && _dragFrom != _dragTo;
        int from = _dragFrom, to = _dragTo;
        ResetDragState();
        if (settlingWithMove) CommitDragOrder(from, to);
    }

    void RebuildTodayVisuals()
    {
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            ApplyPanelSize(TodayW, h);
        }
    }

    FrameworkElement BuildStateIcon(TaskState state)
    {
        var box = new Grid { Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center };
        switch (state)
        {
            case TaskState.Todo:
            {
                var ring = new Ellipse
                {
                    Width = 11,
                    Height = 11,
                    StrokeThickness = 1.3,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }.SR(Shape.StrokeProperty, "Brush.TextTertiary");
                box.Children.Add(ring);
                break;
            }
            case TaskState.Doing:
            {
                var ring = new Ellipse
                {
                    Width = 11,
                    Height = 11,
                    StrokeThickness = 1.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }.SR(Shape.StrokeProperty, "Brush.Accent");
                var dot = new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }.SR(Shape.FillProperty, "Brush.Accent");
                box.Children.Add(ring);
                box.Children.Add(dot);
                break;
            }
            default:
            {
                var disc = new Ellipse
                {
                    Width = 12,
                    Height = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }.SR(Shape.FillProperty, "Brush.Accent");
                var check = new ShapesPath
                {
                    Data = Geometry.Parse("M 4.6,8.3 L 7,10.7 L 11.5,5.9"),
                    StrokeThickness = 1.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Width = 16,
                    Height = 16,
                    Stretch = Stretch.None,
                }.SR(Shape.StrokeProperty, "Brush.OnAccent");
                box.Children.Add(disc);
                box.Children.Add(check);
                break;
            }
        }
        return box;
    }

    Border BuildFoldRow(int doneCount)
    {
        var text = new TextBlock
        {
            Text = $"已完成 ({doneCount}) · 点击展开",
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        }.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        var row = new Border
        {
            Height = FoldRowH,
            CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = text,
        };
        row.MouseEnter += (_, _) => row.SR(Border.BackgroundProperty, "Brush.Hover");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _forceShowAll = true;
            if (_isOpen && _layer == Layer.Today)
            {
                double h = RefreshTodayList();
                AnimateWindowTo(TodayW, h);
            }
        };
        return row;
    }

    Border BuildEditRow(TaskItem t)
    {
        var tb = new TextBox
        {
            Text = $"{t.Time} {t.Title}",
            FontSize = 13,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(6, 7, 6, 7),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 6, 0),
            Tag = t,
        }.SR(TextBox.ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent").SR(TextBox.SelectionBrushProperty, "Brush.Accent");

        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.ImeProcessed) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CommitEdit(t, tb.Text);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelEdit();
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                CommitEdit(t, tb.Text);
            }
        };
        tb.LostKeyboardFocus += (_, _) =>
        {
            if (_editingId != t.Id) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_editingId == t.Id) CancelEdit();
            }));
        };

        _editBox = tb;
        var host = new Border
        {
            Height = RowH,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(2, 0, 2, 0),
            Child = tb,
        }.SR(Border.BackgroundProperty, "Brush.Selected");

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_editBox == tb && _editingId == t.Id)
            {
                tb.Focus();
                tb.SelectAll();
            }
        }));
        return host;
    }

    TaskItem? SelectedTask()
    {
        if (_selectedId == null) return null;
        return _visibleTasks.FirstOrDefault(t => t.Id == _selectedId);
    }

    void MoveSelection(int delta)
    {
        if (_visibleTasks.Count == 0) return;
        int idx = _selectedId == null ? -1 : _visibleTasks.FindIndex(t => t.Id == _selectedId);
        if (idx < 0) idx = delta > 0 ? 0 : _visibleTasks.Count - 1;
        else idx = Math.Clamp(idx + delta, 0, _visibleTasks.Count - 1);
        _selectedId = _visibleTasks[idx].Id;
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            ApplyPanelSize(TodayW, h);
            ScrollSelectedIntoView();
        }
    }

    void ScrollSelectedIntoView()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_selectedId != null && _rowByTaskId.TryGetValue(_selectedId, out var row)) row.BringIntoView();
        }));
    }

    void StartEdit(TaskItem t)
    {
        _editingId = t.Id;
        _selectedId = t.Id;
        if (_isOpen && _layer == Layer.Today) RefreshTodayList();
    }

    void CommitEdit(TaskItem t, string text)
    {
        if (_editingId != t.Id) return;
        var def = TimeSpan.FromHours(DateTime.Now.Hour);
        if (QuickParser.TryParse(text, def, out var time, out var title))
        {
            _editingId = null;
            _editBox = null;
            _store.Update(t, time, title); // 触发 Changed → 重建
        }
        else if (string.IsNullOrWhiteSpace(text))
        {
            CancelEdit();
        }
        else
        {
            // 无效输入：保持编辑状态
            _editBox?.Focus();
            _editBox?.SelectAll();
        }
    }

    void CancelEdit()
    {
        if (_editingId == null) return;
        _editingId = null;
        _editBox = null;
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            ApplyPanelSize(TodayW, h);
        }
        FocusSelf();
    }

    void DeleteTask(TaskItem t)
    {
        var list = _store.ForDate(_viewDate);
        int idx = list.FindIndex(x => x.Id == t.Id);
        string? next = null;
        if (list.Count > 1)
        {
            int ni = idx < list.Count - 1 ? idx + 1 : idx - 1;
            next = list[ni].Id;
        }
        _selectedId = next;
        _undoTask = t;
        _undoIndex = Math.Max(0, idx);
        _undoTimer.Stop();
        _undoTimer.Interval = TimeSpan.FromSeconds(6);
        _undoTimer.Start();
        _store.Remove(t);
    }

    void PerformUndo()
    {
        if (_undoTask == null) return;
        var t = _undoTask;
        int idx = _undoIndex;
        ClearUndo();
        _selectedId = t.Id;
        _store.Restore(t, idx);
    }

    void ClearUndo()
    {
        _undoTask = null;
        _undoTimer.Stop();
        if (UndoBar != null) UndoBar.Visibility = Visibility.Collapsed;
    }

    static string Shorten(string s, int max)
    {
        s ??= "";
        return s.Length <= max ? s : s[..max] + "…";
    }

    void OnStoreChanged()
    {
        if (!_isOpen) return;
        if (_suppressFoldReset) _suppressFoldReset = false;
        else _forceShowAll = false;
        if (_layer == Layer.Today)
        {
            double h = RefreshTodayList();
            AnimateWindowTo(TodayW, h);
            if (_editingId != null || _selectedId != null) ScrollSelectedIntoView();
        }
        else
        {
            RefreshDetail();
        }
    }

    void OnSurfaceMouseLeave()
    {
        if (!_isOpen) return;
        if (_awaitingReenter) return;
        if (IsTyping) return; // 正在输入时不因鼠标移出而收起
        if (IsDragging) return; // 拖动中不收起
        StartLeaveTimer();
    }

    void StartLeaveTimer()
    {
        _leaveTimer.Stop();
        _leaveTimer.Interval = TimeSpan.FromMilliseconds(_settings.CollapseDelayMs);
        _leaveTimer.Start();
    }

    // 注：鼠标在面板外的持续移动不会重置 _leaveTimer（OnGlobalMouseMove 仅在计时器未运行时启动它）

    bool IsPointOverPanel(Point ptPhysical)
    {
        try
        {
            var tl = Surface.PointToScreen(new Point(0, 0));
            var br = Surface.PointToScreen(new Point(Surface.ActualWidth, Surface.ActualHeight));
            return ptPhysical.X >= tl.X && ptPhysical.X < br.X && ptPhysical.Y >= tl.Y && ptPhysical.Y < br.Y;
        }
        catch
        {
            return Surface.IsMouseOver;
        }
    }

    bool IsCursorOverPanel()
    {
        // 面板可能出现在静止的鼠标下方，此时 WPF 的 IsMouseOver / MouseLeave 并不可靠，直接按屏幕坐标判断
        if (!NativeMethods.GetCursorPos(out var pt)) return Surface.IsMouseOver;
        return IsPointOverPanel(new Point(pt.X, pt.Y));
    }

    /// <summary>来自全局鼠标钩子的移动（屏幕物理像素）。面板可见时用它维护“移出 300ms 收起”。</summary>
    public void OnGlobalMouseMove(Point pt)
    {
        if (!_isOpen) return;
        if (IsPointOverPanel(pt))
        {
            _leaveTimer.Stop();
            _awaitingReenter = false;
            _reenterTimer.Stop();
            return;
        }
        if (_awaitingReenter) return;
        if (!IsTyping && !IsDragging && !_leaveTimer.IsEnabled) StartLeaveTimer();
    }

    /// <summary>
    /// 详细层切回今日层（或从周/月点进某个日期）后面板区域变小，指针往往落在新面板之外。
    /// 此时不立即按“移出收起”处理：等指针重新进入面板一次（或 4 秒超时）再恢复。
    /// </summary>
    void BeginAwaitReenter(double targetTodayHeightDip)
    {
        _leaveTimer.Stop();
        _reenterTimer.Stop();
        bool insideTarget = false;
        if (NativeMethods.GetCursorPos(out var pt))
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                insideTarget = pt.X >= 0 && pt.Y >= 0
                    && pt.X < TodayW * dpi.DpiScaleX && pt.Y < targetTodayHeightDip * dpi.DpiScaleY;
            }
            catch
            {
                insideTarget = IsCursorOverPanel();
            }
        }
        _awaitingReenter = !insideTarget;
        if (_awaitingReenter) _reenterTimer.Start();
    }

    void MaybeCollapseOnLeave()
    {
        if (!_isOpen) return;
        if (_awaitingReenter) return;
        if (Surface.IsMouseOver || IsCursorOverPanel()) return;
        if (IsTyping || IsDragging) return;
        Collapse(CollapseReason.MouseLeave);
    }

    void ResumeLeaveIfOutside()
    {
        TryApplyDayRollover();
        if (_isOpen && _layer == Layer.Today && !_awaitingReenter && !IsCursorOverPanel() && !IsTyping && !IsDragging && !_leaveTimer.IsEnabled)
            StartLeaveTimer();
    }

    void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm");
        var today = DateOnly.FromDateTime(now);
        if (_isOpen && _layer == Layer.Today && _viewIsToday && _viewDate != today)
        {
            // 跨过 00:00：正在输入或拖动时先推迟，等忙完再切，避免把日记/列表切走
            if (IsTyping || IsDragging)
            {
                _pendingDayRollover = true;
                return;
            }
            ApplyDayRollover(today);
        }
    }

    void TryApplyDayRollover()
    {
        if (!_pendingDayRollover) return;
        if (!_isOpen || _layer != Layer.Today || !_viewIsToday) { _pendingDayRollover = false; return; }
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_viewDate == today) { _pendingDayRollover = false; return; }
        if (IsTyping || IsDragging) return;
        ApplyDayRollover(today);
    }

    void ApplyDayRollover(DateOnly today)
    {
        _pendingDayRollover = false;
        _viewDate = today;
        _focusDate = today;
        _viewIsToday = true;
        _selectedId = null;
        _editingId = null;
        _editBox = null;
        ClearUndo();
        LoadDiaryForViewDate();
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            AnimateWindowTo(TodayW, h);
        }
    }

    void StartClock()
    {
        _clockTimer.Stop();
        UpdateClock();
        RescheduleClock();
    }

    void RescheduleClock()
    {
        var now = DateTime.Now;
        double ms = (60 - now.Second) * 1000 - now.Millisecond + 40;
        _clockTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(200, ms));
        _clockTimer.Start();
    }

    void UpdateNowLine()
    {
        if (_isOpen && _layer == Layer.Detail && _tab == DetailTab.Week) _week.UpdateNow(DateTime.Now);
    }

    // ======================= 详细层 =======================

    void ExpandToDetail()
    {
        if (_layer != Layer.Today || !_isOpen) return;
        if (_editingId != null) CancelEdit();
        ClearUndo();
        _store.Flush();
        _layer = Layer.Detail;
        _detailUsed = true;
        _focusDate = _viewDate;
        _tab = DetailTab.Week;
        TodayLayer.Visibility = Visibility.Collapsed;
        DetailLayer.Visibility = Visibility.Visible;
        RefreshDetail();
        double targetH = Math.Min(SystemParameters.WorkArea.Height * DetailMaxRatio, 668);
        AnimateWindowTo(DetailWidth, Math.Max(targetH, 380));
        FocusSelf();
    }

    void CollapseToTodayFromDetail()
    {
        _month.PrepareLeave();
        _layer = Layer.Today;
        _viewDate = _focusDate;
        _viewIsToday = _viewDate == DateOnly.FromDateTime(DateTime.Now);
        _tab = DetailTab.Week;
        _selectedId = null;
        ClearUndo();
        DetailLayer.Visibility = Visibility.Collapsed;
        TodayLayer.Visibility = Visibility.Visible;
        LoadDiaryForViewDate();
        double h = RefreshTodayList();
        AnimateWindowTo(TodayW, h);
        BeginAwaitReenter(h);
        FocusSelf();
    }

    void SetTab(DetailTab tab)
    {
        if (_layer != Layer.Detail || _tab == tab) return;
        if (_tab == DetailTab.Month && _month.IsGoalFocusWithin) _month.PrepareLeave();
        _tab = tab;
        RefreshDetail();
        FocusSelf();
    }

    void ShiftPeriod(int dir)
    {
        bool goalFocus = _layer == Layer.Detail && _tab == DetailTab.Month && _month.IsGoalFocusWithin;
        switch (_tab)
        {
            case DetailTab.Week: _focusDate = _focusDate.AddDays(7 * dir); break;
            case DetailTab.Month: _focusDate = _focusDate.AddMonths(dir); break;
            case DetailTab.Year: _focusDate = _focusDate.AddYears(dir); break;
        }
        RefreshDetail();
        if (_layer == Layer.Detail)
        {
            if (goalFocus) _month.FocusGoals();
            else FocusSelf();
        }
    }

    void RefreshDetail()
    {
        if (_layer != Layer.Detail) return;
        UpdateDetailHeader();

        _week.Visibility = _tab == DetailTab.Week ? Visibility.Visible : Visibility.Collapsed;
        _month.Visibility = _tab == DetailTab.Month ? Visibility.Visible : Visibility.Collapsed;
        _year.Visibility = _tab == DetailTab.Year ? Visibility.Visible : Visibility.Collapsed;

        var today = DateOnly.FromDateTime(DateTime.Now);
        switch (_tab)
        {
            case DetailTab.Week:
            {
                var start = Ui.StartOfWeek(_focusDate);
                var end = start.AddDays(6);
                var map = new Dictionary<DateOnly, List<TaskItem>>();
                foreach (var t in _store.Tasks)
                {
                    if (t.Day < start || t.Day > end) continue;
                    if (!map.TryGetValue(t.Day, out var l)) map[t.Day] = l = new List<TaskItem>();
                    l.Add(t);
                }
                _week.SetWeek(start, map, today, scrollToNow: true);
                break;
            }
            case DetailTab.Month:
                _month.SetMonth(new DateOnly(_focusDate.Year, _focusDate.Month, 1), _store, today, _focusDate);
                break;
            case DetailTab.Year:
                _year.SetYear(_focusDate.Year, _store.CountInMonth, today);
                break;
        }
    }

    void UpdateDetailHeader()
    {
        StyleTab(TabWeek, TabWeekText, _tab == DetailTab.Week);
        StyleTab(TabMonth, TabMonthText, _tab == DetailTab.Month);
        StyleTab(TabYear, TabYearText, _tab == DetailTab.Year);

        var today = DateOnly.FromDateTime(DateTime.Now);
        switch (_tab)
        {
            case DetailTab.Week:
            {
                var s = Ui.StartOfWeek(_focusDate);
                var e = s.AddDays(6);
                if (s.Year == e.Year)
                    RangeText.Text = s.Year == today.Year
                        ? $"{s.Month}月{s.Day}日 – {e.Month}月{e.Day}日"
                        : $"{s.Year}年{s.Month}月{s.Day}日 – {e.Month}月{e.Day}日";
                else
                    RangeText.Text = $"{s.Year}年{s.Month}月{s.Day}日 – {e.Year}年{e.Month}月{e.Day}日";
                TodayBtn.Visibility = (today < s || today > e) ? Visibility.Visible : Visibility.Collapsed;
                break;
            }
            case DetailTab.Month:
                RangeText.Text = $"{_focusDate.Year}年{_focusDate.Month}月";
                TodayBtn.Visibility = (_focusDate.Year != today.Year || _focusDate.Month != today.Month)
                    ? Visibility.Visible : Visibility.Collapsed;
                break;
            case DetailTab.Year:
                RangeText.Text = $"{_focusDate.Year}年";
                TodayBtn.Visibility = _focusDate.Year != today.Year ? Visibility.Visible : Visibility.Collapsed;
                break;
        }
    }

    static void StyleTab(Border tab, TextBlock text, bool active)
    {
        if (active) tab.SR(Border.BackgroundProperty, "Brush.TabActiveBg");
        else tab.Background = Brushes.Transparent;
        text.SR(TextBlock.ForegroundProperty, active ? "Brush.Text" : "Brush.TextSecondary");
        text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    void OnWeekTaskClicked(TaskItem t)
    {
        _month.PrepareLeave();
        _layer = Layer.Today;
        _viewDate = t.Day;
        _viewIsToday = _viewDate == DateOnly.FromDateTime(DateTime.Now);
        _selectedId = t.Id;
        _tab = DetailTab.Week;
        ClearUndo();
        DetailLayer.Visibility = Visibility.Collapsed;
        TodayLayer.Visibility = Visibility.Visible;
        LoadDiaryForViewDate();
        double h = RefreshTodayList();
        AnimateWindowTo(TodayW, h);
        BeginAwaitReenter(h);
        FocusSelf();
        ScrollSelectedIntoView();
    }

    void OnMonthDayClicked(DateOnly d)
    {
        _month.PrepareLeave();
        _layer = Layer.Today;
        _viewDate = d;
        _viewIsToday = d == DateOnly.FromDateTime(DateTime.Now);
        _selectedId = null;
        ClearUndo();
        DetailLayer.Visibility = Visibility.Collapsed;
        TodayLayer.Visibility = Visibility.Visible;
        LoadDiaryForViewDate();
        double h = RefreshTodayList();
        AnimateWindowTo(TodayW, h);
        BeginAwaitReenter(h);
        FocusSelf();
    }

    void OnYearMonthClicked(int year, int month)
    {
        _focusDate = new DateOnly(year, month, 1);
        _tab = DetailTab.Month;
        RefreshDetail();
    }

    // ======================= 键盘 =======================

    void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return;   // 输入法组合键交给 IME
        if (e.Handled) return;
        if (e.OriginalSource is TextBox) return; // 文本框自己处理（快捷输入 / 行内编辑）
        if (!_isOpen) return;

        if (_layer == Layer.Today) HandleTodayKey(e);
        else HandleDetailKey(e);
    }

    void HandleTodayKey(KeyEventArgs e)
    {
        if (IsDragging)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelDrag();
            }
            return;
        }
        switch (e.Key == Key.System ? e.SystemKey : e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                Collapse(CollapseReason.Esc);
                break;
            case Key.Up:
                e.Handled = true;
                if (Keyboard.Modifiers == ModifierKeys.Alt) MoveSelectedOrder(-1);
                else MoveSelection(-1);
                break;
            case Key.Down:
                e.Handled = true;
                if (Keyboard.Modifiers == ModifierKeys.Alt) MoveSelectedOrder(1);
                else MoveSelection(1);
                break;
            case Key.Space:
                e.Handled = true;
                if (SelectedTask() is { } st)
                {
                    _stateAnimId = st.Id;
                    _store.CycleState(st);
                }
                break;
            case Key.Enter:
                e.Handled = true;
                if (SelectedTask() is { } et) StartEdit(et);
                break;
            case Key.Tab:
                e.Handled = true;
                QuickInput.Focus();
                break;
            case Key.Right:
                if (Keyboard.Modifiers == ModifierKeys.None)
                {
                    e.Handled = true;
                    ExpandToDetail();
                }
                break;
            case Key.Delete:
                e.Handled = true;
                if (SelectedTask() is { } dt) DeleteTask(dt);
                break;
            case Key.Z:
                if (Keyboard.Modifiers == ModifierKeys.Control && _undoTask != null)
                {
                    e.Handled = true;
                    PerformUndo();
                }
                break;
        }
    }

    void HandleDetailKey(KeyEventArgs e)
    {
        if (_tab == DetailTab.Month && _month.HandleKey(e)) return;
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (_tab == DetailTab.Year) SetTab(DetailTab.Month);
                else if (_tab == DetailTab.Month) SetTab(DetailTab.Week);
                else CollapseToTodayFromDetail();
                break;
            case Key.Left:
                e.Handled = true;
                if (_tab != DetailTab.Week) SetTab(_tab - 1);
                break;
            case Key.Right:
                e.Handled = true;
                if (_tab != DetailTab.Year) SetTab(_tab + 1);
                break;
            case Key.PageUp:
                e.Handled = true;
                ShiftPeriod(-1);
                break;
            case Key.PageDown:
                e.Handled = true;
                ShiftPeriod(1);
                break;
            case Key.Tab:
                e.Handled = true;
                if (_tab == DetailTab.Month && !_month.IsGoalFocusWithin) _month.FocusGoals();
                break;
        }
    }

    // ======================= 鼠标事件 =======================

    static string ClassOfWindow(IntPtr h)
    {
        if (h == IntPtr.Zero) return "(null)";
        var sb = new StringBuilder(128);
        NativeMethods.GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_isOpen) return;
        if (_quickCalendarOpen) return;
        // 刚唤起时的激活切换可能产生瞬时的 WA_INACTIVE（前台暂时为空 / 被上一窗口回弹），先宽限；
        // 宽限结束再复核一次，避免真实失焦被吞掉
        if (_showAge.ElapsedMilliseconds < 300)
        {
            Diag.Log($"ignore transient deactivated (+{_showAge.ElapsedMilliseconds}ms)");
            _deactCheckTimer.Stop();
            _deactCheckTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(30, 340 - _showAge.ElapsedMilliseconds));
            _deactCheckTimer.Start();
            return;
        }
        Diag.Log($"deactivated: fgCls={ClassOfWindow(NativeMethods.GetForegroundWindow())}");
        Collapse(CollapseReason.Deactivated);
    }

    void DeactCheckTick(object? sender, EventArgs e)
    {
        _deactCheckTimer.Stop();
        if (!_isOpen) return;
        var fg = NativeMethods.GetForegroundWindow();
        if (fg == _hwnd) return;
        Diag.Log($"deactivated (post-grace): fgCls={ClassOfWindow(fg)}");
        Collapse(CollapseReason.Deactivated);
    }

    void Root_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isOpen) return;
        if (e.OriginalSource is DependencyObject d && (d == Surface || Surface.IsAncestorOf(d))) return;
        // 点在阴影/透明留白上：等同于点了面板外
        e.Handled = true;
        Collapse(CollapseReason.Deactivated);
    }

    void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_editingId != null) return;
        ExpandToDetail();
    }

    void BackToday_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsDragging) return;
        if (_editingId != null) CancelEdit();
        ClearUndo();
        _viewDate = DateOnly.FromDateTime(DateTime.Now);
        _viewIsToday = true;
        _selectedId = null;
        _pendingDayRollover = false;
        LoadDiaryForViewDate();
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            AnimateWindowTo(TodayW, h);
        }
    }

    void Undo_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        PerformUndo();
    }

    void NoticeDismiss_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _noticeDismissed = true;
        RefreshNotice();
        if (_isOpen && _layer == Layer.Today)
        {
            double h = RefreshTodayList();
            AnimateWindowTo(TodayW, h);
        }
    }

    void ExpandBtn_MouseEnter(object sender, MouseEventArgs e) => ExpandBtn.SR(Border.BackgroundProperty, "Brush.Hover");

    void ExpandBtn_MouseLeave(object sender, MouseEventArgs e) => ExpandBtn.Background = Brushes.Transparent;

    void NavBtn_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is Border b) b.SR(Border.BackgroundProperty, "Brush.Hover");
    }

    void NavBtn_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Border b) b.Background = Brushes.Transparent;
    }

    void TabWeek_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => SetTab(DetailTab.Week);

    void TabMonth_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => SetTab(DetailTab.Month);

    void TabYear_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => SetTab(DetailTab.Year);

    void TodayBtn_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _focusDate = DateOnly.FromDateTime(DateTime.Now);
        RefreshDetail();
    }

    void PrevBtn_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_layer == Layer.Detail) ShiftPeriod(-1);
    }

    void NextBtn_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (_layer == Layer.Detail) ShiftPeriod(1);
    }

    // ======================= 快捷输入 =======================

    void QuickInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        QuickPlaceholder.Visibility = QuickInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_quickHasError) SetQuickError(null);
    }

    void QuickInput_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => OpenQuickComposer();

    void OpenQuickComposer()
    {
        if (_quickExpanded) return;
        _quickExpanded = true;
        var now = DateTime.Now;
        var minute = ((now.Minute / 30) + 1) * 30;
        var day = _viewDate;
        if (_viewDate == DateOnly.FromDateTime(now) && now.Hour == 23 && minute == 60) day = day.AddDays(1);
        QuickDate.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        QuickTime.Text = $"{(now.Hour + minute / 60) % 24:00}:{minute % 60:00}";
        QuickOptions.Visibility = Visibility.Visible;
        ResizeQuickComposer();
    }

    void CloseQuickComposer()
    {
        _quickExpanded = false;
        _quickCalendarOpen = false;
        QuickOptions.Visibility = Visibility.Collapsed;
        SetQuickError(null);
        ResizeQuickComposer();
    }

    void ResizeQuickComposer()
    {
        if (_isOpen && _layer == Layer.Today) AnimateWindowTo(TodayW, RefreshTodayList());
    }

    void SetQuickError(string? message)
    {
        _quickHasError = message != null;
        QuickError.Text = message ?? "";
        QuickError.Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;
        ResizeQuickComposer();
    }

    void QuickCancel_Click(object sender, RoutedEventArgs e)
    {
        QuickInput.Clear();
        CloseQuickComposer();
        FocusSelf();
    }

    void QuickAdd_Click(object sender, RoutedEventArgs e) => CommitQuickInput();

    void QuickDate_CalendarOpened(object sender, RoutedEventArgs e) => _quickCalendarOpen = true;

    void QuickDate_CalendarClosed(object sender, RoutedEventArgs e) => _quickCalendarOpen = false;

    void QuickTime_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return;
        if (e.Key == Key.Enter) { e.Handled = true; CommitQuickInput(); }
        else if (e.Key == Key.Escape) { e.Handled = true; QuickCancel_Click(sender, new RoutedEventArgs()); }
        else if (e.Key == Key.Tab) { e.Handled = true; QuickAdd.Focus(); }
    }

    void QuickInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return; // 组合输入中：回车不提交，Esc 先交给 IME 取消组合
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitQuickInput();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            QuickCancel_Click(sender, new RoutedEventArgs());
        }
        else if (e.Key == Key.Tab)
        {
            e.Handled = true;
            OpenQuickComposer();
            QuickDate.Focus();
        }
    }

    void CommitQuickInput()
    {
        var text = QuickInput.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            SetQuickError("先写日程标题");
            QuickInput.Focus();
            return;
        }
        if (QuickDate.SelectedDate is not { } date)
        {
            SetQuickError("请选择日期");
            QuickDate.Focus();
            return;
        }
        if (!TimeOnly.TryParseExact(QuickTime.Text.Trim().Replace('：', ':'), new[] { "H:mm", "HH:mm" },
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsedTime))
        {
            SetQuickError("时间请填 09:30 格式");
            QuickTime.Focus();
            QuickTime.SelectAll();
            return;
        }
        var time = parsedTime.ToTimeSpan();
        // 原有“14:00 标题”速记仍可用，显式时间优先于下方时间框。
        if (!QuickParser.TryParse(text, time, out time, out var title))
        {
            SetQuickError("标题或时间格式有误");
            QuickInput.Focus();
            return;
        }

        QuickInput.Text = "";
        var day = DateOnly.FromDateTime(date);
        var added = _store.Add(day, time, title);
        if (day != _viewDate)
        {
            _viewDate = day;
            _viewIsToday = day == DateOnly.FromDateTime(DateTime.Now);
            LoadDiaryForViewDate();
        }
        _selectedId = added.Id;
        QuickDate.SelectedDate = day.ToDateTime(TimeOnly.MinValue);
        SetQuickError(null);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_isOpen && _layer == Layer.Today)
            {
                QuickInput.Focus();
                ScrollSelectedIntoView();
            }
        }));
    }

    // ======================= 日记 =======================

    void LoadDiaryForViewDate()
    {
        _diaryLoading = true;
        try
        {
            _diaryShownDate = _viewDate;
            var text = _store.DiaryFor(_viewDate);
            if (DiaryBox.Text != text)
            {
                DiaryBox.Text = text;
                DiaryBox.CaretIndex = DiaryBox.Text.Length;
            }
        }
        finally
        {
            _diaryLoading = false;
        }
        UpdateDiaryUi();
    }

    void UpdateDiaryUi()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        bool isToday = _viewDate == today;
        DiaryDateHint.Text = isToday ? "" : $"{_viewDate.Month}月{_viewDate.Day}日";
        DiaryPlaceholder.Text = isToday ? "记一下今天…" : $"记一下 {_viewDate.Month}月{_viewDate.Day}日…";
        UpdateDiaryPlaceholder();
    }

    void UpdateDiaryPlaceholder()
    {
        if (DiaryPlaceholder != null)
            DiaryPlaceholder.Visibility = DiaryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void DiaryBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateDiaryPlaceholder();
        if (_diaryLoading) return;
        if (_diaryShownDate != _viewDate) return;
        _store.SetDiary(_viewDate, DiaryBox.Text);
    }

    void DiaryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return; // 输入法组合中：回车换行/确认交给 IME，Esc 先取消组合
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Collapse(CollapseReason.Esc);
        }
        else if (e.Key == Key.Tab)
        {
            e.Handled = true;
            _store.Flush();
            FocusSelf();
        }
    }
}
