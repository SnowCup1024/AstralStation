using AstralStation.Storage;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AstralStation.Launch;

public sealed class LaunchStore : ILaunchState
{
    IReadOnlyList<LaunchTask> ILaunchState.Tasks => Tasks;

    public bool HistorySaved => PendingHistory.IsCompletedSuccessfully && HistoryError is null;

    public bool TrySaveHandoff(Scheduler scheduler)
    {
        if (Error is not null || !HistorySaved) return false;
        JsonFile.Write(Paths.Handoff, scheduler.Capture(), backup: false);
        return true;
    }

    public void RestoreHandoff(Scheduler scheduler)
    {
        if (Error is not null || !File.Exists(Paths.Handoff)) return;
        try
        {
            scheduler.Restore(JsonFile.Read<Scheduler.Transfer>(Paths.Handoff));
            File.Delete(Paths.Handoff);
        }
        catch (Exception ex) { Fail("无法恢复版本交接，已停止调度：" + ex.Message); }
    }

    private static JsonSerializerOptions Json => JsonFile.Options;
    internal DataPaths Paths { get; }
    public string Root { get; }
    public List<LaunchTask> Tasks { get; private set; } = [];
    public LaunchSettings Settings { get; private set; } = new();
    public List<Activity> Activities { get; } = [];
    private Dictionary<string, string> state = [];
    public string? Error { get; private set; }
    private int revision;
    private volatile string? historyError;
    public int Revision => Volatile.Read(ref revision);
    public string? HistoryError => historyError;
    public Task PendingHistory { get; private set; } = Task.CompletedTask;
    public LaunchStore(string root)
    {
        Root = root;
        Paths = new(root);
        try
        {
            Paths.Import();
            if (File.Exists(Paths.Tasks)) Tasks = ReadTasks(Paths.Tasks);
            if (File.Exists(Paths.State)) state = Read<Dictionary<string, string>>(Paths.State);
            if (state.Any(x => !ValidDate(x.Value))) throw new InvalidDataException("完成状态日期无效。");
        }
        catch (Exception ex) { Fail("数据读取失败，已停止调度。原文件不会覆盖，请检查 .bak 备份。\n" + ex.Message); }
        try
        {
            if (File.Exists(Paths.Settings)) Settings = Read<LaunchSettings>(Paths.Settings);
        }
        catch (Exception ex)
        {
            settingsDamaged = true;
            Warn("设置无法读取，暂用默认值。请检查 " + Paths.Settings + " 和备份。" + ex.Message);
        }
        try
        {
            foreach (string name in new[] { "runtime.previous.log", "runtime.log" })
                if (File.Exists(Path.Combine(Paths.Logs, name))) foreach (string line in File.ReadLines(Path.Combine(Paths.Logs, name)))
                    if (line.Length > 20 && DateTime.TryParseExact(line[..19], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && time >= DateTime.Now.AddDays(-1) && time <= DateTime.Now) Activities.Add(new(time, line[20..]));
            Activities.Sort((a, b) => a.Time.CompareTo(b.Time));
        }
        catch (Exception ex) { Warn("日志读取失败：" + ex.Message); }
    }

    private bool settingsDamaged;
    public string? Warning { get; private set; }
    public void Warn(string message) => Warning ??= message;
    public void Fail(string error) => Error = error;
    private void Writable() { if (Error is not null) throw new InvalidOperationException(Error); }
    private static T Read<T>(string file) => JsonFile.Read<T>(file);
    public static List<LaunchTask> ReadTasks(string file)
    {
        var root = Read<JsonObject>(file);
        if (root["SchemaVersion"] is JsonNode version && version.GetValue<int>() > 1) throw new InvalidDataException("任务格式版本高于当前版本。");
        var array = root["Tasks"]?.AsArray() ?? throw new InvalidDataException("缺少任务数组。");
        var result = new List<LaunchTask>();
        foreach (var node in array)
        {
            if (node is not JsonObject obj || obj["Id"] is null || obj["Name"] is null || obj["Path"] is null || obj["ProcessNames"] is null) throw new InvalidDataException("任务字段缺失。");
            if (obj["ProcessNames"] is JsonValue names && names.TryGetValue<string>(out var name)) obj["ProcessNames"] = new JsonArray(JsonValue.Create(name));
            if (obj["ResetSeconds"] is null) obj["ResetSeconds"] = 0;
            var task = obj.Deserialize<LaunchTask>(Json)!; task.Validate(); result.Add(task);
        }
        if (result.Select(t => t.Id).Distinct().Count() != result.Count) throw new InvalidDataException("任务 ID 重复。");
        return result;
    }
    public void SaveTasks(IEnumerable<LaunchTask> tasks)
    {
        Writable(); var next = tasks.Select(t => t.Clone()).ToList();
        foreach (var task in next) task.Validate();
        if (next.Select(t => t.Id).Distinct().Count() != next.Count) throw new InvalidDataException("任务 ID 重复。");
        JsonFile.Write(Paths.Tasks, new { SchemaVersion = 1, Tasks = next }); Tasks = next;
    }
    public void SaveSettings(LaunchSettings next)
    {
        if (settingsDamaged) throw new InvalidOperationException("请先恢复损坏的设置文件并重启。");
        JsonFile.Write(Paths.Settings, next);
        Settings = next;
    }
    public bool Done(LaunchTask task, DateTime now) => state.GetValueOrDefault(task.Id) == task.Cycle(now);
    public void Mark(LaunchTask task, DateTime now) { Writable(); var next = new Dictionary<string, string>(state) { [task.Id] = task.Cycle(now) }; JsonFile.Write(Paths.State, next); state = next; }
    public void Clear(string? id = null) { Writable(); var next = new Dictionary<string, string>(state); if (id is null) next.Clear(); else next.Remove(id); JsonFile.Write(Paths.State, next); state = next; }
    public void Log(string text)
    {
        Writable(); var now = DateTime.Now; text = text.Replace('\r', ' ').Replace('\n', ' ');
        try
        {
            Directory.CreateDirectory(Paths.Logs);
            string file = Path.Combine(Paths.Logs, "runtime.log");
            if (File.Exists(file) && new FileInfo(file).Length > 1024 * 1024) File.Move(file, Path.Combine(Paths.Logs, "runtime.previous.log"), true);
            File.AppendAllText(file, $"{now:yyyy-MM-dd HH:mm:ss} {text}\n", Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Warn("日志写入失败：" + ex.Message);
        }
        Activities.Add(new(now, text)); Activities.RemoveAll(a => a.Time < now.AddDays(-1));
    }
    public static bool ValidDate(string value) => DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    internal List<LaunchRecord> LegacyRecords(string date)
    {
        if (!ValidDate(date)) throw new InvalidDataException("无效的日历日期。");
        string file = Path.Combine(Root, "History", date + ".json");
        if (!File.Exists(file)) return [];
        var node = Read<JsonObject>(file);
        var result = node["Entries"]?.Deserialize<List<LaunchRecord>>(Json) ?? throw new InvalidDataException("缺少历史记录。");
        return result;
    }

    private static void ValidateDay(string date, List<LaunchRecord> result)
    {
        var ids = new HashSet<string>();
        foreach (var record in result)
        {
            if (record is null || string.IsNullOrWhiteSpace(record.Name) || string.IsNullOrWhiteSpace(record.Path) || !DateTime.TryParseExact(record.Time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) throw new InvalidDataException("日历记录格式无效。");
            if (record.ResetSeconds is < 0 or > 86399 || (record.ResetSeconds is int reset ? LaunchTask.Cycle(time, reset) : time.ToString("yyyy-MM-dd")) != date) throw new InvalidDataException("日历记录归属日期无效。");
            if (!string.IsNullOrEmpty(record.Id) && !ids.Add(record.Id)) throw new InvalidDataException("日历记录 ID 重复。");
            if (!string.IsNullOrEmpty(record.EndTime) && !DateTime.TryParseExact(record.EndTime, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) throw new InvalidDataException("退出时间无效。");
            record.Date = date;
        }
    }

    internal MonthlyHistory<LaunchRecord> History => new(Paths.LaunchHistory, LegacyRecords, ValidateDay);

    // The dispatcher enqueues immutable inputs. Each change observes the preceding write.
    private void QueueHistory(string date, Action<List<LaunchRecord>> change)
    {
        Writable();
        if (!ValidDate(date)) throw new InvalidDataException("历史日期无效。");
        var previous = PendingHistory;
        PendingHistory = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            try
            {
                var history = History;
                var month = history.Read(date[..7]);
                if (!month.TryGetValue(date, out var records)) month[date] = records = [];
                change(records);
                history.Save(date[..7], month);
                Interlocked.Increment(ref revision);
            }
            catch (Exception ex)
            {
                historyError ??= $"{date} 运行记录未保存：{ex.Message}";
            }
        });
    }

    public string RecordLaunch(LaunchTask task, DateTime launchedAt)
    {
        var entry = new LaunchRecord
        {
            Id = Guid.NewGuid().ToString(),
            Name = task.Name,
            Path = task.Path,
            Time = launchedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ResetSeconds = task.ResetSeconds
        };
        QueueHistory(task.Cycle(launchedAt), records => records.Add(entry));
        return entry.Id;
    }

    public void Finish(string date, string id, DateTime ended)
    {
        QueueHistory(date, records =>
        {
            var record = records.FirstOrDefault(r => r.Id == id)
                ?? throw new InvalidDataException("找不到待补写退出时间的记录。");
            record.EndTime = ended.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        });
    }
}
