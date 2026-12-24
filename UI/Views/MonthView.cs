using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TodayPanel.Models;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

/// <summary>月视图：周一为首的 6×7 网格，每格 日期 + 最多 2 条标题 + "+N"。</summary>
public sealed class MonthView : Grid
{
    readonly Grid _grid = new();
    DateOnly _monthStart;

    public event Action<DateOnly>? DayClicked;

    public MonthView()
    {
        for (int c = 0; c < 7; c++)
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        for (int r = 0; r < 6; r++)
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Children.Add(_grid);
    }

    public void SetMonth(DateOnly monthStart, TaskStore store, DateOnly today, DateOnly focus)
    {
        _monthStart = monthStart;
        _grid.Children.Clear();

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
            _grid.Children.Add(h);
        }

        var gridStart = Ui.StartOfWeek(monthStart);
        for (int i = 0; i < 42; i++)
        {
            var day = gridStart.AddDays(i);
            var cell = BuildCell(day, store, today, focus);
            Grid.SetRow(cell, 1 + i / 7);
            Grid.SetColumn(cell, i % 7);
            _grid.Children.Add(cell);
        }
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
}
