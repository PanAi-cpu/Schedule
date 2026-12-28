using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

public sealed class NotesView : Grid
{
    readonly TaskStore _store;
    readonly TextBox[] _fields = new TextBox[2];
    readonly TextBlock[] _labels = new TextBlock[2];
    readonly TextBlock[] _hints = new TextBlock[2];
    DateOnly _date;
    bool _week, _loading;

    public event Action? Leave;
    public event Action? Dismiss;

    public NotesView(TaskStore store, bool stacked)
    {
        _store = store;
        for (int i = 0; i < 2; i++)
        {
            if (stacked) RowDefinitions.Add(new RowDefinition());
            else ColumnDefinitions.Add(new ColumnDefinition());
            int index = i;
            var body = new DockPanel();
            var label = _labels[i] = new TextBlock
            {
                FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 3, 0, 2)
            }.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            DockPanel.SetDock(label, Dock.Top);
            body.Children.Add(label);
            var area = new Grid();
            var box = _fields[i] = new TextBox
            {
                Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                FontSize = 13, Padding = new Thickness(4, 2, 4, 2), AcceptsReturn = true,
                MaxLength = 20000, TextWrapping = TextWrapping.Wrap, IsReadOnly = store.IsReadOnly,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            }.SR(TextBox.ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent")
                .SR(TextBox.SelectionBrushProperty, "Brush.Accent");
            var hint = _hints[i] = new TextBlock
            {
                FontSize = 12, Margin = new Thickness(7, 3, 0, 0), IsHitTestVisible = false
            }.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            area.Children.Add(box);
            area.Children.Add(hint);
            body.Children.Add(area);
            var frame = new Border
            {
                Child = body, BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = stacked ? new Thickness(12, 0, 12, 2) : new Thickness(4, 4, 4, 0),
                Background = Brushes.Transparent
            }.SR(Border.BorderBrushProperty, "Brush.Divider");
            frame.MouseLeftButtonDown += (_, _) => box.Focus();
            box.GotKeyboardFocus += (_, _) => frame.SR(Border.BorderBrushProperty, "Brush.Accent");
            box.LostKeyboardFocus += (_, _) =>
            {
                frame.SR(Border.BorderBrushProperty, "Brush.Divider");
                _store.Flush();
            };
            box.TextChanged += (_, _) =>
            {
                hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (!_loading) _store.SetNote(_date, _week, index == 1, box.Text);
            };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.ImeProcessed) return;
                if (e.Key == Key.Escape) { e.Handled = true; Dismiss?.Invoke(); }
                if (e.Key != Key.Tab) return;
                e.Handled = true;
                int next = index + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                if (next is 0 or 1) _fields[next].Focus();
                else Leave?.Invoke();
            };
            if (stacked) SetRow(frame, i);
            else SetColumn(frame, i);
            Children.Add(frame);
        }
    }

    public void FocusField(bool memo = false)
    {
        var field = _fields[memo ? 1 : 0];
        field.Focus();
        field.CaretIndex = field.Text.Length;
        field.ScrollToEnd();
    }

    public void ShowPeriod(DateOnly date, bool week)
    {
        date = week ? Ui.StartOfWeek(date) : date;
        bool changed = date != _date || week != _week;
        _date = date;
        _week = week;
        _loading = true;
        try
        {
            string suffix = !week && date != DateOnly.FromDateTime(DateTime.Now) ? $"   {date:M月d日}" : "";
            _labels[0].Text = week ? "周记" : "日记" + suffix;
            _labels[1].Text = week ? "周备忘录" : "当日备忘录" + suffix;
            _hints[0].Text = week ? "这一周的回顾…" : "记录这一天…";
            _hints[1].Text = week ? "记下这周要跟进的事…" : "随手记步骤，回车换行…";
            for (int i = 0; i < 2; i++)
            {
                var field = _fields[i];
                string value = _store.GetNote(date, week, i == 1);
                if (!changed && (field.IsKeyboardFocused || field.Text == value)) continue;
                // 切换日期后清除上一天的撤销栈，防止 Ctrl+Z 把文字带到另一天。
                field.IsUndoEnabled = false;
                field.Text = value;
                field.IsUndoEnabled = true;
                field.CaretIndex = value.Length;
            }
        }
        finally { _loading = false; }
    }
}
