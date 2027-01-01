using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TodayPanel.Models;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

public sealed class DayView : Grid
{
    const double Gutter = 54;
    double _scale = 1;
    readonly Canvas _timeline = new() { Background = Brushes.Transparent };
    readonly ScrollViewer _scroll;
    readonly Border _editor;
    readonly TextBox _title, _startInput, _endInput;
    readonly TextBlock _hint, _editorHeading, _error;
    readonly TaskStore _store;
    readonly Button _scaleButton;
    readonly DispatcherTimer _edgeTimer;
    readonly Dictionary<string, Border> _cards = new();
    readonly Border _now = new() { Height = 1, IsHitTestVisible = false };
    readonly Canvas _headers = new() { Height = 30, Visibility = Visibility.Collapsed };
    DateOnly _date, _activeDay, _targetDay;
    int _columns = 1;
    double ColumnWidth => (ContentWidth - Gutter) / _columns;
    double ColumnLeft(DateOnly date) => Gutter + (date.DayNumber - _date.DayNumber) * ColumnWidth;
    DateOnly DayAt(double x) => _date.AddDays(Math.Clamp((int)Math.Floor((x - Gutter) / ColumnWidth), 0, _columns - 1));
    public event Action<DateOnly>? DayRequested;
    bool _loaded;
    TaskItem? _selected, _editing, _gestureTask;
    enum Gesture { None, Create, Move, Resize }
    Gesture _gesture;
    Point _origin;
    bool _moved;
    int _originalStart, _originalEnd, _previewStart, _previewEnd;
    Border? _ghost;
    TextBlock? _ghostText;
    string? _settleId;
    double _settleOffset;
    public bool IsDragging => _gesture != Gesture.None;
    public bool IsEditing => _editor.Visibility == Visibility.Visible;
    public event Action? LeaveRequested;

