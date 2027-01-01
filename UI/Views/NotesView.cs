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
    readonly Button[] _switches = new Button[2];
    int _page = 1;
    DateOnly _date;
    bool _week, _loading;

    public event Action? Leave;
    public event Action? Dismiss;

    public NotesView(TaskStore store, bool stacked)
    {
        _store = store;
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 2; i++)
        {
            int index = i;
            var body = new DockPanel();
            var label = _labels[i] = new TextBlock
            {
                FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 3, 0, 2)
            }.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            var header = new DockPanel { Margin = new Thickness(0, 3, 3, 1) };
            var toggle = _switches[i] = new Button
            {
                Content = i == 1 ? "日记" : "备忘录", Focusable = false,
                Cursor = Cursors.Hand, FontSize = 11.5,
                ToolTip = i == 1 ? "打开日记 · Ctrl+J" : "返回备忘录 · Ctrl+M"
            };
            toggle.SetResourceReference(StyleProperty, "NoteSwitch");
            toggle.Click += (_, _) => FocusField(index == 0);
            DockPanel.SetDock(toggle, Dock.Right);
            header.Children.Add(toggle);
            header.Children.Add(label);
            DockPanel.SetDock(header, Dock.Top);
            body.Children.Add(header);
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
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    if (!_week && index == 0) FocusField(true);
                    else Dismiss?.Invoke();
                    return;
                }
                if (e.Key != Key.Tab) return;
                e.Handled = true;
                int next = index + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1);
                if (_week && (next is 0 or 1)) _fields[next].Focus();
                else Leave?.Invoke();
            };

            Children.Add(frame);
        }
        ResetPage();
    }

    public void ResetPage() => SetPage(_week ? 0 : 1);

    void SetPage(int page)
    {
        _page = page;
        for (int i = 0; i < 2; i++)
        {
            SetColumn(Children[i], _week ? i : 0);
            SetColumnSpan(Children[i], _week ? 1 : 2);
            Children[i].Visibility = _week || i == page ? Visibility.Visible : Visibility.Collapsed;
            _switches[i].Visibility = _week ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public void FocusField(bool? memo = null)
    {
        int index = memo.HasValue ? (memo.Value ? 1 : 0) : (_week ? 0 : _page);
        if (!_week && index != _page) SetPage(index);
        var field = _fields[index];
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
        if (changed) ResetPage();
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
