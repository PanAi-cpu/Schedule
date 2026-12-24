using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using TodayPanel.Models;

namespace TodayPanel.Services;

/// <summary>
/// tasks.json 单文件存储：
/// - 启动读一次，之后只走内存
/// - 修改后 400ms 防抖写入；写临时文件 → Flush(true) → File.Replace（自动留下上一版 .bak）
/// - 原文件损坏：改名为 tasks.corrupt-时间戳.json，先尝试从 .bak 恢复，失败才空列表启动
/// </summary>
public sealed class TaskStore
{
    const int SchemaVersion = 1;

    sealed class FileModel
    {
        public int Version { get; set; } = SchemaVersion;
        public List<TaskItem> Tasks { get; set; } = new();
    }

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    readonly string _dir;
    readonly string _path;
    readonly DispatcherTimer _saveTimer;
    List<TaskItem> _tasks = new();
    bool _dirty;

    /// <summary>启动时若发生损坏/恢复，这里给出提示文案；正常为 null</summary>
    public string? LoadNotice { get; private set; }

    public event Action? Changed;

    public TaskStore(string dir)
    {
        _dir = dir;
        _path = Path.Combine(dir, "tasks.json");
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    public string FilePath => _path;

    public IReadOnlyList<TaskItem> Tasks => _tasks;

    public List<TaskItem> ForDate(DateOnly day)
    {
        var key = day.ToString("yyyy-MM-dd");
        return _tasks.Where(t => t.Date == key).OrderBy(t => t.MinuteOfDay).ThenBy(t => t.CreatedAt).ToList();
    }

    public int CountOn(DateOnly day) => _tasks.Count(t => t.Day == day);

    public int CountInMonth(int year, int month) => _tasks.Count(t => t.Day.Year == year && t.Day.Month == month);

    public void Load()
    {
        Directory.CreateDirectory(_dir);
        if (!File.Exists(_path))
        {
            _tasks = new();
            return;
        }

        try
        {
            _tasks = ReadFile(_path);
            EnforceSingleDoing();
            return;
        }
        catch (Exception ex)
        {
            Diag.Log("tasks.json load failed: " + ex.Message);
            try
            {
                var blame = Path.Combine(_dir, $"tasks.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
                File.Move(_path, blame, true);
            }
            catch
            {
                // 连改名都失败也不阻塞启动
            }
        }

        var bak = _path + ".bak";
        if (File.Exists(bak))
        {
            try
            {
                _tasks = ReadFile(bak);
                EnforceSingleDoing();
                LoadNotice = "数据文件损坏，已从 .bak 备份恢复。";
                _dirty = true;
                ScheduleSave();
                return;
            }
            catch
            {
                // .bak 也坏了
            }
        }

        _tasks = new();
        LoadNotice = "数据文件损坏，原文件已另存备份，已用空列表启动。";
    }

    static List<TaskItem> ReadFile(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        var model = JsonSerializer.Deserialize<FileModel>(text, JsonOpts) ?? throw new InvalidDataException("empty file");
        var list = model.Tasks ?? throw new InvalidDataException("no tasks array");
        var seen = new HashSet<string>();
        var clean = new List<TaskItem>(list.Count);
        foreach (var t in list)
        {
            if (t == null) throw new InvalidDataException("null task");
            if (string.IsNullOrEmpty(t.Id)) t.Id = Guid.NewGuid().ToString("N");
            if (!Regex.IsMatch(t.Date ?? "", @"^\d{4}-\d{2}-\d{2}$") || !DateOnly.TryParseExact(t.Date, "yyyy-MM-dd", out _))
                throw new InvalidDataException("bad date");
            if (!Regex.IsMatch(t.Time ?? "", @"^\d{1,2}:\d{2}$"))
                throw new InvalidDataException("bad time");
            var parts = (t.Time ?? "").Split(':');
            int h = int.Parse(parts[0]), m = int.Parse(parts[1]);
            if (h > 23 || m > 59) throw new InvalidDataException("bad time value");
            t.Time = $"{h:00}:{m:00}";
            t.Title ??= "";
            if (!Enum.IsDefined(t.State)) t.State = TaskState.Todo;
            if (!seen.Add(t.Id)) t.Id = Guid.NewGuid().ToString("N");
            clean.Add(t);
        }
        return clean;
    }

    void EnforceSingleDoing()
    {
        var doing = _tasks.Where(t => t.State == TaskState.Doing).OrderByDescending(t => t.CreatedAt).ToList();
        for (int i = 1; i < doing.Count; i++) doing[i].State = TaskState.Todo;
    }

    // ---------- 修改操作（只在 UI 线程调用） ----------

    public TaskItem Add(DateOnly day, TimeSpan time, string title)
    {
        var t = new TaskItem
        {
            Date = day.ToString("yyyy-MM-dd"),
            Time = $"{(int)time.TotalHours:00}:{time.Minutes:00}",
            Title = title.Trim(),
            State = TaskState.Todo,
            CreatedAt = DateTime.Now,
        };
        _tasks.Add(t);
        Touch();
        return t;
    }

    /// <summary>未开始 → 进行中 → 已完成 → 未开始；同一时刻仅一个“进行中”</summary>
    public void CycleState(TaskItem t)
    {
        switch (t.State)
        {
            case TaskState.Todo:
                foreach (var o in _tasks)
                    if (o.State == TaskState.Doing && !ReferenceEquals(o, t)) o.State = TaskState.Todo;
                t.State = TaskState.Doing;
                break;
            case TaskState.Doing:
                t.State = TaskState.Done;
                break;
            default:
                t.State = TaskState.Todo;
                break;
        }
        Touch();
    }

    public void Update(TaskItem t, TimeSpan time, string title)
    {
        t.Time = $"{(int)time.TotalHours:00}:{time.Minutes:00}";
        t.Title = title.Trim();
        Touch();
    }

    public void Remove(TaskItem t)
    {
        if (_tasks.Remove(t)) Touch();
    }

    void Touch()
    {
        _dirty = true;
        Changed?.Invoke();
        ScheduleSave();
    }

    void ScheduleSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>退出前同步落盘</summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (_dirty) SaveNow();
    }

    void SaveNow()
    {
        try
        {
            Directory.CreateDirectory(_dir);
            var json = JsonSerializer.Serialize(new FileModel { Version = SchemaVersion, Tasks = _tasks }, JsonOpts);
            var bytes = Encoding.UTF8.GetBytes(json);

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    // 1) 先把上一份好文件留作 .bak（写一半崩溃时由 Load 从 .bak 恢复）
                    if (File.Exists(_path))
                        File.Copy(_path, _path + ".bak", overwrite: true);

                    // 2) 原地覆盖 tasks.json 并 Flush(true)。
                    //    不用 File.Replace：在启用 EFS 加密的目录（部分机器的 AppData）上
                    //    ReplaceFile 会稳定报 ERROR_UNABLE_TO_REMOVE_REPLACED。
                    using (var fs = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(flushToDisk: true);
                    }

                    _dirty = false;
                    return;
                }
                catch (Exception ex)
                {
                    Diag.Log($"save attempt {attempt} failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
                    Thread.Sleep(40 * (attempt + 1));
                }
            }
            _dirty = true;
        }
        catch (Exception ex)
        {
            Diag.Log("save failed: " + ex.Message);
            _dirty = true;
        }
    }
}
