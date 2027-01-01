using System.IO;
using System.Text.Json;

namespace TodayPanel.Services;

/// <summary>可调参数（%LOCALAPPDATA%\TodayPanel\settings.json），首次运行写入默认值。</summary>
public sealed class AppSettings
{
    /// <summary>热区停留触发时长（毫秒）</summary>
    public int DwellMs { get; set; } = 2000;

    /// <summary>不可见判定区边长（DIP）</summary>
    public double HotZoneSizePx { get; set; } = 30;
    public int HotZoneDefaultVersion { get; set; }
    public bool CompactHotZoneDefault { get; set; }

    /// <summary>进度弧半径（DIP）</summary>
    public double ArcRadiusPx { get; set; } = 16;

    /// <summary>停留期间位移超过该值（DIP）重置计时</summary>
    public double MoveResetPx { get; set; } = 30;

    /// <summary>收起后的防抖冷却（毫秒）</summary>
    public int CooldownMs { get; set; } = 500;

    /// <summary>鼠标移出面板后延时收起（毫秒）</summary>
    public int CollapseDelayMs { get; set; } = 300;

    /// <summary>今日层宽度（DIP，280–320）</summary>
    public int PanelWidthPx { get; set; } = 300;

    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public int FocusDisplay { get; set; }
    public Dictionary<string, FocusDay> FocusHistory { get; set; } = new();
    public sealed record FocusDay(int Count, int Minutes);

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppSettings Load(string path)
    {
        AppSettings s = new();
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOpts);
                if (loaded != null) s = loaded;
                // 已写入的旧默认值随版本调整，保留用户自定义尺寸。
                if (s.HotZoneDefaultVersion == 0 &&
                    (s.HotZoneSizePx == 32 || (!s.CompactHotZoneDefault && s.HotZoneSizePx == 40)))
                    s.HotZoneSizePx = 30;
            }
            else
            {
                s.HotZoneDefaultVersion = 1;
                s.CompactHotZoneDefault = true;
                s.Save(path);
            }
        }
        catch
        {
            // 配置文件损坏时用默认值
        }
        s.CompactHotZoneDefault = true;
        s.HotZoneDefaultVersion = 1;
        s.Normalize();
        return s;
    }

    void Normalize()
    {
        FocusMinutes = Math.Clamp(FocusMinutes, 1, 180);
        BreakMinutes = Math.Clamp(BreakMinutes, 1, 60);
        FocusDisplay = Math.Clamp(FocusDisplay, 0, 2);
        FocusHistory ??= new();
        DwellMs = Math.Clamp(DwellMs, 500, 5000);
        HotZoneSizePx = Math.Clamp(HotZoneSizePx, 10, 200);
        ArcRadiusPx = Math.Clamp(ArcRadiusPx, 8, 48);
        MoveResetPx = Math.Clamp(MoveResetPx, 10, 300);
        CooldownMs = Math.Clamp(CooldownMs, 0, 3000);
        CollapseDelayMs = Math.Clamp(CollapseDelayMs, 100, 2000);
        PanelWidthPx = Math.Clamp(PanelWidthPx, 280, 320);
    }

    public bool Save(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOpts));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
