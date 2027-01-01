using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TodayPanel.Native;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

internal sealed class TimerView : ScrollViewer
{
    readonly AppSettings _settings;
    readonly TrayIcon _tray;
    readonly DispatcherTimer _tick = new();
    readonly TextBlock _error = Label("设置或统计未保存，请检查数据目录权限。", 12);
    readonly TextBlock _clock = Label("", 58), _state = Label("", 12), _history = Label("", 13);
    readonly TextBox _focus = Input(), _rest = Input();
    readonly Button _start;
    readonly StackPanel _config = new();
    readonly List<Button> _modes = new();
    readonly List<(Button Button, int Work, int RestMinutes)> _presets = new();
    readonly StackPanel _body = new();
    ProgressArcWindow? _ring;
    Image? _image;
    DateTimeOffset _deadline;
    TimeSpan _remaining;
    bool _running, _paused, _break;
    DateTime _date = DateTime.Today;
    int _lastStep = -1;

    static TextBlock Label(string text, double size = 13) => new TextBlock
    {
        Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(3, 2, 3, 2)
    }.SR(TextBlock.ForegroundProperty, "Brush.Text");

    static TextBox Input() => new TextBox
    {
        Width = 50, MaxLength = 3, TextAlignment = TextAlignment.Center, FontSize = 14,
        BorderThickness = new Thickness(0,0,0,1), Padding = new Thickness(4)
    }.SR(BorderBrushProperty, "Brush.ToolLine").SR(BackgroundProperty, "Brush.CodePaper").SR(ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent");

    static StackPanel Row(params UIElement[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 5, 0, 5) };
        foreach (var c in controls) row.Children.Add(c);
        return row;
    }

    static Grid Line(UIElement left, UIElement right)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        left.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        right.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    static Border Rule() => new Border { Height = 1, Margin = new Thickness(0, 6, 0, 6) }
        .SR(Border.BackgroundProperty, "Brush.ToolLine");

    static void Select(Button button, bool selected)
    {
        button.SR(ForegroundProperty, selected ? "Brush.ToolInk" : "Brush.TextSecondary");
        button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        button.Content = (selected ? "✓  " : "\u2003  ") + button.Tag;
    }

