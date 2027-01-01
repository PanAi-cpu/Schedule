using System.Windows;
using System.Windows.Controls;
using TodayPanel.Native;
using TodayPanel.UI.Views;

namespace TodayPanel.UI;

public partial class PanelWindow
{
    internal TrayIcon? Tray { get; set; }
    bool _pinned;
    PythonView? _python;
    TimerView? _timerView;

    internal void ResumeTimer() => _timerView?.Refresh();

    void UpdateTools()
    {
        bool daily = _layer == Layer.Today || _tab == DetailTab.Day;
        var notes = _layer == Layer.Today ? _todayNotes : _detailNotes;
        JournalButton.Content = daily ? (notes.JournalVisible ? "备忘录" : "日记") : "返回";
        PinButton.Content = _pinned ? "已固定" : "固定";
        PinButton.ToolTip = _pinned ? "点击取消固定" : "固定后切换窗口仍保持展开";
        void Highlight(Button b, bool active)
        {
            b.BorderThickness = new Thickness(0, 0, 0, active && b != PinButton ? 2 : 0);
            b.SR(ForegroundProperty, active ? "Brush.ToolInk" : "Brush.TextSecondary");
        }
        Highlight(JournalButton, daily && notes.JournalVisible && !ToolHost.IsVisible);
        Highlight(PinButton, _pinned);
        PinButton.FontWeight = _pinned ? FontWeights.SemiBold : FontWeights.Normal;
        Highlight(FocusButton, _timerView?.IsVisible == true);
        Highlight(PythonButton, _python?.Parent == ToolHost);
    }

    void PinClick(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        _leaveTimer.Stop();
        UpdateTools();
    }

    void JournalClick(object sender, RoutedEventArgs e)
    {
        if (IsDragging || _editingId != null || _day.IsEditing) return;
        CloseTool();
        if (_layer == Layer.Detail && _tab != DetailTab.Day) { CollapseToTodayFromDetail(); return; }
        var notes = _layer == Layer.Today ? _todayNotes : _detailNotes;
        notes.FocusField(notes.JournalVisible);
    }

    void FocusClick(object sender, RoutedEventArgs e)
    {
        if (Tray == null) return;
        _timerView ??= new TimerView(_settings, Tray, CloseTool);
        OpenTool(_timerView, 450, 388);
    }

    void PythonClick(object sender, RoutedEventArgs e)
    {
        _python ??= new PythonView(CloseTool, () =>
        {
            if (_closing)
            {
                void Reopen(CollapseReason _)
                {
                    Collapsed -= Reopen;
                    Dispatcher.BeginInvoke(new Action(() => { ShowPanel(); PythonClick(sender, e); }));
                }
                Collapsed += Reopen;
                return;
            }
            if (!_isOpen) ShowPanel();
            Activate();
            PythonClick(sender, e);
        });
        if (_python.ActivateDetached()) return;
        OpenTool(_python, DetailWidth, 530);
    }

    void OpenTool(FrameworkElement view, double width, double height)
    {
        if (IsDragging || _editingId != null || _day.IsEditing) return;
        if (view.Parent == ToolHost) { CloseTool(); return; }
        ToolHost.Children.Clear();
        CalendarHost.Visibility = Visibility.Collapsed;
        ToolHost.Visibility = Visibility.Visible;
        ToolHost.Children.Add(view);
        AnimateWindowTo(Math.Min(width, SystemParameters.WorkArea.Width), Math.Min(height, SystemParameters.WorkArea.Height * DetailMaxRatio));
        if (view == _python) _python.FocusEditor();
        UpdateTools();
    }

    void CloseTool()
    {
        if (ToolHost.Visibility != Visibility.Visible) return;
        ToolHost.Children.Clear();
        ToolHost.Visibility = Visibility.Collapsed;
        CalendarHost.Visibility = Visibility.Visible;
        if (!_isOpen) return;
        double height = _layer == Layer.Today ? RefreshTodayList() : Math.Min(SystemParameters.WorkArea.Height * DetailMaxRatio, 668);
        AnimateWindowTo(_layer == Layer.Today ? TodayW : DetailWidth, height);
        BeginAwaitReenter(height);
        FocusSelf();
        UpdateTools();
    }
}
