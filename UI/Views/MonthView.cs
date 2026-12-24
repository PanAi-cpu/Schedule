using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using TodayPanel.Models;
using TodayPanel.Services;
using Shape = System.Windows.Shapes.Shape;
using ShapesPath = System.Windows.Shapes.Path;

namespace TodayPanel.UI.Views;

/// <summary>
/// 月视图：周一为首的 6×7 网格 + 下方“本月目标”列表（按月份保存，可添加/勾选/编辑/删除）。
/// </summary>
public sealed class MonthView : Grid
{
    const double GoalsH = 168;
    const double MinTotalH = 506; // 日历最小 338 + 目标区 168，低于此高度整体可滚动

    readonly ScrollViewer _scroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };
    readonly Grid _inner = new();
    readonly Grid _cal = new();

    readonly Border _goalsHost = new();
    readonly StackPanel _goalList = new();
    readonly ScrollViewer _goalListScroll = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };
    readonly TextBlock _goalEmpty = new();
    readonly TextBlock _goalTitle = new();
    readonly TextBlock _goalCount = new();
    readonly TextBox _goalInput = new();
    readonly TextBlock _goalPlaceholder = new();
    readonly Dictionary<string, Border> _goalRowById = new();

    TaskStore? _store;
    DateOnly _monthStart;
    DateOnly _today;
    DateOnly _focus;
    bool _built;
    TextBox? _editBox;
    string? _editingGoalId;
    string? _selectedGoalId;

    public event Action<DateOnly>? DayClicked;
    public event Action? LeaveGoalsRequested;
    public event Action<int>? ShiftRequested;

    public bool IsTyping => _goalInput.IsKeyboardFocused || (_editBox != null && _editBox.IsKeyboardFocused);
    public bool IsGoalFocusWithin => _goalsHost.IsKeyboardFocusWithin;

    DateOnly MonthAnchor => new(_monthStart.Year, _monthStart.Month, 1);

    public MonthView()
    {
        SizeChanged += (_, _) => UpdateInnerHeight();
        _scroll.Content = _inner;
        Children.Add(_scroll);

        _inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _inner.RowDefinitions.Add(new RowDefinition { Height = new GridLength(GoalsH) });
        _inner.Children.Add(_cal);

        for (int c = 0; c < 7; c++)
            _cal.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _cal.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        for (int r = 0; r < 6; r++)
            _cal.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        BuildGoalsArea();
        Grid.SetRow(_goalsHost, 1);
        _inner.Children.Add(_goalsHost);
    }

    void UpdateInnerHeight()
    {
        double h = Math.Max(ActualHeight, MinTotalH);
        if (Math.Abs(_inner.Height - h) > 0.5) _inner.Height = h;
    }

    // ======================= 月历 =======================

    public void SetMonth(DateOnly monthStart, TaskStore store, DateOnly today, DateOnly focus)
    {
        _store = store;
        _today = today;
        _focus = focus;
        bool monthChanged = !_built || _monthStart.Year != monthStart.Year || _monthStart.Month != monthStart.Month;
        _monthStart = monthStart;
        _built = true;
        if (monthChanged)
        {
            _editingGoalId = null;
            _editBox = null;
            _selectedGoalId = null;
            ResetInput();
        }

        _cal.Children.Clear();
        for (int c = 0; c < 7; c++)
        {
            var h = new TextBlock
            {
                Text = Ui.Weekdays[c],
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
            Grid.SetRow(h, 0);
            Grid.SetColumn(h, c);
            _cal.Children.Add(h);
        }

        var gridStart = Ui.StartOfWeek(monthStart);
        for (int i = 0; i < 42; i++)
        {
            var day = gridStart.AddDays(i);
            var cell = BuildCell(day, store, today, focus);
            Grid.SetRow(cell, 1 + i / 7);
            Grid.SetColumn(cell, i % 7);
            _cal.Children.Add(cell);
        }

        RebuildGoals();
        UpdateInnerHeight();
    }

    Border BuildCell(DateOnly day, TaskStore store, DateOnly today, DateOnly focus)
    {
        bool inMonth = day.Year == _monthStart.Year && day.Month == _monthStart.Month;
        bool isToday = day == today;
        bool isFocus = day == focus;

        var cell = new Border
        {
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(6, 4, 6, 4),
            Cursor = Cursors.Hand,
            BorderThickness = isFocus ? new Thickness(1.2) : new Thickness(0),
        }.SR(Border.BackgroundProperty, "Brush.Cell");
        if (isFocus) cell.SR(Border.BorderBrushProperty, "Brush.Accent");

        cell.MouseEnter += (_, _) => cell.SR(Border.BackgroundProperty, "Brush.Hover");
        cell.MouseLeave += (_, _) => cell.SR(Border.BackgroundProperty, "Brush.Cell");
        cell.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            DayClicked?.Invoke(day);
        };

        var g = new Grid();
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        if (isToday)
        {
            var badge = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 2),
            }.SR(Border.BackgroundProperty, "Brush.Accent");
            var num = new TextBlock
            {
                Text = day.Day.ToString(),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }.SR(TextBlock.ForegroundProperty, "Brush.OnAccent");
            badge.Child = num;
            g.Children.Add(badge);
        }
        else
        {
            var num = new TextBlock
            {
                Text = day.Day.ToString(),
                FontSize = 12,
                FontWeight = inMonth ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(1, 1, 0, 2),
            }.SR(TextBlock.ForegroundProperty, inMonth ? "Brush.Text" : "Brush.TextTertiary");
            g.Children.Add(num);
        }

        if (inMonth)
        {
            var tasks = store.ForDate(day);
            if (tasks.Count > 0)
            {
                var sp = new StackPanel();
                int shown = Math.Min(2, tasks.Count);
                for (int i = 0; i < shown; i++)
                {
                    var t = tasks[i];
                    var line = new TextBlock
                    {
                        Text = t.Title,
                        FontSize = 10,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        TextWrapping = TextWrapping.NoWrap,
                        Margin = new Thickness(0, 1, 0, 0),
                    }.SR(TextBlock.ForegroundProperty, t.State == TaskState.Done ? "Brush.Done"
                        : t.State == TaskState.Doing ? "Brush.Accent" : "Brush.TextSecondary");
                    if (t.State == TaskState.Done) line.TextDecorations = TextDecorations.Strikethrough;
                    sp.Children.Add(line);
                }
                if (tasks.Count > 2)
                {
                    var more = new TextBlock
                    {
                        Text = $"+{tasks.Count - 2}",
                        FontSize = 10,
                        Margin = new Thickness(0, 1, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Right,
                    }.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
                    sp.Children.Add(more);
                }
                Grid.SetRow(sp, 1);
                g.Children.Add(sp);
            }
        }

        cell.Child = g;
        return cell;
    }

    // ======================= 本月目标 =======================

    void BuildGoalsArea()
    {
        _goalsHost.BorderThickness = new Thickness(0, 1, 0, 0);
        _goalsHost.SR(Border.BorderBrushProperty, "Brush.Divider");
        _goalsHost.Margin = new Thickness(0, 6, 0, 0);
        _goalsHost.Padding = new Thickness(0, 6, 0, 0);

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // 头部
        var head = new Grid { Margin = new Thickness(2, 0, 2, 2) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleStack = new StackPanel { Orientation = Orientation.Horizontal };
        _goalTitle.Text = "本月目标";
        _goalTitle.FontSize = 12.5;
        _goalTitle.FontWeight = FontWeights.SemiBold;
        _goalTitle.SR(TextBlock.ForegroundProperty, "Brush.Text");
        titleStack.Children.Add(_goalTitle);
        var hint = new TextBlock { Text = "这个月要达到的", FontSize = 10.5, Margin = new Thickness(6, 2, 0, 0) }
            .SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        titleStack.Children.Add(hint);
        head.Children.Add(titleStack);
        _goalCount.FontSize = 11;
        _goalCount.VerticalAlignment = VerticalAlignment.Center;
        _goalCount.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        Grid.SetColumn(_goalCount, 1);
        head.Children.Add(_goalCount);
        root.Children.Add(head);

        // 列表（内部滚动）+ 空状态
        _goalListScroll.Content = _goalList;
        Grid.SetRow(_goalListScroll, 1);
        root.Children.Add(_goalListScroll);

        _goalEmpty.Text = "还没有目标，写下这个月的第一件事";
        _goalEmpty.FontSize = 11.5;
        _goalEmpty.HorizontalAlignment = HorizontalAlignment.Center;
        _goalEmpty.VerticalAlignment = VerticalAlignment.Center;
        _goalEmpty.IsHitTestVisible = false;
        _goalEmpty.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        Grid.SetRow(_goalEmpty, 1);
        root.Children.Add(_goalEmpty);

        // 输入框
        var inputWrap = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(0, 1, 0, 0),
        }.SR(Border.BorderBrushProperty, "Brush.DividerFaint");
        var inputGrid = new Grid();
        _goalInput.FontSize = 12;
        _goalInput.BorderThickness = new Thickness(0);
        _goalInput.Background = Brushes.Transparent;
        _goalInput.Padding = new Thickness(5, 5, 5, 5);
        _goalInput.MaxLength = 1000;
        _goalInput.SR(TextBox.ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent").SR(TextBox.SelectionBrushProperty, "Brush.Accent");
        _goalInput.KeyDown += GoalInput_KeyDown;
        _goalInput.TextChanged += (_, _) => UpdateGoalPlaceholder();
        inputGrid.Children.Add(_goalInput);
        _goalPlaceholder.Text = "＋ 添加本月目标，回车确认";
        _goalPlaceholder.FontSize = 12;
        _goalPlaceholder.Margin = new Thickness(8, 0, 0, 0);
        _goalPlaceholder.VerticalAlignment = VerticalAlignment.Center;
        _goalPlaceholder.IsHitTestVisible = false;
        _goalPlaceholder.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        inputGrid.Children.Add(_goalPlaceholder);
        inputWrap.Child = inputGrid;
        Grid.SetRow(inputWrap, 2);
        root.Children.Add(inputWrap);

        _goalsHost.Child = root;
    }

    void UpdateGoalPlaceholder()
    {
        if (_goalPlaceholder != null)
            _goalPlaceholder.Visibility = _goalInput.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    List<MonthGoal> CurrentGoals() => _store?.GoalsForMonth(MonthAnchor) ?? new List<MonthGoal>();

    void RebuildGoals()
    {
        string? focusedRowId = null;
        foreach (var kv in _goalRowById)
            if (kv.Value.IsKeyboardFocused) { focusedRowId = kv.Key; break; }

        _goalRowById.Clear();
        _goalList.Children.Clear();
        var goals = CurrentGoals();
        int done = goals.Count(g => g.Done);
        _goalCount.Text = goals.Count == 0 ? "" : $"{done}/{goals.Count} 已完成";
        _goalEmpty.Visibility = goals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (_selectedGoalId != null && !goals.Any(g => g.Id == _selectedGoalId)) _selectedGoalId = null;
        foreach (var g in goals)
        {
            var row = _editingGoalId == g.Id ? BuildGoalEditRow(g) : BuildGoalRow(g);
            _goalRowById[g.Id] = row;
            _goalList.Children.Add(row);
        }
        if (focusedRowId != null && _editingGoalId == null && _selectedGoalId != null)
            FocusGoalRow(_selectedGoalId);
    }

    Border BuildGoalRow(MonthGoal g)
    {
        bool selected = g.Id == _selectedGoalId;
        var row = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 0, 2, 0),
            Background = Brushes.Transparent,
            Focusable = true,
            FocusVisualStyle = null,
            Cursor = Cursors.Hand,
            Tag = g,
        };
        if (selected) row.SR(Border.BackgroundProperty, "Brush.Selected");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });

        // 勾选圆点（单击切换完成）
        var hit = new Border { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        var icon = BuildGoalIcon(g.Done);
        hit.Child = icon;
        hit.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _selectedGoalId = g.Id;
            row.Focus();
            _store?.ToggleGoal(g);
            RebuildGoals();
        };
        Grid.SetColumn(hit, 0);
        grid.Children.Add(hit);

        var text = new TextBlock
        {
            Text = g.Text,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
            Margin = new Thickness(4, 0, 4, 0),
        }.SR(TextBlock.ForegroundProperty, g.Done ? "Brush.Done" : "Brush.Text");
        if (g.Done) text.TextDecorations = TextDecorations.Strikethrough;
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var del = new Border
        {
            Width = 22,
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = new TextBlock
            {
                Text = "×",
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }.SR(TextBlock.ForegroundProperty, "Brush.TextTertiary"),
        };
        del.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            DeleteGoal(g);
        };
        Grid.SetColumn(del, 2);
        grid.Children.Add(del);

        row.Child = grid;

        row.MouseEnter += (_, _) => { if (g.Id != _selectedGoalId) row.SR(Border.BackgroundProperty, "Brush.Hover"); };
        row.MouseLeave += (_, _) =>
        {
            if (g.Id == _selectedGoalId) row.SR(Border.BackgroundProperty, "Brush.Selected");
            else row.Background = Brushes.Transparent;
        };
        row.GotKeyboardFocus += (_, _) =>
        {
            if (_selectedGoalId != g.Id)
            {
                _selectedGoalId = g.Id;
                UpdateGoalSelection();
            }
        };
        row.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            _selectedGoalId = g.Id;
            row.Focus();
            UpdateGoalSelection();
            if (e.ClickCount == 2) StartGoalEdit(g);
        };
        return row;
    }

    Border BuildGoalEditRow(MonthGoal g)
    {
        var tb = new TextBox
        {
            Text = g.Text,
            FontSize = 12.5,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(6, 5, 6, 5),
            VerticalContentAlignment = VerticalAlignment.Center,
            Tag = g,
        }.SR(TextBox.ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent").SR(TextBox.SelectionBrushProperty, "Brush.Accent");

        tb.KeyDown += (_, e) =>
        {
            if (e.Key == Key.ImeProcessed) return;
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CommitGoalEdit(g, tb.Text);
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelGoalEdit(g);
            }
            else if (e.Key == Key.Tab)
            {
                e.Handled = true;
                CommitGoalEdit(g, tb.Text);
                LeaveGoalsRequested?.Invoke();
            }
        };
        tb.LostKeyboardFocus += (_, _) =>
        {
            if (_editingGoalId != g.Id) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_editingGoalId == g.Id) CancelGoalEdit(g);
            }));
        };

        _editBox = tb;
        var row = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(2, 0, 2, 0),
            Child = tb,
        }.SR(Border.BackgroundProperty, "Brush.Selected");

        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            if (_editBox == tb && _editingGoalId == g.Id)
            {
                tb.Focus();
                tb.SelectAll();
            }
        }));
        return row;
    }

    FrameworkElement BuildGoalIcon(bool done)
    {
        var box = new Grid { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (done)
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
        }
        else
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
        }
        return box;
    }

    void UpdateGoalSelection()
    {
        foreach (var kv in _goalRowById)
        {
            if (kv.Key == _selectedGoalId) kv.Value.SR(Border.BackgroundProperty, "Brush.Selected");
            else if (!kv.Value.IsMouseOver) kv.Value.Background = Brushes.Transparent;
            else kv.Value.SR(Border.BackgroundProperty, "Brush.Hover");
        }
    }

    void FocusGoalRow(string id)
    {
        if (!_goalRowById.TryGetValue(id, out var row)) return;
        _selectedGoalId = id;
        UpdateGoalSelection();
        row.Focus();
        row.BringIntoView();
    }

    void FocusGoalByIndex(int idx)
    {
        var goals = CurrentGoals();
        if (goals.Count == 0) { _goalInput.Focus(); return; }
        idx = Math.Clamp(idx, 0, goals.Count - 1);
        FocusGoalRow(goals[idx].Id);
    }

    void StartGoalEdit(MonthGoal g)
    {
        _selectedGoalId = g.Id;
        _editingGoalId = g.Id;
        RebuildGoals();
    }

    void CommitGoalEdit(MonthGoal g, string text)
    {
        if (_editingGoalId != g.Id) return;
        var trimmed = (text ?? "").Trim();
        _editingGoalId = null;
        _editBox = null;
        if (trimmed.Length > 0) _store?.UpdateGoal(g, trimmed);
        RebuildGoals();
        FocusGoalRow(g.Id);
    }

    void CancelGoalEdit(MonthGoal g)
    {
        if (_editingGoalId != g.Id) return;
        _editingGoalId = null;
        _editBox = null;
        RebuildGoals();
        FocusGoalRow(g.Id);
    }

    void AddGoalFromInput()
    {
        if (_store == null) return;
        var text = _goalInput.Text.Trim();
        if (text.Length == 0) return;
        var g = _store.AddGoal(MonthAnchor, text);
        _goalInput.Text = "";
        UpdateGoalPlaceholder();
        _selectedGoalId = g.Id;
        RebuildGoals();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _goalListScroll.ScrollToEnd()));
        Diag.Log("goal added");
    }

    void DeleteGoal(MonthGoal g)
    {
        // 快照：RemoveGoal 会直接改 store 里的活列表
        var snapshot = CurrentGoals().ToList();
        int idx = snapshot.FindIndex(x => x.Id == g.Id);
        _store?.RemoveGoal(MonthAnchor, g);
        _selectedGoalId = null;
        if (snapshot.Count > 1 && idx >= 0)
        {
            int ni = idx < snapshot.Count - 1 ? idx + 1 : idx - 1;
            _selectedGoalId = snapshot[ni].Id;
        }
        _editingGoalId = null;
        _editBox = null;
        RebuildGoals();
        if (_selectedGoalId != null) FocusGoalRow(_selectedGoalId);
        else _goalInput.Focus();
        Diag.Log("goal removed");
    }

    void GoalInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            AddGoalFromInput();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_goalInput.Text.Length > 0)
            {
                _goalInput.Text = "";
                UpdateGoalPlaceholder();
            }
            else
            {
                LeaveGoalsRequested?.Invoke();
            }
        }
        else if (e.Key == Key.Tab)
        {
            e.Handled = true;
            LeaveGoalsRequested?.Invoke();
        }
        else if (e.Key == Key.PageUp)
        {
            e.Handled = true;
            ShiftRequested?.Invoke(-1);
        }
        else if (e.Key == Key.PageDown)
        {
            e.Handled = true;
            ShiftRequested?.Invoke(1);
        }
    }

    // ======================= 对外焦点/键盘接口 =======================

    /// <summary>Tab 从日历进入目标区：优先选中已有目标，空则落到输入框。</summary>
    public void FocusGoals()
    {
        var goals = CurrentGoals();
        if (goals.Count == 0) { _goalInput.Focus(); return; }
        var target = _selectedGoalId != null && goals.Any(g => g.Id == _selectedGoalId)
            ? _selectedGoalId
            : goals[0].Id;
        FocusGoalRow(target);
    }

    /// <summary>目标行获得焦点时的键盘操作；TextBox（输入/编辑）由自身处理，不经过这里。</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        if (!_goalsHost.IsKeyboardFocusWithin) return false;
        if (_goalInput.IsKeyboardFocused || (_editBox != null && _editBox.IsKeyboardFocused)) return false;
        var goals = CurrentGoals();
        int idx = _selectedGoalId == null ? -1 : goals.FindIndex(g => g.Id == _selectedGoalId);
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                LeaveGoalsRequested?.Invoke();
                return true;
            case Key.Up:
                e.Handled = true;
                if (goals.Count > 0) FocusGoalByIndex(idx < 0 ? 0 : idx - 1);
                return true;
            case Key.Down:
                e.Handled = true;
                if (goals.Count > 0) FocusGoalByIndex(idx < 0 ? 0 : idx + 1);
                return true;
            case Key.Space:
                e.Handled = true;
                if (idx >= 0)
                {
                    var g = goals[idx];
                    _store?.ToggleGoal(g);
                    RebuildGoals();
                    FocusGoalRow(g.Id);
                }
                return true;
            case Key.Enter:
                e.Handled = true;
                if (idx >= 0) StartGoalEdit(goals[idx]);
                return true;
            case Key.Delete:
                e.Handled = true;
                if (idx >= 0) DeleteGoal(goals[idx]);
                return true;
            case Key.Left:
            case Key.Right:
            case Key.Tab:
                e.Handled = true;
                if (e.Key == Key.Tab) LeaveGoalsRequested?.Invoke();
                return true;
        }
        return false;
    }

    /// <summary>即将离开月视图（切 Tab / 点日期 / 切层）时：取消编辑、把焦点交回上层。</summary>
    public void PrepareLeave()
    {
        if (_editingGoalId != null)
        {
            _editingGoalId = null;
            _editBox = null;
            RebuildGoals();
        }
        if (_goalsHost.IsKeyboardFocusWithin)
        {
            try { Keyboard.ClearFocus(); } catch { /* ignore */ }
        }
    }

    /// <summary>收起面板后释放月历与目标行视觉，降低常驻内存；下次展开会重建。</summary>
    public void ClearContent()
    {
        _cal.Children.Clear();
        _goalRowById.Clear();
        _goalList.Children.Clear();
        _editBox = null;
        _editingGoalId = null;
        _selectedGoalId = null;
        _built = false;
    }

    /// <summary>收起面板时清掉未提交的输入。</summary>
    public void ResetInput()
    {
        _editingGoalId = null;
        _editBox = null;
        _goalInput.Text = "";
        UpdateGoalPlaceholder();
    }
}
