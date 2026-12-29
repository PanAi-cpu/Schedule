using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using TodayPanel.Models;

namespace TodayPanel.Services;

/// <summary>
/// tasks.json 单文件存储（schema v4，增加备忘录和周记）：
/// - 启动读一次，之后只走内存
/// - 修改后防抖写入；写前先把上一份好文件复制为 .bak，再原地覆盖 + Flush(true)
/// - 原文件损坏：改名为 tasks.corrupt-时间戳.json，先尝试从 .bak 恢复，失败才空列表启动
/// - v1 → v2：任务补 order 字段；首次写 v2 前额外保留 tasks.json.v1.bak
/// - 读到更高版本（未来）文件：只读保护，不覆盖原文件
/// </summary>
public sealed class TaskStore
{
    public const int SchemaVersion = 5;
    const int SaveDebounceMs = 400;
    const int DiaryDebounceMs = 900;
    const int MaxDiaryLength = 20000;
    const int MaxGoalLength = 1000;

    sealed class FileModel
    {
        public int Version { get; set; } = SchemaVersion;
        public List<TaskItem> Tasks { get; set; } = new();
        public Dictionary<string, List<MonthGoal>>? MonthGoals { get; set; }
        public Dictionary<string, string>? Diary { get; set; }
        public Dictionary<string, JsonElement>? Notes { get; set; }
    }

