namespace TodayPanel.Models;

/// <summary>月视图下方的“本月目标”条目，按月份（yyyy-MM）分组保存。</summary>
public sealed class MonthGoal
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text { get; set; } = "";

    public bool Done { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
