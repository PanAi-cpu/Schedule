using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace TodayPanel.UI;

internal static class Ui
{
    public static readonly string[] Weekdays = { "周一", "周二", "周三", "周四", "周五", "周六", "周日" };

    public static DateOnly StartOfWeek(DateOnly d)
    {
        int diff = ((int)d.DayOfWeek + 6) % 7; // 周一为一周之首
        return d.AddDays(-diff);
    }

    public static string WeekdayName(DateOnly d) => Weekdays[((int)d.DayOfWeek + 6) % 7];

    public static T SR<T>(this T el, DependencyProperty prop, string key) where T : FrameworkElement
    {
        el.SetResourceReference(prop, key);
        return el;
    }

    public static Brush? FindBrush(FrameworkElement el, string key) => el.TryFindResource(key) as Brush;
}

/// <summary>快捷输入 / 行内编辑解析："14:00 标题"、全角冒号、"9:30 标题"；无时间前缀则用默认整点。</summary>
public static class QuickParser
{
    static readonly Regex TimePrefix = new(@"^\s*(\d{1,2})\s*[:：]\s*(\d{2})\s*(.*)$", RegexOptions.Compiled);

    public static bool TryParse(string? input, TimeSpan defaultTime, out TimeSpan time, out string title)
    {
        time = defaultTime;
        title = "";
        if (string.IsNullOrWhiteSpace(input)) return false;

        var s = input.Trim();
        var m = TimePrefix.Match(s);
        if (m.Success)
        {
            int h = int.Parse(m.Groups[1].Value);
            int min = int.Parse(m.Groups[2].Value);
            if (h > 23 || min > 59) return false;
            var rest = m.Groups[3].Value.Trim();
            if (rest.Length == 0) return false;
            time = new TimeSpan(h, min, 0);
            title = rest;
            return true;
        }

        title = s;
        return title.Length > 0;
    }
}
