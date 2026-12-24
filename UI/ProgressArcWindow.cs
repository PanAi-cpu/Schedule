using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TodayPanel.Native;

namespace TodayPanel.UI;

/// <summary>
/// 热区计时的 1px 进度弧：独立轻量层（点击穿透、不激活、不占焦点），只在计时期间可见。
/// 弧以屏幕左上角为圆心，在右下象限内从 0° 扫到 90°。
/// </summary>
public sealed class ProgressArcWindow : Window
{
    readonly ArcVisual _visual = new();
    bool _stylesApplied;

    public ProgressArcWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        Left = 0;
        Top = 0;
        SizeToContent = SizeToContent.Manual;
        Content = _visual;
        SourceInitialized += (_, _) => ApplyStyles(new WindowInteropHelper(this).Handle);
    }

    public void Configure(double radiusDip, double thickness)
    {
        _visual.Radius = radiusDip;
        _visual.Thickness = thickness;
        double size = Math.Ceiling(radiusDip + 8);
        Width = size;
        Height = size;
        _visual.Width = size;
        _visual.Height = size;
        _visual.InvalidateVisual();
    }

    /// <summary>启动时预热 HWND 并设置扩展样式，避免首次计时才创建窗口。</summary>
    public void EnsureReady()
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        ApplyStyles(hwnd);
    }

    void ApplyStyles(IntPtr hwnd)
    {
        if (_stylesApplied || hwnd == IntPtr.Zero) return;
        _stylesApplied = true;
        long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (IntPtr)ex);
    }

    public void ShowArc()
    {
        _visual.Progress = 0;
        if (!IsVisible) Show();
    }

    public void HideArc()
    {
        if (IsVisible) Hide();
    }

    public void SetProgress(double p)
    {
        _visual.Progress = Math.Clamp(p, 0, 1);
        _visual.InvalidateVisual();
    }
}

sealed class ArcVisual : FrameworkElement
{
    public double Radius = 16;
    public double Thickness = 1.6;
    public double Progress;

    protected override void OnRender(DrawingContext dc)
    {
        if (Progress <= 0.0005) return;
        var brush = TryFindResource("Brush.Accent") as Brush ?? Brushes.DodgerBlue;
        var pen = new Pen(brush, Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        double sweepDeg = 90.0 * Progress;
        double rad = sweepDeg * Math.PI / 180.0;
        var start = new Point(Radius, 0);
        var end = new Point(Radius * Math.Cos(rad), Radius * Math.Sin(rad));
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(Radius, Radius), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
