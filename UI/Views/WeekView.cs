using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TodayPanel.Models;

namespace TodayPanel.UI.Views;

/// <summary>周视图：7 列 24 小时时间轴，任务为短条，当前时间一条横线。</summary>
public sealed class WeekView : Grid
{
    const double Gutter = 44;
    const double HourH = 60;
    const double HeaderH = 34;
    const double BarH = 22;
    const double TotalH = 24 * HourH;

    readonly double _usableW;
    readonly double _colW;
    readonly Grid _colHeader;
    readonly ScrollViewer _scroll;
    readonly Canvas _bars;
    readonly WeekCanvas _canvas;
    readonly Border _nowLine;
    readonly Border _nowDot;

    DateOnly _weekStart;
    bool _built;

    public event Action<TaskItem>? TaskClicked;

    public WeekView(double width)
    {
        _usableW = width - 8; // 给细滚动条留位
        _colW = (_usableW - Gutter) / 7;

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeaderH) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _colHeader = new Grid { Height = HeaderH };
        _colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gutter) });
        for (int i = 0; i < 7; i++)
            _colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_colW) });
        Children.Add(_colHeader);

        _canvas = new WeekCanvas
        {
            Width = _usableW,
            Height = TotalH,
            HorizontalAlignment = HorizontalAlignment.Left,
            Gutter = Gutter,
            ColW = _colW,
            TodayCol = -1,
        };
        _bars = new Canvas { Width = _usableW, Height = TotalH, Background = Brushes.Transparent };

        _nowLine = new Border
        {
            Height = 1.5,
            Width = _usableW - Gutter,
            CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        }.SR(Border.BackgroundProperty, "Brush.Accent");
        _nowDot = new Border
        {
            Width = 7,
            Height = 7,
            CornerRadius = new CornerRadius(3.5),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        }.SR(Border.BackgroundProperty, "Brush.Accent");
        Canvas.SetZIndex(_nowLine, 100);
        Canvas.SetZIndex(_nowDot, 100);
        _bars.Children.Add(_nowLine);
        _bars.Children.Add(_nowDot);

        var content = new Grid { Width = _usableW, Height = TotalH, HorizontalAlignment = HorizontalAlignment.Left };
        content.Children.Add(_canvas);
        content.Children.Add(_bars);

        _scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = content,
            CanContentScroll = false,
        };
        SetRow(_scroll, 1);
        Children.Add(_scroll);
    }

    public void SetWeek(DateOnly weekStart, Dictionary<DateOnly, List<TaskItem>> map, DateOnly today, bool scrollToNow)
    {
        double prevOffset = _scroll.VerticalOffset;
        bool sameWeek = _built && weekStart == _weekStart;
        _weekStart = weekStart;
        _built = true;

        // ---- 列头 ----
        _colHeader.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var day = weekStart.AddDays(i);
            bool isToday = day == today;
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

            var wd = new TextBlock { Text = Ui.Weekdays[i], FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center }
                .SR(TextBlock.ForegroundProperty, isToday ? "Brush.Accent" : "Brush.TextTertiary");
            sp.Children.Add(wd);

            if (isToday)
            {
                var badge = new Border
                {
                    Width = 20,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                }.SR(Border.BackgroundProperty, "Brush.Accent");
                var num = new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                }.SR(TextBlock.ForegroundProperty, "Brush.OnAccent");
                badge.Child = num;
                sp.Children.Add(badge);
            }
            else
            {
                var num = new TextBlock
                {
                    Text = day.Day.ToString(),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 2, 0, 0),
                }.SR(TextBlock.ForegroundProperty, "Brush.Text");
                sp.Children.Add(num);
            }

            Grid.SetColumn(sp, i + 1);
            _colHeader.Children.Add(sp);
        }

        _canvas.TodayCol = today >= weekStart && today <= weekStart.AddDays(6)
            ? today.DayNumber - weekStart.DayNumber
            : -1;
        _canvas.InvalidateVisual();

        // ---- 任务短条 ----
        for (int i = _bars.Children.Count - 1; i >= 0; i--)
        {
            var c = _bars.Children[i];
            if (!ReferenceEquals(c, _nowLine) && !ReferenceEquals(c, _nowDot)) _bars.Children.RemoveAt(i);
        }

        int maxY = 24 * 60 - 1;
        for (int col = 0; col < 7; col++)
        {
            var day = weekStart.AddDays(col);
            if (!map.TryGetValue(day, out var list) || list.Count == 0) continue;

            var sorted = list.OrderBy(t => t.MinuteOfDay).ThenBy(t => t.CreatedAt).ToList();
            var laneLastY = new List<int>();
            var placed = new List<(TaskItem t, int lane, int y)>();
            foreach (var t in sorted)
            {
                int y = Math.Min(t.MinuteOfDay, maxY);
                int lane = -1;
                for (int l = 0; l < laneLastY.Count; l++)
                {
                    if (laneLastY[l] <= y) { lane = l; break; }
                }
                if (lane < 0)
                {
                    lane = laneLastY.Count;
                    laneLastY.Add(int.MinValue);
                }
                laneLastY[lane] = t.EndMinute;
                placed.Add((t, lane, y));
            }

            int lanes = laneLastY.Count;
            double colX = Gutter + col * _colW;
            double laneW = (_colW - 3 - (lanes - 1) * 2) / lanes;
            foreach (var (t, lane, y) in placed)
            {
                var bar = BuildBar(t, Math.Max(22, laneW - 2));
                Canvas.SetLeft(bar, colX + 1 + lane * (laneW + 2));
                Canvas.SetTop(bar, y + 1);
                _bars.Children.Add(bar);
            }
        }

        if (!_bars.Children.Contains(_nowLine)) _bars.Children.Add(_nowLine);
        if (!_bars.Children.Contains(_nowDot)) _bars.Children.Add(_nowDot);
        UpdateNow(DateTime.Now);

        // ---- 滚动位置 ----
        bool todayInWeek = today >= weekStart && today <= weekStart.AddDays(6);
        double target;
        if (scrollToNow || !sameWeek)
        {
            if (todayInWeek)
            {
                target = (DateTime.Now.Hour - 1) * HourH;
            }
            else
            {
                int earliest = 24 * 60;
                foreach (var l in map.Values) foreach (var t in l) earliest = Math.Min(earliest, t.MinuteOfDay);
                target = earliest < 24 * 60 ? (earliest / 60 - 1) * HourH : 8 * HourH;
            }
        }
        else
        {
            target = scrollToNow ? 0 : prevOffset;
        }
        target = Math.Clamp(target, 0, TotalH);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => _scroll.ScrollToVerticalOffset(target)));
    }

    FrameworkElement BuildBar(TaskItem t, double width)
    {
        var text = new TextBlock
        {
            Text = $"{t.Time} {t.Title}",
            FontSize = 10.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextWrapping = TextWrapping.NoWrap,
        };

        string bgKey, fgKey;
        if (t.State == TaskState.Doing)
        {
            bgKey = "Brush.Accent";
            fgKey = "Brush.OnAccent";
        }
        else if (t.State == TaskState.Done)
        {
            bgKey = "Brush.BarDoneBg";
            fgKey = "Brush.Done";
            text.TextDecorations = TextDecorations.Strikethrough;
        }
        else
        {
            bgKey = "Brush.BarTodoBg";
            fgKey = "Brush.Text";
        }
        text.SR(TextBlock.ForegroundProperty, fgKey);

        var bar = new Border
        {
            Height = Math.Max(2, t.DurationMinutes - 2),
            Width = width,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 0, 4, 0),
            Child = text,
            Cursor = Cursors.Hand,
            Tag = t,
            ClipToBounds = true,
            ToolTip = $"{t.Time} – {t.EndMinute / 60:00}:{t.EndMinute % 60:00} {t.Title}",
        }.SR(Border.BackgroundProperty, bgKey);

        bar.MouseEnter += (_, _) => bar.Opacity = 0.86;
        bar.MouseLeave += (_, _) => bar.Opacity = 1;
        bar.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            TaskClicked?.Invoke(t);
        };
        return bar;
    }

    /// <summary>收起面板后释放周视图的列头与任务条视觉；再次展开会重建。</summary>
    public void ClearContent()
    {
        for (int i = _bars.Children.Count - 1; i >= 0; i--)
        {
            var c = _bars.Children[i];
            if (!ReferenceEquals(c, _nowLine) && !ReferenceEquals(c, _nowDot)) _bars.Children.RemoveAt(i);
        }
        _colHeader.Children.Clear();
        _nowLine.Visibility = Visibility.Collapsed;
        _nowDot.Visibility = Visibility.Collapsed;
        _built = false;
    }

    public void UpdateNow(DateTime now)
    {
        if (!_built) return;
        var today = DateOnly.FromDateTime(now);
        if (today < _weekStart || today > _weekStart.AddDays(6))
        {
            _nowLine.Visibility = Visibility.Collapsed;
            _nowDot.Visibility = Visibility.Collapsed;
            return;
        }
        _nowLine.Visibility = Visibility.Visible;
        _nowDot.Visibility = Visibility.Visible;
        double y = now.Hour * 60 + now.Minute + now.Second / 60.0;
        Canvas.SetLeft(_nowLine, Gutter);
        Canvas.SetTop(_nowLine, y - 0.75);
        Canvas.SetLeft(_nowDot, Gutter - 3.5);
        Canvas.SetTop(_nowDot, y - 3.5);
    }
}

