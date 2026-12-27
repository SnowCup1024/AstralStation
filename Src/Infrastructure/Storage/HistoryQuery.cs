using AstralStation.Services;
using AstralStation.Monitoring;

namespace AstralStation.Launch;

public sealed record HistorySnapshot(List<LaunchRecord> Records, List<string> Dates, List<string> Errors);

public sealed class HistoryQuery(LaunchStore store)
{
    private readonly Dictionary<string, (string Stamp, List<LaunchRecord> Records, List<string> Errors)> dateCache = [];
    private int revision = -1;
    private long monitorRevision = -1;
    private long monitorConfigRevision = -1;
    private DateTime lastDay;
    public HistorySnapshot? Read(bool force, int revisionAtStart, IReadOnlyList<LaunchTask> tasks)
    {
        long currentMonitor = File.GetLastWriteTimeUtc(System.IO.Path.Combine(MonitorData.DirectoryAt(store.Root), "active.json")).Ticks;
        long currentConfig = File.GetLastWriteTimeUtc(MonitorData.ConfigPath(store.Root)).Ticks;
        if (!force && revision == revisionAtStart && monitorRevision == currentMonitor && monitorConfigRevision == currentConfig && lastDay == DateTime.Today) return null;
        var result = store.HistoryDates();
        var dates = result.Dates.Concat(MonitorData.HistoryDates(store.Root)).Distinct(StringComparer.Ordinal).Where(d => string.CompareOrdinal(d, DateTime.Today.ToString("yyyy-MM-dd")) <= 0).Order(StringComparer.Ordinal).ToList();
        var loadErrors = result.Errors;
        MonitorConfig config = new();
        try { config = MonitorData.ReadConfig(store.Root); } catch (Exception ex) { loadErrors.Add("监测清单：" + ex.Message); }
        var entries = new List<LaunchRecord>();
        foreach (string date in dates)
        {
            var day = ReadEntries(date, config, currentConfig); entries.AddRange(day.Records); loadErrors.AddRange(day.Errors);
        }
        foreach (string removed in dateCache.Keys.Except(dates).ToArray()) dateCache.Remove(removed);
        // Queue records may point to a shortcut. Link them through the existing queue ID
        // to the actual observed EXE, without guessing identity from a game's display name.
        foreach (var record in entries.Where(r => r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
        {
            var task = MonitorClient.MatchQueue(tasks, record.Path, record.Name, [System.IO.Path.GetFileNameWithoutExtension(record.Path)]);
            if (task is not null) record.GameKey = "queue:" + task.Id;
        }
        var queuePaths = entries.Where(e => e.GameKey.StartsWith("queue:", StringComparison.Ordinal))
            .GroupBy(e => e.GameKey).ToDictionary(g => g.Key, g => g.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        foreach (var record in entries.Where(r => !r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
        {
            var task = tasks.FirstOrDefault(t => string.Equals(t.Path, record.Path, StringComparison.OrdinalIgnoreCase) && t.Name == record.Name);
            record.GameKey = task is not null && queuePaths.TryGetValue("queue:" + task.Id, out var paths) && paths.Length == 1 ? paths[0] : "";
        }
        foreach (var record in entries.Where(e => e.GameKey.StartsWith("queue:", StringComparison.Ordinal))) record.GameKey = record.Path;
        string activeFile = System.IO.Path.Combine(MonitorData.DirectoryAt(store.Root), "active.json");
        if (File.Exists(activeFile))
            try
            {
                var active = MonitorData.Read<List<MonitorRecord>>(activeFile).ToDictionary(r => "monitor-" + r.Id);
                foreach (var record in entries)
                    if (active.TryGetValue(record.Id, out var running)) record.LastObservedAt = running.LastSeenAt.LocalDateTime;
            }
            catch (Exception ex) { loadErrors.Add("后台检查点：" + ex.Message); }
        var merged = CalendarMerger.Merge(entries);
        var available = merged.Select(r => r.Date).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        revision = revisionAtStart;
        monitorRevision = currentMonitor;
        monitorConfigRevision = currentConfig;
        lastDay = DateTime.Today;
        return new(merged, available, loadErrors);
    }

    private (string Stamp, List<LaunchRecord> Records, List<string> Errors) ReadEntries(string date, MonitorConfig config, long configRevision)
    {
        string queue = store.FileAt($"History/{date}.json");
        string folder = System.IO.Path.Combine(MonitorData.DirectoryAt(store.Root), "History", date);
        var files = new[] { queue }.Concat(Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal) : []);
        string stamp = configRevision + "|" + string.Join('|', files.Select(file => { var info = new FileInfo(file); return file + ":" + (info.Exists ? $"{info.LastWriteTimeUtc.Ticks}:{info.Length}" : "missing"); }));
        if (dateCache.TryGetValue(date, out var cached) && cached.Stamp == stamp && cached.Errors.Count == 0)
            return (cached.Stamp, cached.Records.Select(Clone).ToList(), cached.Errors);
        var entries = new List<LaunchRecord>(); var errors = new List<string>();
        try { entries.AddRange(store.Records(date)); } catch (Exception ex) { errors.Add(date + " 启动队列：" + ex.Message); }
        try
        {
            var result = MonitorData.Records(store.Root, date); errors.AddRange(result.Errors.Select(e => date + " 后台监测：" + e));
            foreach (var record in result.Records)
            {
                var selected = config.Games.FirstOrDefault(g => g.Id == record.Game.Id)
                    ?? config.Games.FirstOrDefault(g => string.Equals(g.Path, record.Game.Path, StringComparison.OrdinalIgnoreCase));
                int reset = record.ResetSeconds ?? selected?.ResetSeconds ?? record.Game.ResetSeconds;
                entries.Add(new LaunchRecord
                {
                    Id = "monitor-" + record.Id, Name = record.Game.Name, Path = record.Game.Path, Date = MonitorData.Cycle(record.StartedAt, reset), ResetSeconds = reset,
                    Time = record.StartedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"), EndTime = record.EndedAt?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
                    Source = record.Game.FromQueue ? "进程监测 · 今日队列" : "进程监测", GameKey = record.Game.FromQueue ? "queue:" + record.Game.QueueTaskId : "",
                    LastObservedAt = record.LastSeenAt.LocalDateTime, Note = record.EndedAt is null ? "运行中" : record.EndReason == "进程退出" ? "" : record.EndReason
                });
            }
        }
        catch (Exception ex) { errors.Add(date + " 后台监测：" + ex.Message); }
        dateCache[date] = (stamp, entries.Select(Clone).ToList(), errors);
        return (stamp, entries, errors);
    }
    private static LaunchRecord Clone(LaunchRecord record) => new()
    {
        Id = record.Id, Name = record.Name, Path = record.Path, Date = record.Date, Time = record.Time, EndTime = record.EndTime,
        Source = record.Source, Note = record.Note, ResetSeconds = record.ResetSeconds, GameKey = record.GameKey, LastObservedAt = record.LastObservedAt
    };
}