    public TimerView(AppSettings settings, TrayIcon tray, Action back)
    {
        _settings = settings;
        _tray = tray;
        Content = _body;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _body.Margin = new Thickness(22, 12, 22, 8);
        var title = Label("番茄钟", 18);
        title.FontWeight = FontWeights.SemiBold;
        _body.Children.Add(Line(Row(title, _state), DayView.Button("返回", back)));
        _state.Margin = new Thickness(10, 3, 0, 0);
        _state.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        _clock.FontFamily = new FontFamily("Segoe UI");
        _clock.FontWeight = FontWeights.Light;
        System.Windows.Documents.Typography.SetNumeralAlignment(_clock, FontNumeralAlignment.Tabular);
        _start = DayView.Button("开始专注", Toggle, true);
        _start.Padding = new Thickness(18, 8, 18, 8);
        var actions = Row(DayView.Button("重置", Reset), _start);
        actions.VerticalAlignment = VerticalAlignment.Center;
        _body.Children.Add(Line(_clock, actions));
        _body.Children.Add(Rule());
        _body.Children.Add(_config);
        Button Preset(int work, int rest)
        {
            var b = DayView.Button($"{work} / {rest}", () =>
            {
                _focus.Text = work.ToString();
                _rest.Text = rest.ToString();
            });
            b.Tag = b.Content;
            b.ToolTip = $"专注 {work} 分钟，休息 {rest} 分钟";
            _presets.Add((b, work, rest));
            return b;
        }
        _config.Children.Add(Line(Label("常用时长"), Row(Preset(15, 3), Preset(25, 5), Preset(50, 10))));
        _config.Children.Add(Line(Label("自定义"), Row(Label("专注"), _focus, Label("分      休息"), _rest, Label("分"))));
        _focus.Text = settings.FocusMinutes.ToString();
        _rest.Text = settings.BreakMinutes.ToString();
        _focus.TextChanged += (_, _) => Preview();
        _rest.TextChanged += (_, _) => Preview();
        foreach (string name in new[] { "仅提醒", "左上角圆环", "托盘进度" })
        {
            int index = _modes.Count;
            _modes.Add(DayView.Button(name, () =>
            {
                settings.FocusDisplay = index;
                Save();
                _lastStep = -1;
                Refresh();
            }));
            _modes[index].Tag = name;
        }
        _body.Children.Add(Line(Label("收起后"), Row(_modes.ToArray())));
        _body.Children.Add(Rule());
        _body.Children.Add(Line(_history, Row(DayView.Button("前一天", () => { _date = _date.AddDays(-1); History(); }),
            DayView.Button("今天", () => { _date = DateTime.Today; History(); }))));
        _error.Visibility = Visibility.Collapsed;
        _body.Children.Add(_error);
        _tick.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _date = DateTime.Today;
            Refresh();
        };
        Refresh();
    }

    void Save()
    {
        _error.Visibility = _settings.Save(Path.Combine(AppPaths.DataDir, "settings.json"))
            ? Visibility.Collapsed : Visibility.Visible;
    }

    void History()
    {
        var record = _settings.FocusHistory.GetValueOrDefault(_date.ToString("yyyy-MM-dd"));
        _history.Text = $"{_date:M月d日}   {record?.Count ?? 0} 次 · {record?.Minutes ?? 0} 分钟";
    }

    void Preview()
    {
        if (_running || _paused) return;
        foreach (var (button, work, rest) in _presets)
            Select(button, _focus.Text == work.ToString() && _rest.Text == rest.ToString());
        _clock.Text = int.TryParse((_break ? _rest : _focus).Text, out int value) && value is > 0 and <= 180
            ? $"{value:00}:00" : "--:--";
    }

    void Toggle()
    {
        if (_running)
        {
            if (_deadline <= DateTimeOffset.Now) { Refresh(); return; }
            _remaining = _deadline - DateTimeOffset.Now;
            _paused = true;
            _running = false;
        }
        else
        {
            if (!_paused)
            {
                if (!int.TryParse(_focus.Text, out int work) || work is < 1 or > 180 ||
                    !int.TryParse(_rest.Text, out int rest) || rest is < 1 or > 60)
                {
                    _state.Text = "专注 1–180 分钟，休息 1–60 分钟";
                    return;
                }
                _settings.FocusMinutes = work;
                _settings.BreakMinutes = rest;
                Save();
                _remaining = TimeSpan.FromMinutes(_break ? rest : work);
            }
            _deadline = DateTimeOffset.Now + _remaining;
            _paused = false;
            _running = true;
        }
        Refresh();
    }

    void Reset()
    {
        _running = _paused = _break = false;
        Refresh();
    }

    public void Refresh()
    {
        _tick.Stop();
        if (_running)
        {
            _remaining = _deadline - DateTimeOffset.Now;
            if (_remaining <= TimeSpan.Zero)
            {
                _running = false;
                if (!_break)
                {
                    string key = _deadline.ToString("yyyy-MM-dd");
                    var old = _settings.FocusHistory.GetValueOrDefault(key);
                    _settings.FocusHistory[key] = new((old?.Count ?? 0) + 1, (old?.Minutes ?? 0) + _settings.FocusMinutes);
                    _date = _deadline.Date;
                    Save();
                }
                _tray.Notify(_break ? "休息结束，可以开始下一次专注。" : "专注完成，起来活动一下吧。");
                _break = !_break;
            }
        }
        History();
        _config.IsEnabled = !_running && !_paused;
        _config.Opacity = _config.IsEnabled ? 1 : .6;
        _start.Content = _running ? "暂停" : _paused ? "继续" : _break ? "开始休息" : "开始专注";
        _state.Text = _paused ? "已暂停" : _running ? (_break ? "休息中" : "专注中") : (_break ? "准备休息" : "准备专注");
        if (!_running && !_paused) Preview();
        else
        {
            int seconds = (int)Math.Ceiling(_remaining.TotalSeconds);
            _clock.Text = $"{seconds / 60:00}:{seconds % 60:00}";
        }
        for (int i = 0; i < _modes.Count; i++)
        {
            Select(_modes[i], i == _settings.FocusDisplay);
        }
        int mode = _running && !IsVisible ? _settings.FocusDisplay : 0;
        double duration = (_break ? _settings.BreakMinutes : _settings.FocusMinutes) * 60;
        Display(mode, duration);
        if (!_running) return;
        // 隐藏时只在截止或下一个可见进度刻度唤醒。
        double interval = IsVisible ? 1 : mode == 0 ? double.MaxValue : duration / 60;
        _tick.Interval = TimeSpan.FromSeconds(Math.Max(.05, Math.Min(interval, _remaining.TotalSeconds)));
        _tick.Start();
    }

    void Display(int mode, double duration)
    {
        if (mode != 1) _ring?.HideArc();
        if (mode != 2) _tray.SetProgress(null, null);
        if (mode == 0) { _lastStep = -1; return; }
        if (mode == 1 && FullscreenWatcher.IsBlockingFullscreen())
        {
            _ring?.HideArc();
            _lastStep = -1;
            return;
        }
        int step = Math.Clamp((int)(60 * (1 - _remaining.TotalSeconds / duration)), 0, 59);
        if (step == _lastStep) return;
        _lastStep = step;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var accent = (Brush)FindResource("Brush.Accent");
            dc.DrawEllipse((Brush)FindResource("Brush.Paper"), null, new Point(16,16), 16,16);
            dc.DrawEllipse(null, new Pen((Brush)FindResource("Brush.GridLine"), 4), new Point(16,16), 12,12);
            double angle = (step + .5) * Math.PI / 30;
            var arc = new StreamGeometry();
            using (var ctx = arc.Open())
            {
                ctx.BeginFigure(new Point(16,4), false, false);
                ctx.ArcTo(new Point(16 + Math.Sin(angle)*12, 16 - Math.Cos(angle)*12), new Size(12,12), 0, angle > Math.PI, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, new Pen(accent, 5), arc);
            dc.DrawEllipse(accent, null, new Point(16,16), 3,3);
        }
        var bitmap = new RenderTargetBitmap(32,32,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        if (mode == 1)
        {
            _image ??= new Image();
            _ring ??= new ProgressArcWindow { Content = _image, Width = 21, Height = 21, Left = 5, Top = 5 };
            _image.Source = bitmap;
            _ring.ShowArc();
        }
        else
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var bytes = new MemoryStream();
            png.Save(bytes);
            _tray.SetProgress(bytes.ToArray(), $"{_state.Text} · 剩余 {_clock.Text}");
        }
    }

    public void Shutdown()
    {
        _tick.Stop();
        _running = false;
        _ring?.Close();
        _ring = null;
        _tray.SetProgress(null, null);
    }
}