/// <summary>时间轴网格与刻度的轻量绘制。</summary>
sealed class WeekCanvas : FrameworkElement
{
    const double HourH = 60;

    public double Gutter = 44;
    public double ColW = 90;
    public int TodayCol = -1;

    protected override Size MeasureOverride(Size availableSize) => new(availableSize.Width, 24 * HourH);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        var divider = TryFindResource("Brush.Divider") as Brush ?? Brushes.Gainsboro;
        var faint = TryFindResource("Brush.DividerFaint") as Brush ?? divider;
        var tint = TryFindResource("Brush.TodayTint") as Brush ?? Brushes.Transparent;
        var label = TryFindResource("Brush.TextTertiary") as Brush ?? Brushes.Gray;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (TodayCol >= 0)
            dc.DrawRectangle(tint, null, new Rect(Gutter + TodayCol * ColW, 0, ColW, h));

        var pen = new Pen(divider, 1);
        pen.Freeze();
        var penFaint = new Pen(faint, 1);
        penFaint.Freeze();

        for (int i = 0; i <= 7; i++)
        {
            double x = Gutter + i * ColW;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, h));
        }

        var tf = new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        for (int hour = 0; hour < 24; hour++)
        {
            double y = hour * HourH;
            dc.DrawLine(pen, new Point(Gutter, y), new Point(w, y));
            dc.DrawLine(penFaint, new Point(Gutter, y + HourH / 2), new Point(w, y + HourH / 2));
            var ft = new FormattedText($"{hour:00}:00", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 10, label, dpi);
            dc.DrawText(ft, new Point(Gutter - 8 - ft.Width, y + 3));
        }

        dc.DrawLine(pen, new Point(Gutter, 0), new Point(Gutter, h));
    }
}
