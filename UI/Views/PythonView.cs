using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TodayPanel.Services;

namespace TodayPanel.UI.Views;

internal sealed class PythonView : DockPanel
{
    readonly TextBox _editor = Box(false), _output = Box(true);
    readonly Button _run, _detach, _back, _pin;
    readonly Action _leave, _dock;
    Window? _window;
    CancellationTokenSource? _cancel;

    static TextBox Box(bool readOnly) => new TextBox
    {
        AcceptsReturn = true, AcceptsTab = !readOnly, IsReadOnly = readOnly,
        FontFamily = new FontFamily("Consolas"), FontSize = 15, Padding = new Thickness(12),
        BorderThickness = new Thickness(0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto
    }.SR(Control.BackgroundProperty, readOnly ? "Brush.Surface" : "Brush.CodePaper").SR(Control.ForegroundProperty, "Brush.Text").SR(TextBox.CaretBrushProperty, "Brush.Accent");

    public PythonView(Action leave, Action dock)
    {
        _leave = leave;
        _dock = dock;
        Margin = new Thickness(16);
        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 12) };
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        bar.Children.Add(new TextBlock { Text = "Python", FontSize = 19, VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 16, 0) }.SR(TextBlock.ForegroundProperty, "Brush.Text"));
        bar.Children.Add(_run = DayView.Button("运行", Run, true));
        bar.Children.Add(_detach = DayView.Button("独立窗口", Detach));
        bar.Children.Add(_back = DayView.Button("返回", leave));
        bar.Children.Add(_pin = DayView.Button("固定", TogglePin));
        DockPanel.SetDock(_run, Dock.Right);
        DockPanel.SetDock(_detach, Dock.Right);
        DockPanel.SetDock(_back, Dock.Right);
        DockPanel.SetDock(_pin, Dock.Right);
        _pin.Visibility = Visibility.Collapsed;
        var hint = new TextBlock { Text = "本机 Python 3  ·  以你的账户权限执行，仅运行可信代码。", FontSize = 12,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0) }.SR(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        SetDock(hint, Dock.Bottom);
        Children.Add(hint);
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(_editor);
        var outputHeader = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 8, 0, 0),
            Child = new TextBlock { Text = "输出", FontSize = 12, FontWeight = FontWeights.SemiBold }
                .SR(TextBlock.ForegroundProperty, "Brush.TextSecondary")
        }.SR(Border.BorderBrushProperty, "Brush.ToolLine");
        Grid.SetRow(outputHeader, 1);
        grid.Children.Add(outputHeader);
        _output.Padding = new Thickness(10, 6, 10, 6);
        _output.Text = "使用 print() 输出结果，不支持交互输入。";
        _output.SR(Control.ForegroundProperty, "Brush.ToolInk");
        Grid.SetRow(_output, 2);
        grid.Children.Add(_output);
        Children.Add(grid);
    }

    public void FocusEditor() => _editor.Focus();

    async void Run()
    {
        if (_cancel != null) { _cancel.Cancel(); return; }
        if (string.IsNullOrWhiteSpace(_editor.Text)) { FocusEditor(); return; }
        using var cancel = _cancel = new CancellationTokenSource();
        string code = _editor.Text;
        _run.Content = "停止";
        _output.Text = "正在运行…";
        try { _output.Text = await Task.Run(() => PythonRunner.Run(code, cancel.Token)); }
        catch (Exception e) { _output.Text = "无法运行 · " + e.Message; }
        finally { _cancel = null; _run.Content = "运行"; }
    }

    void TogglePin()
    {
        if (_window == null) return;
        _window.Topmost = !_window.Topmost;
        _pin.Content = _window.Topmost ? "已固定" : "固定";
    }

    public bool ActivateDetached()
    {
        if (_window == null) return false;
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        return true;
    }

    void Detach()
    {
        if (_window != null) { _window.Close(); _dock(); return; }
        _leave();
        _detach.Content = "收回面板";
        _back.Visibility = Visibility.Collapsed;
        _pin.Content = "固定";
        _pin.Visibility = Visibility.Visible;
        _window = new Window { Title = "Python · 今日日程", Width = 700, Height = 500, MinWidth = 420, MinHeight = 300,
            Content = this, WindowStartupLocation = WindowStartupLocation.CenterScreen }.SR(Control.BackgroundProperty, "Brush.Surface");
        _window.Closed += (_, _) =>
        {
            _window.Content = null;
            _window = null;
            _detach.Content = "独立窗口";
            _back.Visibility = Visibility.Visible;
            _pin.Visibility = Visibility.Collapsed;
        };
        _window.Show();
        FocusEditor();
    }

    public void Shutdown() { _cancel?.Cancel(); _window?.Close(); }
}
