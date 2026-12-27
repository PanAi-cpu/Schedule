using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TodayPanel.Models;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

/// <summary>单日时间轴。卡片表示开始时间，不暗示任务持续时长。</summary>
public sealed class DayView : Grid
{
    const double Scale = .5, Gutter = 54, CardH = 26;
    readonly Canvas _timeline = new() { Height = 744, Background = Brushes.Transparent };
    readonly ScrollViewer _scroll;
    readonly Border _editor;
    readonly TextBox _title;
    readonly TextBlock _time, _hint;
    readonly TaskStore _store;
    DateOnly _date;
    bool _loaded;
    TaskItem? _editing;
    int _minute;
    Border? _drag;
    Point _start;
    double _oldTop;
    bool _moved;
    public bool IsDragging => _drag != null;
    public bool IsEditing => _editor.Visibility == Visibility.Visible;
    public event Action? LeaveRequested;

    public DayView(TaskStore store)
    {
        _store = store;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var toolbar = new DockPanel { Margin = new Thickness(0, 6, 0, 12) };
        var add = MakeButton("新建日程", () => OpenEditor(null, Math.Min(1425, (DateTime.Now.Hour * 60 + DateTime.Now.Minute) / 15 * 15)));
        DockPanel.SetDock(add, Dock.Right);
        toolbar.Children.Add(add);
        _hint = new TextBlock { Text = "点击空白处添加 · 拖动卡片改时间", VerticalAlignment = VerticalAlignment.Center, FontSize = 12 }
            .SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        toolbar.Children.Add(_hint);
        Children.Add(toolbar);
        _scroll = new ScrollViewer { Content = _timeline, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        SetRow(_scroll, 1);
        Children.Add(_scroll);
        var form = new StackPanel();
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(MakeButton("保存", Save));
        actions.Children.Add(MakeButton("取消", CancelEditor));
        DockPanel.SetDock(actions, Dock.Right);
        tools.Children.Add(actions);
        _time = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, FontWeight = FontWeights.SemiBold }
            .SR(TextBlock.ForegroundProperty, "Brush.Accent");
        tools.Children.Add(_time);
        form.Children.Add(tools);
        _title = new TextBox { FontSize = 14, Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(1), MaxLength = 500 }
            .SR(TextBox.BackgroundProperty, "Brush.Surface").SR(TextBox.ForegroundProperty, "Brush.Text")
            .SR(TextBox.BorderBrushProperty, "Brush.Divider").SR(TextBox.CaretBrushProperty, "Brush.Accent")
            .SR(TextBox.SelectionBrushProperty, "Brush.Accent");
        _title.KeyDown += (_, e) => HandleKey(e);
        form.Children.Add(_title);
        form.Children.Add(new TextBlock { Text = "输入标题，Enter 保存 · Alt + ↑ / ↓ 微调 15 分钟", Margin = new Thickness(0, 6, 0, 0), FontSize = 11 }
            .SR(TextBlock.ForegroundProperty, "Brush.TextSecondary"));
        _editor = new Border { Child = form, Padding = new Thickness(12), Margin = new Thickness(0, 10, 0, 0), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Visibility = Visibility.Collapsed }
            .SR(Border.BackgroundProperty, "Brush.Surface").SR(Border.BorderBrushProperty, "Brush.Divider");
        SetRow(_editor, 2);
        Children.Add(_editor);
        _timeline.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(_timeline);
            if (p.X < Gutter) return;
            e.Handled = true;
            OpenEditor(null, Snap(p.Y / Scale));
        };
        _timeline.SizeChanged += (_, _) => { if (!IsDragging && _loaded) Render(); };
    }

    static Button MakeButton(string label, Action action)
    {
        var button = new Button { Content = label, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(4, 0, 0, 0), FontSize = 12, Cursor = Cursors.Hand }
            .SR(Button.BackgroundProperty, "Brush.AccentSoft").SR(Button.ForegroundProperty, "Brush.Text");
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(content);
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        button.Click += (_, _) => action();
        return button;
    }

    public void SetDay(DateOnly date)
    {
        bool changed = !_loaded || date != _date;
        if (changed) CancelEditor();
        _date = date;
        _loaded = true;
        Render();
        if (changed) Dispatcher.BeginInvoke(new Action(() => _scroll.ScrollToVerticalOffset(6 * 60 * Scale)));
    }

    void Render()
    {
        _timeline.Children.Clear();
        double width = Math.Max(300, _scroll.ActualWidth - 12);
        for (int hour = 0; hour < 24; hour++)
        {
            var label = new TextBlock { Text = $"{hour:00}:00", FontSize = 11, Width = 44 }
                .SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
            Canvas.SetTop(label, hour * 60 * Scale);
            _timeline.Children.Add(label);
            var line = new Border { Height = 1, Width = width - Gutter, IsHitTestVisible = false }.SR(Border.BackgroundProperty, "Brush.DividerFaint");
            Canvas.SetLeft(line, Gutter); Canvas.SetTop(line, hour * 60 * Scale);
            _timeline.Children.Add(line);
        }
        var tasks = _store.ForDate(_date).OrderBy(t => t.MinuteOfDay).ToList();
        var ends = new List<double>();
        var placed = new List<(TaskItem task, int lane)>();
        foreach (var task in tasks)
        {
            double y = task.MinuteOfDay * Scale;
            int lane = ends.FindIndex(end => end <= y);
            if (lane < 0) { lane = ends.Count; ends.Add(0); }
            ends[lane] = y + CardH + 3;
            placed.Add((task, lane));
        }
        double laneW = (width - Gutter - 6) / Math.Max(1, ends.Count);
        foreach (var (task, lane) in placed)
        {
            var text = new TextBlock { Text = $"{task.Time}   {task.Title}", FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
                .SR(TextBlock.ForegroundProperty, task.State == TaskState.Done ? "Brush.Done" : "Brush.Text");
            if (task.State == TaskState.Done) text.TextDecorations = TextDecorations.Strikethrough;
            var bar = new Border { Child = text, Height = CardH, Width = Math.Max(1, laneW - 4), Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(3, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = $"{task.Time} {task.Title}" }
                .SR(Border.BackgroundProperty, "Brush.AccentSoft").SR(Border.BorderBrushProperty, "Brush.Accent");
            Canvas.SetLeft(bar, Gutter + lane * laneW); Canvas.SetTop(bar, task.MinuteOfDay * Scale);
            _timeline.Children.Add(bar);
            bar.MouseLeftButtonDown += (_, e) => { e.Handled = true; CancelEditor(); _drag = bar; _start = e.GetPosition(_timeline); _oldTop = Canvas.GetTop(bar); _moved = false; bar.CaptureMouse(); };
            bar.MouseMove += (_, e) =>
            {
                if (_drag != bar) return;
                double delta = e.GetPosition(_timeline).Y - _start.Y;
                if (!_moved && Math.Abs(delta) < 6) return;
                _moved = true;
                int minute = Snap((_oldTop + delta) / Scale);
                Canvas.SetTop(bar, minute * Scale);
                text.Text = $"{minute / 60:00}:{minute % 60:00}   {task.Title}";
                Canvas.SetZIndex(bar, 10);
            };
            bar.MouseLeftButtonUp += (_, e) =>
            {
                if (_drag != bar) return;
                e.Handled = true;
                int minute = Snap(Canvas.GetTop(bar) / Scale);
                bool moved = _moved;
                _drag = null; bar.ReleaseMouseCapture();
                if (moved) { _store.Update(task, TimeSpan.FromMinutes(minute), task.Title); Render(); }
                else OpenEditor(task, task.MinuteOfDay);
            };
            bar.LostMouseCapture += (_, _) => { if (_drag == bar) CancelDrag(); };
        }
        if (_date == DateOnly.FromDateTime(DateTime.Now))
        {
            var now = new Border { Height = 1, Width = width - Gutter, IsHitTestVisible = false }.SR(Border.BackgroundProperty, "Brush.Accent");
            Canvas.SetLeft(now, Gutter); Canvas.SetTop(now, DateTime.Now.TimeOfDay.TotalMinutes * Scale);
            _timeline.Children.Add(now);
        }
        _hint.Text = $"{tasks.Count} 项日程 · 点击空白处添加，拖动改时间";
    }

    static int Snap(double minute) => Math.Clamp((int)Math.Round(minute / 15) * 15, 0, 1425);
    void OpenEditor(TaskItem? task, int minute)
    {
        _editing = task; _minute = minute;
        _time.Text = $"{_date.Month}月{_date.Day}日  {minute / 60:00}:{minute % 60:00} · {(task == null ? "新日程" : "编辑日程")}";
        _title.Text = task?.Title ?? "";
        _editor.Visibility = Visibility.Visible;
        _title.Focus(); _title.SelectAll();
    }

    void Save()
    {
        string title = _title.Text.Trim();
        if (title.Length == 0) { _time.Text = "请先输入日程标题"; _title.Focus(); return; }
        if (_editing == null) _store.Add(_date, TimeSpan.FromMinutes(_minute), title);
        else _store.Update(_editing, TimeSpan.FromMinutes(_minute), title);
        CancelEditor(); Render();
    }
    public void CancelEditor() { CancelDrag(); _editor.Visibility = Visibility.Collapsed; _editing = null; LeaveRequested?.Invoke(); }
    void CancelDrag()
    {
        var drag = _drag; _drag = null;
        if (drag != null) { Canvas.SetTop(drag, _oldTop); drag.ReleaseMouseCapture(); if (_loaded) Render(); }
    }
    public bool HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape && (IsDragging || IsEditing)) { if (IsDragging) CancelDrag(); else CancelEditor(); e.Handled = true; return true; }
        if (IsEditing && Keyboard.Modifiers == ModifierKeys.Alt && key is Key.Up or Key.Down)
        {
            _minute = Math.Clamp(_minute + (key == Key.Up ? -15 : 15), 0, 1439);
            _time.Text = $"{_date.Month}月{_date.Day}日  {_minute / 60:00}:{_minute % 60:00}";
            e.Handled = true; return true;
        }
        if (IsEditing && key == Key.Enter) { Save(); e.Handled = true; return true; }
        if (key == Key.N && Keyboard.Modifiers == ModifierKeys.Control) { OpenEditor(null, 9 * 60); e.Handled = true; return true; }
        return false;
    }
    public void ClearContent() { CancelEditor(); _timeline.Children.Clear(); _loaded = false; }
    public void UpdateNow() { if (_loaded && !IsDragging) Render(); }
}
