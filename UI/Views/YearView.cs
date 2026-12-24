using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TodayPanel.UI.Views;

/// <summary>年视图：12 个月热力格，颜色深浅表示任务密度（0 / 1–2 / 3–5 / 6+）。</summary>
public sealed class YearView : Grid
{
    readonly UniformGrid _ug = new() { Rows = 3, Columns = 4 };

    public event Action<int, int>? MonthClicked;

    public YearView()
    {
        Children.Add(_ug);
    }

    public void ClearContent() => _ug.Children.Clear();

    public void SetYear(int year, Func<int, int, int> countInMonth, DateOnly today)
    {
        _ug.Children.Clear();
        for (int m = 1; m <= 12; m++)
        {
            int count = countInMonth(year, m);
            bool isCurrent = year == today.Year && m == today.Month;

            string bgKey = count == 0 ? "Brush.Cell" : count <= 2 ? "Brush.Heat1" : count <= 5 ? "Brush.Heat2" : "Brush.Heat3";
            var cell = new Border
            {
                Margin = new Thickness(6),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10),
                Cursor = Cursors.Hand,
            }.SR(Border.BackgroundProperty, bgKey);
            if (isCurrent)
            {
                cell.BorderThickness = new Thickness(1.4);
                cell.SR(Border.BorderBrushProperty, "Brush.Accent");
            }

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = new TextBlock { Text = $"{m}月", FontSize = 15, FontWeight = FontWeights.SemiBold }
                .SR(TextBlock.ForegroundProperty, "Brush.Text");
            g.Children.Add(title);

            var cnt = new TextBlock
            {
                Text = count == 0 ? "暂无任务" : $"{count} 项",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
            }.SR(TextBlock.ForegroundProperty, count >= 6 ? "Brush.Text" : "Brush.TextSecondary");
            Grid.SetRow(cnt, 2);
            g.Children.Add(cnt);

            cell.Child = g;

            cell.MouseEnter += (_, _) =>
            {
                if (!isCurrent)
                {
                    cell.BorderThickness = new Thickness(1);
                    cell.SR(Border.BorderBrushProperty, "Brush.Divider");
                }
            };
            cell.MouseLeave += (_, _) =>
            {
                if (!isCurrent) cell.BorderThickness = new Thickness(0);
            };

            int mm = m;
            cell.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                MonthClicked?.Invoke(year, mm);
            };

            _ug.Children.Add(cell);
        }
    }
}
