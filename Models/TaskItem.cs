using System.Text.Json.Serialization;

namespace TodayPanel.Models;

public enum TaskState
{
    Todo = 0,
    Doing = 1,
    Done = 2,
}

public sealed class TaskItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>yyyy-MM-dd，任务永远属于创建那一天</summary>
    public string Date { get; set; } = "";

    /// <summary>HH:mm</summary>
    public string Time { get; set; } = "09:00";

    public int DurationMinutes { get; set; } = 30;

    [JsonIgnore]
    public int EndMinute => Math.Min(1440, MinuteOfDay + DurationMinutes);

    public string Title { get; set; } = "";

    public TaskState State { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>同一天内的手动顺序（0 起）；v1 旧数据缺失时会按时间补齐</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Order { get; set; }

    [JsonIgnore]
    public DateOnly Day => DateOnly.TryParseExact(Date, "yyyy-MM-dd", out var d) ? d : DateOnly.MinValue;

    [JsonIgnore]
    public int MinuteOfDay
    {
        get
        {
            var parts = Time.Split(':');
            if (parts.Length == 2 && int.TryParse(parts[0], out var h) && int.TryParse(parts[1], out var m))
                return Math.Clamp(h, 0, 23) * 60 + Math.Clamp(m, 0, 59);
            return 0;
        }
    }
}