    public DayView(TaskStore store)
    {
        _store = store;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        SetRow(_headers, 1); Children.Add(_headers);
        var toolbar = new DockPanel { Margin = new Thickness(0, 6, 0, 12) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        _scaleButton = Button("紧凑视图", ToggleScale);
        actions.Children.Add(_scaleButton);
        actions.Children.Add(Button("新建日程", NewAppointment, true));
        DockPanel.SetDock(actions, Dock.Right); toolbar.Children.Add(actions);
        _hint = Label("拖选空白新建 · 拖动改期 · 底边调整时长", "Brush.TextSecondary", 11);
        _hint.VerticalAlignment = VerticalAlignment.Center;
        toolbar.Children.Add(_hint); Children.Add(toolbar);
        _scroll = new ScrollViewer { Content = _timeline, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(_scroll, 2); Children.Add(_scroll);
        _now.SR(Border.BackgroundProperty, "Brush.Accent");

        var form = new StackPanel();
        _editorHeading = Label("新建日程", "Brush.Hour", 12);
        _editorHeading.FontWeight = FontWeights.SemiBold;
        form.Children.Add(_editorHeading);
        _title = Input();
        _title.MaxLength = 500;
        _title.FontSize = 17;
        _title.FontWeight = FontWeights.SemiBold;
        _title.BorderThickness = new Thickness(0);
        _title.Padding = new Thickness(0, 6, 0, 6);
        _title.Background = Brushes.Transparent;
        var titleRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        var placeholder = Label("添加日程标题", "Brush.TextSecondary", 17);
        placeholder.IsHitTestVisible = false;
        placeholder.VerticalAlignment = VerticalAlignment.Center;
        placeholder.Margin = new Thickness(2, 0, 0, 0);
        _title.TextChanged += (_, _) => placeholder.Visibility = _title.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        titleRow.Children.Add(_title);
        titleRow.Children.Add(placeholder);
        form.Children.Add(new Border { Child = titleRow, BorderThickness = new Thickness(0, 0, 0, 1),
            Margin = new Thickness(0, 0, 0, 12) }.SR(Border.BorderBrushProperty, "Brush.Divider"));
        _title.ToolTip = "日程标题";
        var times = new Grid();
        times.ColumnDefinitions.Add(new ColumnDefinition()); times.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) }); times.ColumnDefinitions.Add(new ColumnDefinition());
        _startInput = Input(); _endInput = Input();
        var left = new StackPanel(); left.Children.Add(Label("开始", "Brush.TextSecondary", 11)); left.Children.Add(TimeField(_startInput));
        var right = new StackPanel(); right.Children.Add(Label("结束", "Brush.TextSecondary", 11)); right.Children.Add(TimeField(_endInput));
        Grid.SetColumn(right, 2); times.Children.Add(left); times.Children.Add(right); form.Children.Add(times);
        _error = Label("", "Brush.Hour", 11.5);
        _error.Margin = new Thickness(0, 10, 0, 10);
        form.Children.Add(_error);
        _startInput.TextChanged += (_, _) => ShowDuration();
        _endInput.TextChanged += (_, _) => ShowDuration();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(Button("取消", CancelEditor)); buttons.Children.Add(Button("保存", Save, true)); form.Children.Add(buttons);
        _editor = new Border { Child = form, Width = 330, Padding = new Thickness(18), Margin = new Thickness(8, 8, 20, 12), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom }
            .SR(Border.BackgroundProperty, "Brush.Paper").SR(Border.BorderBrushProperty, "Brush.GridLine");
        _editor.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 22, Opacity = .22, ShadowDepth = 4 };
        SetRow(_editor, 0); SetRowSpan(_editor, 3); SetZIndex(_editor, 20); Children.Add(_editor);
        foreach (var box in new[] { _title, _startInput, _endInput }) box.KeyDown += (_, e) => HandleKey(e);

        _edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _edgeTimer.Tick += (_, _) =>
        {
            if (!IsDragging || !_moved) { _edgeTimer.Stop(); return; }
            var p = Mouse.GetPosition(_scroll);
            double delta = p.Y < 32 ? -8 : p.Y > _scroll.ActualHeight - 32 ? 8 : 0;
            if (delta != 0) { _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + delta); UpdateGesture(Mouse.GetPosition(_timeline)); }
        };
        _timeline.MouseLeftButtonDown += (_, e) =>
        {
            if (e.GetPosition(_timeline).X < Gutter || _store.IsReadOnly) return;
            e.Handled = true; BeginGesture(Gesture.Create, null, e.GetPosition(_timeline));
        };
        _timeline.MouseMove += (_, e) => { if (IsDragging) UpdateGesture(e.GetPosition(_timeline)); };
        _timeline.MouseLeftButtonUp += (_, e) => { if (IsDragging) { e.Handled = true; FinishGesture(); } };
        _timeline.LostMouseCapture += (_, _) => { if (IsDragging) AbortGesture(); };
        _timeline.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged && _loaded && !IsDragging && IsVisible) Render();
        };
    }

    static TextBlock Label(string text, string brush, double size) => new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis }.SR(TextBlock.ForegroundProperty, brush);
    static TextBox Input() => new TextBox { Padding = new Thickness(8, 7, 8, 7), FontSize = 13, BorderThickness = new Thickness(1) }
        .SR(TextBox.BackgroundProperty, "Brush.Surface").SR(TextBox.ForegroundProperty, "Brush.Text")
        .SR(TextBox.BorderBrushProperty, "Brush.Divider").SR(TextBox.CaretBrushProperty, "Brush.Accent").SR(TextBox.SelectionBrushProperty, "Brush.Accent");

    static Border TimeField(TextBox input)
    {
        input.Background = Brushes.Transparent;
        input.BorderThickness = new Thickness(0);
        input.FontWeight = FontWeights.SemiBold;
        var field = new Border { Child = input, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 4, 0, 0),
            BorderThickness = new Thickness(1), BorderBrush = Brushes.Transparent }.SR(Border.BackgroundProperty, "Brush.SegmentBg");
        input.GotKeyboardFocus += (_, _) => field.SR(Border.BorderBrushProperty, "Brush.Accent");
        input.LostKeyboardFocus += (_, _) => field.BorderBrush = Brushes.Transparent;
        return field;
    }

    void NewAppointment()
    {
        var now = DateTime.Now;
        int start = _activeDay == DateOnly.FromDateTime(now)
            ? Math.Min(1425, ((now.Hour * 60 + now.Minute + 14) / 15) * 15) : 540;
        OpenEditor(null, start, Math.Min(start + 30, 1440));
    }

    void ShowDuration()
    {
        if (!ParseTime(_startInput.Text, false, out int start) || !ParseTime(_endInput.Text, true, out int end) || end <= start)
        {
            _error.Text = "结束时间须晚于开始时间，最晚 24:00";
            return;
        }
        _error.Text = $"时长  {end - start} 分钟";
    }

    internal static Button Button(string text, Action action, bool primary = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4, 0, 0, 0), FontSize = 12, Cursor = Cursors.Hand }
            .SR(Control.ForegroundProperty, primary ? "Brush.ToolOnInk" : "Brush.TextSecondary");
        if (primary) b.SR(Control.BackgroundProperty, "Brush.ToolInk");
        else b.Background = Brushes.Transparent;
        var border = new FrameworkElementFactory(typeof(Border)); border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        foreach (var pair in new[] { (Border.BackgroundProperty, "Background"), (Border.PaddingProperty, "Padding") })
            border.SetBinding(pair.Item1, new System.Windows.Data.Binding(pair.Item2) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        b.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        b.MouseEnter += (_, _) =>
        {
            if (primary) b.Opacity = .85;
            else b.SR(Control.BackgroundProperty, "Brush.Hover");
        };
        b.MouseLeave += (_, _) =>
        {
            if (primary) b.Opacity = 1;
            else b.Background = Brushes.Transparent;
        };
        b.Click += (_, _) => action(); return b;
    }

    static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";
    static int Snap(double minute) => Math.Clamp((int)Math.Round(minute / 15) * 15, 0, 1440);
    double ContentWidth => Math.Max(300, _scroll.ActualWidth - 12);
    public void SetDay(DateOnly date, bool week)
    {
        var focus = date;
        if (week) date = Ui.StartOfWeek(date);
        int columns = week ? 7 : 1;
        bool changed = !_loaded || date != _date || columns != _columns;
        _columns = columns;
        _headers.Visibility = week ? Visibility.Visible : Visibility.Collapsed;
        if (changed) _activeDay = focus;
        if (changed) { CancelEditor(); _selected = null; }
        _date = date; _loaded = true;
        if (!IsDragging) Render();
        if (changed) Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_loaded) return;
            var now = DateTime.Now;
            int hour = date <= DateOnly.FromDateTime(now) && DateOnly.FromDateTime(now) < date.AddDays(columns)
                ? Math.Max(0, now.Hour - 2) : 6;
            _scroll.ScrollToVerticalOffset(hour * 60 * _scale);
        }));
    }
    void ToggleScale()
    {
        if (IsDragging) return;
        double minute = _scroll.VerticalOffset / _scale;
        _scale = _scale == 1 ? .5 : 1;
        _scaleButton.Content = _scale == 1 ? "紧凑视图" : "舒展视图";
        Render(); _scroll.ScrollToVerticalOffset(minute * _scale);
    }

    void Render()
    {
        StopAnimations(); _cards.Clear(); _timeline.Children.Clear(); _timeline.Height = 1440 * _scale;
        double width = ContentWidth;
        _headers.Children.Clear();
        if (_columns == 7)
        {
            for (int col = 0; col < 7; col++)
            {
                var day = _date.AddDays(col);
                bool today = day == DateOnly.FromDateTime(DateTime.Now);
                double x = ColumnLeft(day);
                var name = Label($"{Ui.WeekdayName(day)}  {day.Day}", today ? "Brush.Accent" : "Brush.Text", 12);
                name.FontWeight = FontWeights.SemiBold;
                name.TextAlignment = TextAlignment.Center;
                var head = new Border { Child = name, Width = ColumnWidth, Padding = new Thickness(0, 5, 0, 5),
                    Cursor = Cursors.Hand, Background = Brushes.Transparent, CornerRadius = new CornerRadius(5) };
                if (today) head.SR(Border.BackgroundProperty, "Brush.AccentSoft");
                head.MouseLeftButtonUp += (_, e) => { e.Handled = true; DayRequested?.Invoke(day); };
                Canvas.SetLeft(head, x);
                _headers.Children.Add(head);
                var strip = new Border { Width = ColumnWidth, Height = _timeline.Height, IsHitTestVisible = false,
                    BorderThickness = new Thickness(1, 0, 0, 0) }.SR(Border.BorderBrushProperty, "Brush.GridLine");
                if (today) strip.SR(Border.BackgroundProperty, "Brush.TodayTint");
                Canvas.SetLeft(strip, x);
                _timeline.Children.Add(strip);
            }
        }
        for (int m = 0; m < 1440; m += 30)
        {
            if (m % 60 == 0)
            {
                var label = Label(Clock(m), "Brush.Hour", 12); label.FontWeight = FontWeights.Medium; Canvas.SetTop(label, m * _scale + 2); _timeline.Children.Add(label);
            }
            var line = new Border { Height = 1, Width = width - Gutter, IsHitTestVisible = false }.SR(Border.BackgroundProperty, m % 60 == 0 ? "Brush.GridLine" : "Brush.Divider");
            Canvas.SetLeft(line, Gutter); Canvas.SetTop(line, m * _scale); _timeline.Children.Add(line);
        }
        int count = 0;
        for (int col = 0; col < _columns; col++)
        {
            var day = _date.AddDays(col);
            var tasks = _store.ForDate(day).OrderBy(t => t.MinuteOfDay).ThenBy(t => t.CreatedAt).ToList();
            count += tasks.Count;
            DrawColumn(tasks, ColumnLeft(day));
        }
        _timeline.Children.Add(_now);
        UpdateNow();
        _hint.Text = _store.IsReadOnly ? "数据来自新版本，当前只读" : $"{count} 项日程   ·   拖选新建，拖动调整，底边改时长";
    }

    void DrawColumn(List<TaskItem> tasks, double left)
    {
        // 每个相交区间组独立分道，避免上午的冲突压窄整天卡片。
        int index = 0;
        while (index < tasks.Count)
        {
            var group = new List<TaskItem> { tasks[index++] };
            int end = group[0].EndMinute;
            while (index < tasks.Count && tasks[index].MinuteOfDay < end)
            {
                end = Math.Max(end, tasks[index].EndMinute); group.Add(tasks[index++]);
            }
            var laneEnds = new List<int>(); var placed = new List<(TaskItem task, int lane)>();
            foreach (var task in group)
            {
                int lane = laneEnds.FindIndex(v => v <= task.MinuteOfDay);
                if (lane < 0) { lane = laneEnds.Count; laneEnds.Add(0); }
                laneEnds[lane] = task.EndMinute; placed.Add((task, lane));
            }
            double laneWidth = (ColumnWidth - 2) / laneEnds.Count;
            foreach (var (task, lane) in placed) DrawCard(task, left + 2 + lane * laneWidth, laneWidth - 3);
        }
    }

    void DrawCard(TaskItem task, double left, double width)
    {
        double height = Math.Max(12, task.DurationMinutes * _scale - 2);
        var stack = new StackPanel { VerticalAlignment = height >= 40 ? VerticalAlignment.Top : VerticalAlignment.Center, Margin = height >= 40 ? new Thickness(0, 6, 0, 0) : new Thickness(0) };
        var title = Label(task.Title, task.State == TaskState.Done ? "Brush.TextSecondary" : "Brush.Text", _columns == 7 ? 11.5 : 13);
        title.FontWeight = FontWeights.Medium;
        if (task.State == TaskState.Done) title.TextDecorations = TextDecorations.Strikethrough;
        stack.Children.Add(title);
        if (height >= 40) stack.Children.Add(Label(_columns == 7 ? Clock(task.MinuteOfDay) : $"{Clock(task.MinuteOfDay)} – {Clock(task.EndMinute)}", "Brush.Hour", 11));
        var body = new Grid(); body.Children.Add(stack);
        var grip = new Border { Height = 6, Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Bottom, Cursor = Cursors.SizeNS, ToolTip = "拖动调整结束时间" };
        body.Children.Add(grip);
        var card = new Border { Child = body, Height = height, Width = Math.Max(1, width), Padding = new Thickness(_columns == 7 ? 3 : 8, 0, 3, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(3, 0, 0, 0), Cursor = Cursors.Hand, ClipToBounds = true, ToolTip = $"{Clock(task.MinuteOfDay)} – {Clock(task.EndMinute)}  {task.Title}" }
            .SR(Border.BackgroundProperty, task.State == TaskState.Done ? "Brush.BarDoneBg" : "Brush.AccentSoft").SR(Border.BorderBrushProperty, "Brush.Accent");
        Canvas.SetLeft(card, left); Canvas.SetTop(card, task.MinuteOfDay * _scale); _timeline.Children.Add(card); _cards[task.Id] = card;
        if (_selected?.Id == task.Id) card.BorderThickness = new Thickness(2);
        card.MouseEnter += (_, _) => { if (!IsDragging) card.SR(Border.BackgroundProperty, "Brush.Selected"); };
        card.MouseLeave += (_, _) => card.SR(Border.BackgroundProperty, task.State == TaskState.Done ? "Brush.BarDoneBg" : "Brush.AccentSoft");
        grip.MouseLeftButtonDown += (_, e) => { e.Handled = true; if (!_store.IsReadOnly) BeginGesture(Gesture.Resize, task, e.GetPosition(_timeline)); };
        card.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (_store.IsReadOnly) return;
            if (e.ClickCount == 2) { AbortGesture(); OpenEditor(task, task.MinuteOfDay, task.EndMinute); }
            else BeginGesture(Gesture.Move, task, e.GetPosition(_timeline));
        };
        if (_settleId == task.Id)
        {
            _settleId = null;
            var transform = new TranslateTransform(); card.RenderTransform = transform;
            if (SystemParameters.ClientAreaAnimation)
                transform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_settleOffset, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
    }

    void BeginGesture(Gesture gesture, TaskItem? task, Point position)
    {
        CancelEditor(); _selected = task;
        _targetDay = task?.Day ?? DayAt(position.X);
        _gesture = gesture; _gestureTask = task; _origin = position; _moved = false;
        _originalStart = task?.MinuteOfDay ?? Math.Min(1425, Snap(position.Y / _scale));
        _originalEnd = task?.EndMinute ?? Math.Min(1440, _originalStart + 30);
        _previewStart = _originalStart; _previewEnd = _originalEnd;
        _timeline.CaptureMouse();
    }
    void UpdateGesture(Point point)
    {
        if (!IsDragging) return;
        if (_gesture == Gesture.Move) _targetDay = DayAt(point.X);
        if (!_moved && Math.Abs(point.Y - _origin.Y) < 6 &&
            (_gesture != Gesture.Move || _targetDay == _gestureTask?.Day || Math.Abs(point.X - _origin.X) < 6)) return;
        _moved = true;
        if (_gesture == Gesture.Move)
        {
            int duration = _originalEnd - _originalStart;
            _previewStart = Math.Abs(point.Y - _origin.Y) < 6 ? _originalStart :
                Math.Clamp(Snap(_originalStart + (point.Y - _origin.Y) / _scale), 0, 1440 - duration);
            _previewEnd = _previewStart + duration;
        }
        else if (_gesture == Gesture.Resize)
        {
            _previewEnd = Math.Clamp(Snap(_originalEnd + (point.Y - _origin.Y) / _scale), Math.Min(1440, _originalStart + 15), 1440);
        }
        else
        {
            int end = Snap(point.Y / _scale);
            _previewStart = Math.Min(_originalStart, Math.Min(end, 1425));
            _previewEnd = end < _originalStart ? _originalStart : Math.Max(_originalStart + 15, end);
        }
        if (_ghost == null)
        {
            _ghostText = Label("", "Brush.Text", 12);
            _ghost = new Border { Child = _ghostText, Padding = new Thickness(8, 1, 8, 1), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), IsHitTestVisible = false }
                .SR(Border.BackgroundProperty, "Brush.Surface").SR(Border.BorderBrushProperty, "Brush.Accent");
            Canvas.SetZIndex(_ghost, 10); _timeline.Children.Add(_ghost);
            if (_gestureTask != null && _cards.TryGetValue(_gestureTask.Id, out var old)) old.Opacity = .35;
        }
        Canvas.SetLeft(_ghost, ColumnLeft(_targetDay) + 2); Canvas.SetTop(_ghost, _previewStart * _scale);
        _ghost.Width = ColumnWidth - 4; _ghost.Height = Math.Max(14, (_previewEnd - _previewStart) * _scale - 2);
        _ghostText!.Text = $"{Clock(_previewStart)} – {Clock(_previewEnd)}   {_gestureTask?.Title ?? "新日程"}";
        _hint.Text = $"{_targetDay:M月d日}  {Clock(_previewStart)} – {Clock(_previewEnd)} · {_previewEnd - _previewStart} 分钟 · Esc 取消";
        if (!_edgeTimer.IsEnabled) _edgeTimer.Start();
    }
    void FinishGesture()
    {
        var kind = _gesture; var task = _gestureTask; bool moved = _moved;
        int start = _previewStart, end = _previewEnd;
        double offset = _ghost == null ? 0 : Mouse.GetPosition(_timeline).Y - _origin.Y - (start - _originalStart) * _scale;
        StopGesture();
        _activeDay = _targetDay;
        if (kind == Gesture.Create) OpenEditor(null, start, end);
        else if (task != null && moved)
        {
            _settleId = task.Id; _settleOffset = Math.Clamp(offset, -15, 15);
            _store.UpdateRange(task, start, end, task.Title, _activeDay);
        }
        else if (task != null)
        {
            _selected = task; Render();
            _hint.Text = $"{Clock(task.MinuteOfDay)} – {Clock(task.EndMinute)} · 双击或 Enter 编辑";
            LeaveRequested?.Invoke();
        }
    }
    void StopGesture()
    {
        _gesture = Gesture.None; _edgeTimer.Stop(); _gestureTask = null;
        if (_timeline.IsMouseCaptured) _timeline.ReleaseMouseCapture();
        if (_ghost != null) _timeline.Children.Remove(_ghost);
        _ghost = null; _ghostText = null;
        foreach (var card in _cards.Values) card.Opacity = 1;
    }
    void AbortGesture() { bool active = IsDragging; StopGesture(); if (active && _loaded) Render(); }

    void OpenEditor(TaskItem? task, int start, int end)
    {
        if (_store.IsReadOnly) return;
        _activeDay = task?.Day ?? _activeDay;
        _editing = task; _selected = task;
        _editorHeading.Text = $"{_activeDay.Month}月{_activeDay.Day}日  {Ui.WeekdayName(_activeDay)}  ·  {(task == null ? "新建日程" : "编辑日程")}";
        _title.Text = task?.Title ?? ""; _startInput.Text = Clock(start); _endInput.Text = Clock(end); _error.Text = "";
        ShowDuration();
        _editor.HorizontalAlignment = _columns == 7 && ColumnLeft(_activeDay) > ContentWidth / 2
            ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _editor.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
            _editor.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
        _title.Focus(); _title.SelectAll();
    }
    static bool ParseTime(string value, bool allowMidnight, out int minute)
    {
        value = value.Trim().Replace('：', ':'); minute = 0;
        if (allowMidnight && value == "24:00") { minute = 1440; return true; }
        if (!TimeOnly.TryParseExact(value, new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return false;
        minute = t.Hour * 60 + t.Minute; return true;
    }
    void Save()
    {
        if (string.IsNullOrWhiteSpace(_title.Text)) { _error.Text = "请输入标题"; _title.Focus(); return; }
        if (!ParseTime(_startInput.Text, false, out int start) || !ParseTime(_endInput.Text, true, out int end) || end <= start)
        { _error.Text = "填写 HH:mm；结束时间应晚于开始，最晚 24:00"; return; }
        var task = _editing; string title = _title.Text.Trim();
        CancelEditor();
        if (task == null) _selected = _store.Add(_activeDay, TimeSpan.FromMinutes(start), title, end - start);
        else { _selected = task; _store.UpdateRange(task, start, end, title); }
        Render();
    }
    public void CancelEditor()
    {
        AbortGesture(); _editor.BeginAnimation(OpacityProperty, null); _editor.Visibility = Visibility.Collapsed; _editing = null;
        LeaveRequested?.Invoke();
    }
    public bool HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && (IsDragging || IsEditing || _selected != null))
        {
            if (IsDragging) AbortGesture(); else if (IsEditing) CancelEditor(); else { _selected = null; Render(); }
            e.Handled = true; return true;
        }
        if (IsEditing)
        {
            if (e.OriginalSource is Button) return false;
            if (key == Key.Enter) { Save(); e.Handled = true; return true; }
            return false;
        }
        if (key == Key.Enter && _selected != null) { OpenEditor(_selected, _selected.MinuteOfDay, _selected.EndMinute); e.Handled = true; return true; }
        if (key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { NewAppointment(); e.Handled = true; return true; }
        if (_selected != null && Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
        {
            int start = Math.Clamp(_selected.MinuteOfDay + (key == Key.Up ? -15 : 15), 0, 1440 - _selected.DurationMinutes);
            _store.UpdateRange(_selected, start, start + _selected.DurationMinutes, _selected.Title); e.Handled = true; return true;
        }
        return false;
    }
    void StopAnimations()
    {
        foreach (var card in _cards.Values)
            if (card.RenderTransform is TranslateTransform transform) transform.BeginAnimation(TranslateTransform.YProperty, null);
    }
    public void ClearContent() { CancelEditor(); StopAnimations(); _timeline.Children.Clear(); _headers.Children.Clear(); _cards.Clear(); _loaded = false; _selected = null; }
    public void UpdateNow()
    {
        if (!_loaded) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        _now.Visibility = today >= _date && today.DayNumber - _date.DayNumber < _columns ? Visibility.Visible : Visibility.Collapsed;
        _now.Width = ColumnWidth; Canvas.SetLeft(_now, ColumnLeft(today)); Canvas.SetTop(_now, DateTime.Now.TimeOfDay.TotalMinutes * _scale);
    }
}