    sealed record ParsedFile(
        List<TaskItem> Tasks,
        Dictionary<string, List<MonthGoal>> Goals,
        Dictionary<string, string> Diary,
        Dictionary<string, string> Notes,
        int Version,
        int Dropped);

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static readonly Regex DateKeyRx = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);
    static readonly Regex MonthKeyRx = new(@"^\d{4}-\d{2}$", RegexOptions.Compiled);

    readonly string _dir;
    readonly string _path;
    readonly DispatcherTimer _saveTimer;
    List<TaskItem> _tasks = new();
    Dictionary<string, List<MonthGoal>> _goals = new();
    Dictionary<string, string> _diary = new();
    Dictionary<string, string> _notes = new();
    bool _dirty;
    bool _readOnly;
    bool _migrationBackupDone = true;
    int _loadedVersion = SchemaVersion;
    string? _saveError;

    /// <summary>启动时若发生损坏/恢复/忽略无效记录，这里给出提示文案；正常为 null</summary>
    public string? LoadNotice { get; private set; }

    /// <summary>最近一次写盘的错误提示；保存成功后清空</summary>
    public string? SaveError => _saveError;

    public bool IsReadOnly => _readOnly;

    /// <summary>任务数据变化（不含日记与月目标，它们由各自界面就地刷新）</summary>
    public event Action? Changed;

    public event Action? SaveStateChanged;

    public TaskStore(string dir)
    {
        _dir = dir;
        _path = Path.Combine(dir, "tasks.json");
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SaveDebounceMs) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    public string FilePath => _path;

    public IReadOnlyList<TaskItem> Tasks => _tasks;

    public List<TaskItem> ForDate(DateOnly day)
    {
        var key = day.ToString("yyyy-MM-dd");
        return _tasks.Where(t => t.Date == key)
            .OrderBy(t => t.Order ?? int.MaxValue)
            .ThenBy(t => t.MinuteOfDay)
            .ThenBy(t => t.CreatedAt)
            .ToList();
    }

    public int CountOn(DateOnly day) => _tasks.Count(t => t.Day == day);

    public int CountInMonth(int year, int month) => _tasks.Count(t => t.Day.Year == year && t.Day.Month == month);

    // ======================= 加载与迁移 =======================

    public void Load()
    {
        Directory.CreateDirectory(_dir);
        if (!File.Exists(_path))
        {
            _tasks = new();
            _goals = new();
            _diary = new();
            _migrationBackupDone = true;
            return;
        }

        try
        {
            var parsed = ReadFile(_path);
            if (parsed.Version > SchemaVersion)
            {
                _readOnly = true;
                _tasks = new();
                _goals = new();
                _diary = new();
                LoadNotice = "数据文件来自更新版本的程序，已进入只读保护（不会覆盖原文件）。请升级到新版本后再使用。";
                Diag.Log($"tasks.json version {parsed.Version} > {SchemaVersion}: read-only");
                return;
            }
            ApplyParsed(parsed);
            _migrationBackupDone = parsed.Version >= SchemaVersion;
            if (parsed.Dropped > 0) AppendNotice($"已忽略 {parsed.Dropped} 条无效的目标或笔记记录。");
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
                var parsed = ReadFile(bak);
                if (parsed.Version <= SchemaVersion)
                {
                    ApplyParsed(parsed);
                    _migrationBackupDone = parsed.Version >= SchemaVersion;
                    LoadNotice = "数据文件损坏，已从 .bak 备份恢复。";
                    if (parsed.Dropped > 0) AppendNotice($"已忽略 {parsed.Dropped} 条无效的目标或笔记记录。");
                    _dirty = true;
                    ScheduleSave();
                    return;
                }
            }
            catch
            {
                // .bak 也坏了
            }
        }

        _tasks = new();
        _goals = new();
        _diary = new();
        LoadNotice = "数据文件损坏，原文件已另存备份，已用空列表启动。";
    }

    void ApplyParsed(ParsedFile parsed)
    {
        _loadedVersion = parsed.Version;
        _tasks = parsed.Tasks;
        _goals = parsed.Goals;
        _diary = parsed.Diary;
        _notes = parsed.Notes;
        EnforceSingleDoing();
        NormalizeOrders(_tasks);
    }

    void AppendNotice(string extra)
    {
        LoadNotice = string.IsNullOrEmpty(LoadNotice) ? extra : LoadNotice + " " + extra;
    }

    static void NormalizeOrders(List<TaskItem> tasks)
    {
        foreach (var grp in tasks.GroupBy(t => t.Date))
        {
            var ordered = grp.OrderBy(t => t.Order ?? int.MaxValue)
                .ThenBy(t => t.MinuteOfDay)
                .ThenBy(t => t.CreatedAt)
                .ToList();
            for (int i = 0; i < ordered.Count; i++) ordered[i].Order = i;
        }
    }

    static ParsedFile ReadFile(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        var model = JsonSerializer.Deserialize<FileModel>(text, JsonOpts) ?? throw new InvalidDataException("empty file");
        int version = model.Version <= 0 ? 1 : model.Version;
        if (version > SchemaVersion)
            return new ParsedFile(new(), new(), new(), new(), version, 0);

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
            t.DurationMinutes = Math.Clamp(t.DurationMinutes, 1, 1440 - (h * 60 + m));
            t.Title ??= "";
            if (!Enum.IsDefined(t.State)) t.State = TaskState.Todo;
            if (!seen.Add(t.Id)) t.Id = Guid.NewGuid().ToString("N");
            clean.Add(t);
        }

        int dropped = 0;
        var goals = new Dictionary<string, List<MonthGoal>>();
        if (model.MonthGoals != null)
        {
            foreach (var (month, items) in model.MonthGoals)
            {
                bool validKey = !string.IsNullOrEmpty(month) && MonthKeyRx.IsMatch(month)
                    && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", out _);
                if (!validKey)
                {
                    dropped += items?.Count ?? 1;
                    continue;
                }
                if (items == null) continue;
                var cleanG = new List<MonthGoal>();
                var seenG = new HashSet<string>();
                foreach (var g in items)
                {
                    if (g == null) { dropped++; continue; }
                    g.Text = OneLine(g.Text ?? "", MaxGoalLength);
                    if (g.Text.Length == 0) { dropped++; continue; }
                    if (string.IsNullOrEmpty(g.Id)) g.Id = Guid.NewGuid().ToString("N");
                    if (!seenG.Add(g.Id)) g.Id = Guid.NewGuid().ToString("N");
                    if (g.CreatedAt == default) g.CreatedAt = DateTime.Now;
                    cleanG.Add(g);
                }
                if (cleanG.Count > 0) goals[month] = cleanG;
            }
        }

        var diary = new Dictionary<string, string>();
        if (model.Diary != null)
        {
            foreach (var (day, val) in model.Diary)
            {
                if (string.IsNullOrEmpty(day) || !DateKeyRx.IsMatch(day)
                    || !DateOnly.TryParseExact(day, "yyyy-MM-dd", out _))
                {
                    dropped++;
                    continue;
                }
                if (val == null) { dropped++; continue; }
                if (string.IsNullOrWhiteSpace(val)) continue;
                diary[day] = val.Length > MaxDiaryLength ? val[..MaxDiaryLength] : val;
            }
        }

        var notes = new Dictionary<string, string>();
        if (model.Notes != null)
        {
            foreach (var (key, value) in model.Notes)
            {
                var parts = key.Split('/');
                if (parts.Length != 2 || parts[0] is not ("memo" or "journal" or "weekMemo" or "breakfast" or "lunch" or "dinner")
                    || !DateOnly.TryParseExact(parts[1], "yyyy-MM-dd", out var date)
                    || ((parts[0] is "journal" or "weekMemo") && date.DayOfWeek != DayOfWeek.Monday)
                    || value.ValueKind != JsonValueKind.String)
                {
                    dropped++;
                    continue;
                }
                var note = value.GetString();
                if (!string.IsNullOrWhiteSpace(note)) notes[key] = note[..Math.Min(note.Length, MaxDiaryLength)];
            }
        }
        return new ParsedFile(clean, goals, diary, notes, version, dropped);
    }

    void EnforceSingleDoing()
    {
        var doing = _tasks.Where(t => t.State == TaskState.Doing).OrderByDescending(t => t.CreatedAt).ToList();
        for (int i = 1; i < doing.Count; i++) doing[i].State = TaskState.Todo;
    }

    // ======================= 任务修改操作（只在 UI 线程调用） =======================

    public TaskItem Add(DateOnly day, TimeSpan time, string title, int durationMinutes = 30)
    {
        var t = new TaskItem
        {
            Date = day.ToString("yyyy-MM-dd"),
            Time = $"{(int)time.TotalHours:00}:{time.Minutes:00}",
            DurationMinutes = Math.Clamp(durationMinutes, 1, 1440 - (int)time.TotalMinutes),
            Title = OneLine(title, 500),
            State = TaskState.Todo,
            CreatedAt = DateTime.Now,
        };
        // 新任务插到时间顺序上的位置（在同类时间之后），拖动改过的顺序仍保持不变
        var list = ForDate(day);
        int idx = list.FindIndex(x => x.MinuteOfDay > t.MinuteOfDay);
        if (idx < 0) idx = list.Count;
        list.Insert(idx, t);
        _tasks.Add(t);
        ApplyDayOrder(list);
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
        t.DurationMinutes = Math.Clamp(t.DurationMinutes, 1, 1440 - t.MinuteOfDay);
        t.Title = OneLine(title, 500);
        Touch();
    }

    public void UpdateRange(TaskItem task, int start, int end, string title, DateOnly? destination = null)
    {
        if (_readOnly) return;
        start = Math.Clamp(start, 0, 1439);
        end = Math.Clamp(end, start + 1, 1440);
        task.DurationMinutes = end - start;
        if (destination is DateOnly day && task.Day != day)
        {
            var previous = task.Day;
            var list = ForDate(day);
            int index = list.FindIndex(item => item.MinuteOfDay > start);
            list.Insert(index < 0 ? list.Count : index, task);
            task.Date = day.ToString("yyyy-MM-dd");
            ApplyDayOrder(ForDate(previous));
            ApplyDayOrder(list);
        }
        Update(task, TimeSpan.FromMinutes(start), title);
    }

    public void Remove(TaskItem t)
    {
        if (!_tasks.Remove(t)) return;
        ApplyDayOrder(ForDate(t.Day));
        Touch();
    }

    /// <summary>把某天任务按给定 id 顺序重排（未列出的任务保持原有相对顺序排在最后）</summary>
    public void ApplyOrder(DateOnly day, IReadOnlyList<string> orderedIds)
    {
        var key = day.ToString("yyyy-MM-dd");
        var dayTasks = _tasks.Where(t => t.Date == key).ToList();
        if (dayTasks.Count == 0) return;
        var remaining = dayTasks.ToDictionary(t => t.Id);
        var result = new List<TaskItem>(dayTasks.Count);
        foreach (var id in orderedIds)
        {
            if (remaining.Remove(id, out var t)) result.Add(t);
        }
        foreach (var t in ForDate(day))
            if (remaining.ContainsKey(t.Id)) result.Add(t);
        ApplyDayOrder(result);
        Touch();
    }

    /// <summary>撤销删除：把任务放回原来的顺序位置</summary>
    public void Restore(TaskItem t, int index)
    {
        if (_tasks.Contains(t)) return;
        _tasks.Add(t);
        var list = ForDate(t.Day).Where(x => !ReferenceEquals(x, t)).ToList();
        index = Math.Clamp(index, 0, list.Count);
        list.Insert(index, t);
        ApplyDayOrder(list);
        Touch();
    }

    void ApplyDayOrder(List<TaskItem> ordered)
    {
        for (int i = 0; i < ordered.Count; i++) ordered[i].Order = i;
    }

    static string OneLine(string text, int maxLen)
    {
        var s = Regex.Replace(text ?? "", @"[\r\n\t]+", " ").Trim();
        return s.Length > maxLen ? s[..maxLen] : s;
    }

    // ======================= 月目标 =======================

    public List<MonthGoal> GoalsForMonth(DateOnly month)
    {
        var key = month.ToString("yyyy-MM");
        return _goals.TryGetValue(key, out var list) ? list : new List<MonthGoal>();
    }

    public MonthGoal AddGoal(DateOnly month, string text)
    {
        var g = new MonthGoal { Text = OneLine(text, MaxGoalLength), CreatedAt = DateTime.Now };
        var key = month.ToString("yyyy-MM");
        if (!_goals.TryGetValue(key, out var list)) _goals[key] = list = new List<MonthGoal>();
        list.Add(g);
        MarkDirty(notify: false);
        return g;
    }

    public void ToggleGoal(MonthGoal g)
    {
        g.Done = !g.Done;
        MarkDirty(notify: false);
    }

    public void UpdateGoal(MonthGoal g, string text)
    {
        var tx = OneLine(text, MaxGoalLength);
        if (tx.Length == 0 || tx == g.Text) return;
        g.Text = tx;
        MarkDirty(notify: false);
    }

    public void RemoveGoal(DateOnly month, MonthGoal g)
    {
        var key = month.ToString("yyyy-MM");
        if (!_goals.TryGetValue(key, out var list)) return;
        if (!list.Remove(g)) return;
        if (list.Count == 0) _goals.Remove(key);
        MarkDirty(notify: false);
    }

    // ======================= 日记 =======================

    static string NoteKey(DateOnly date, bool week, bool memo)
    {
        string prefix = week ? (memo ? "weekMemo" : "journal") : "memo";
        return $"{prefix}/{date:yyyy-MM-dd}";
    }

    public string GetNote(DateOnly date, bool week, bool memo) =>
        !week && !memo ? DiaryFor(date) : _notes.GetValueOrDefault(NoteKey(date, week, memo), "");

    public void SetNote(DateOnly date, bool week, bool memo, string text)
    {
        if (_readOnly) return;
        if (!week && !memo) { SetDiary(date, text); return; }
        SetNoteValue(NoteKey(date, week, memo), text);
    }

    static readonly string[] MealKeys = ["breakfast", "lunch", "dinner"];

    public string GetMeal(DateOnly date, int index) =>
        _notes.GetValueOrDefault($"{MealKeys[index]}/{date:yyyy-MM-dd}", "");

    public void SetMeal(DateOnly date, int index, string text) =>
        SetNoteValue($"{MealKeys[index]}/{date:yyyy-MM-dd}", text);

    void SetNoteValue(string key, string text)
    {
        if (_readOnly) return;
        if (string.IsNullOrWhiteSpace(text)) _notes.Remove(key);
        else _notes[key] = text[..Math.Min(text.Length, MaxDiaryLength)];
        MarkDirty(notify: false, delay: DiaryDebounceMs);
    }

    public string DiaryFor(DateOnly day)
    {
        var key = day.ToString("yyyy-MM-dd");
        return _diary.TryGetValue(key, out var s) ? s : "";
    }

    public void SetDiary(DateOnly day, string text)
    {
        var key = day.ToString("yyyy-MM-dd");
        text ??= "";
        if (text.Length > MaxDiaryLength) text = text[..MaxDiaryLength];
        var existing = _diary.TryGetValue(key, out var cur) ? cur : "";
        if (text == existing) return;
        if (string.IsNullOrWhiteSpace(text)) _diary.Remove(key);
        else _diary[key] = text;
        // 日记打字较频繁：用更长的防抖，且不触发任务列表重建
        MarkDirty(notify: false, delay: DiaryDebounceMs);
    }

    // ======================= 保存 =======================

    void Touch() => MarkDirty(notify: true);

    void MarkDirty(bool notify, int delay = SaveDebounceMs)
    {
        _dirty = true;
        if (notify) Changed?.Invoke();
        ScheduleSave(delay);
    }

    void ScheduleSave(int delayMs = SaveDebounceMs)
    {
        if (_readOnly) return;
        _saveTimer.Stop();
        _saveTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _saveTimer.Start();
    }

    /// <summary>收起面板 / 退出前同步落盘</summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (_dirty && !_readOnly) SaveNow();
    }

    void SetSaveError(string message)
    {
        if (_saveError == message) return;
        _saveError = message;
        SaveStateChanged?.Invoke();
    }

    void SaveNow()
    {
        if (_readOnly)
        {
            _dirty = false;
            return;
        }
        try
        {
            Directory.CreateDirectory(_dir);
            var model = new FileModel
            {
                Version = SchemaVersion,
                Tasks = _tasks,
                MonthGoals = _goals.Count > 0 ? _goals : null,
                Diary = _diary.Count > 0 ? _diary : null,
                Notes = _notes.Count == 0 ? null : _notes.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value)),
            };
            var json = JsonSerializer.Serialize(model, JsonOpts);
            var bytes = Encoding.UTF8.GetBytes(json);

            // 升级前按源版本保留原文件，避免下一次保存覆盖迁移前的 .bak。
            if (!_migrationBackupDone && File.Exists(_path))
            {
                try
                {
                    var originalBackup = _path + $".v{_loadedVersion}.bak";
                    if (!File.Exists(originalBackup)) File.Copy(_path, originalBackup);
                }
                catch (Exception ex)
                {
                    Diag.Log("migration backup failed: " + ex.Message);
                    throw;
                }
                _migrationBackupDone = true;
            }

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    // 1) 先把上一份好文件留作 .bak（写一半崩溃时由 Load 从 .bak 恢复）；备份失败不阻断主保存
                    if (File.Exists(_path))
                    {
                        try { File.Copy(_path, _path + ".bak", overwrite: true); }
                        catch (Exception ex) { Diag.Log("bak copy failed: " + ex.Message); }
                    }

                    // 2) 原地覆盖 tasks.json 并 Flush(true)。
                    //    不用 File.Replace：在启用 EFS 加密的目录（部分机器的 AppData）上
                    //    ReplaceFile 会稳定报 ERROR_UNABLE_TO_REMOVE_REPLACED。
                    using (var fs = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(flushToDisk: true);
                    }

                    _dirty = false;
                    if (_saveError != null)
                    {
                        _saveError = null;
                        SaveStateChanged?.Invoke();
                    }
                    return;
                }
                catch (Exception ex)
                {
                    Diag.Log($"save attempt {attempt} failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}");
                    Thread.Sleep(40 * (attempt + 1));
                }
            }
            _dirty = true;
            SetSaveError("自动保存失败，数据暂存在内存中，稍后会自动重试。");
            ScheduleSave(3000);
        }
        catch (Exception ex)
        {
            Diag.Log("save failed: " + ex.Message);
            _dirty = true;
            SetSaveError("自动保存失败，数据暂存在内存中，稍后会自动重试。");
            ScheduleSave(3000);
        }
    }
}
