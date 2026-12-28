using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace TodayPanel.Services;

/// <summary>读取系统深浅色与强调色，写入应用级 DynamicResource 画刷。</summary>
public static class SystemTheme
{
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static void Init() => Apply();

    public static void Refresh()
    {
        Apply();
        Changed?.Invoke();
    }

    static void Apply()
    {
        bool dark = false;
        Color accent = Color.FromRgb(0x2F, 0x6F, 0xEB);
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (k?.GetValue("AppsUseLightTheme") is int v) dark = v == 0;
        }
        catch
        {
            // 读不到就按浅色
        }
        // 测试/验收用：不改系统设置，强制指定深浅色（TODAYPANEL_FORCE_LIGHT=1 浅色 / 0 深色）
        var force = Environment.GetEnvironmentVariable("TODAYPANEL_FORCE_LIGHT");
        if (force == "1") dark = false;
        else if (force == "0") dark = true;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int a)
            {
                // DWM AccentColor 为 0xAABBGGRR
                var c = Color.FromRgb((byte)(a & 0xFF), (byte)((a >> 8) & 0xFF), (byte)((a >> 16) & 0xFF));
                if (c.R != 0 || c.G != 0 || c.B != 0) accent = c;
            }
        }
        catch
        {
            // 用默认强调色
        }

        IsDark = dark;
        BuildResources(dark, AdjustAccent(accent, dark));
    }

    static void BuildResources(bool dark, Color accent)
    {
        var res = Application.Current.Resources;
        var onAccent = Lum(accent) > 0.58 ? Color.FromRgb(0x14, 0x14, 0x18) : Colors.White;

        if (!dark)
        {
            var text = C(0x1C, 0x1C, 0x1E);
            Put(res, "Brush.Surface", A(0xF2, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.Paper", C(0xFF, 0xFF, 0xFF));
            Put(res, "Brush.GridLine", C(0xCE, 0xD4, 0xDD));
            Put(res, "Brush.Hour", C(0x44, 0x50, 0x62));
            Put(res, "Brush.Text", text);
            Put(res, "Brush.TextSecondary", C(0x6B, 0x6B, 0x73));
            Put(res, "Brush.TextTertiary", C(0x9C, 0x9C, 0xA4));
            Put(res, "Brush.Done", C(0xA6, 0xA6, 0xAD));
            Put(res, "Brush.Accent", accent);
            Put(res, "Brush.OnAccent", onAccent);
            Put(res, "Brush.AccentSoft", WithA(accent, 0x22));
            Put(res, "Brush.Divider", A(0x14, 0, 0, 0));
            Put(res, "Brush.DividerFaint", A(0x0A, 0, 0, 0));
            Put(res, "Brush.Hover", A(0x0B, 0, 0, 0));
            Put(res, "Brush.Selected", WithA(accent, 0x1F));
            Put(res, "Brush.SegmentBg", A(0x0D, 0, 0, 0));
            Put(res, "Brush.TabActiveBg", C(0xFF, 0xFF, 0xFF));
            Put(res, "Brush.Cell", A(0x07, 0, 0, 0));
            Put(res, "Brush.TodayTint", WithA(accent, 0x10));
            Put(res, "Brush.NoticeBg", C(0xFF, 0xF1, 0xCF));
            Put(res, "Brush.NoticeText", C(0x7A, 0x4A, 0x00));
            Put(res, "Brush.Heat1", WithA(accent, 0x22));
            Put(res, "Brush.Heat2", WithA(accent, 0x42));
            Put(res, "Brush.Heat3", WithA(accent, 0x6A));
            Put(res, "Brush.BarTodoBg", WithA(accent, 0x26));
            Put(res, "Brush.BarDoneBg", A(0x12, 0, 0, 0));
            Put(res, "Brush.ScrollThumb", A(0x38, 0, 0, 0));
        }
        else
        {
            Put(res, "Brush.Surface", A(0xF2, 0x1E, 0x1F, 0x23));
            Put(res, "Brush.Paper", C(0x27, 0x29, 0x30));
            Put(res, "Brush.GridLine", C(0x4A, 0x4E, 0x58));
            Put(res, "Brush.Hour", C(0xC4, 0xCC, 0xDB));
            Put(res, "Brush.Text", C(0xF1, 0xF1, 0xF4));
            Put(res, "Brush.TextSecondary", C(0xA6, 0xA6, 0xB0));
            Put(res, "Brush.TextTertiary", C(0x75, 0x75, 0x7F));
            Put(res, "Brush.Done", C(0x6F, 0x6F, 0x79));
            Put(res, "Brush.Accent", accent);
            Put(res, "Brush.OnAccent", onAccent);
            Put(res, "Brush.AccentSoft", WithA(accent, 0x30));
            Put(res, "Brush.Divider", A(0x1A, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.DividerFaint", A(0x0D, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.Hover", A(0x12, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.Selected", WithA(accent, 0x33));
            Put(res, "Brush.SegmentBg", A(0x14, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.TabActiveBg", C(0x3C, 0x3D, 0x44));
            Put(res, "Brush.Cell", A(0x0A, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.TodayTint", WithA(accent, 0x18));
            Put(res, "Brush.NoticeBg", C(0x3B, 0x2F, 0x14));
            Put(res, "Brush.NoticeText", C(0xF2, 0xC8, 0x79));
            Put(res, "Brush.Heat1", WithA(accent, 0x33));
            Put(res, "Brush.Heat2", WithA(accent, 0x59));
            Put(res, "Brush.Heat3", WithA(accent, 0x85));
            Put(res, "Brush.BarTodoBg", WithA(accent, 0x3C));
            Put(res, "Brush.BarDoneBg", A(0x14, 0xFF, 0xFF, 0xFF));
            Put(res, "Brush.ScrollThumb", A(0x42, 0xFF, 0xFF, 0xFF));
        }
    }

    static void Put(ResourceDictionary res, string key, Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        res[key] = b;
    }

    static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    static Color A(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
    static Color WithA(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

    static double Lum(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    static Color AdjustAccent(Color c, bool dark)
    {
        double lum = Lum(c);
        if (dark && lum < 0.55) return Mix(c, Colors.White, (0.55 - lum) / 0.55 * 0.55 + 0.12);
        if (!dark && lum > 0.62) return Mix(c, Colors.Black, (lum - 0.62) / 0.38 * 0.45);
        return c;
    }

    static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }
}
