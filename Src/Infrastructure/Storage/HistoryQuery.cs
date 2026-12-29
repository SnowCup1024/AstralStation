using AstralStation.Monitoring;

namespace AstralStation.Launch;

public sealed record HistorySnapshot(List<LaunchRecord> Records, List<string> Dates, List<string> Errors, DateTime Earliest);

public sealed class HistoryQuery(LaunchStore store)
{
    private DateTime? earliest;
    private DateTime lastMonth;
    private int revision = -1;
    private long monitorRevision = -1;
    private long monitorConfigRevision = -1;
    private DateTime lastDay;
    private DateTimeOffset refreshAt;
    public HistorySnapshot? Read(DateTime month, bool force, int revisionAtStart, IReadOnlyList<LaunchTask> tasks)
    {
        long currentMonitor = File.GetLastWriteTimeUtc(store.Paths.Active).Ticks;
        long currentConfig = File.GetLastWriteTimeUtc(MonitorData.ConfigPath(store.Root)).Ticks;
        if (!force && lastMonth == month && revision == revisionAtStart && monitorRevision == currentMonitor && monitorConfigRevision == currentConfig && lastDay == DateTime.Today && DateTimeOffset.UtcNow < refreshAt) return null;
        string key = month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var loadErrors = new List<string>();
        MonitorConfig config = new();
        try { config = MonitorData.ReadConfig(store.Root); } catch (Exception ex) { loadErrors.Add("监测清单：" + ex.Message); }
        var entries = new List<LaunchRecord>();
        try { entries.AddRange(store.History.Read(key, loadErrors).Values.SelectMany(day => day)); }
        catch (Exception ex) { loadErrors.Add(key + " 启动队列：" + ex.Message); }
        ReadMonitor(key, config, entries, loadErrors);
        // Alpha records without a captured reset time may belong to the previous day.
        if (month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1))
            ReadMonitor(month.AddMonths(1).ToString("yyyy-MM"), config, entries, loadErrors, boundaryOnly: true);
        entries.RemoveAll(r => !r.Date.StartsWith(key, StringComparison.Ordinal) || string.CompareOrdinal(r.Date, DateTime.Today.ToString("yyyy-MM-dd")) > 0);
        // Queue records may point to a shortcut. Link them through the existing queue ID
        // to the actual observed EXE, without guessing identity from a game's display name.
        foreach (var record in entries.Where(r => r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
        {
            if (record.GameKey.Length > 0) continue;
            var task = tasks.FirstOrDefault(t => WatchTarget.For(t).Any(target =>
                target.Path.Equals(record.Path, StringComparison.OrdinalIgnoreCase)));
            if (task != null) record.GameKey = "queue:" + task.Id;
        }
        foreach (var record in entries.Where(r => !r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
        {
            var task = tasks.FirstOrDefault(t => string.Equals(t.Path, record.Path, StringComparison.OrdinalIgnoreCase) && t.Name == record.Name);
            if (task != null) record.GameKey = "queue:" + task.Id;
        }
        refreshAt = DateTimeOffset.MaxValue;
        string activeFile = store.Paths.Active;
        if (File.Exists(activeFile))
            try
            {
                var active = MonitorData.Read<List<MonitorRecord>>(activeFile).ToDictionary(r => "monitor-" + r.Id);
                foreach (var record in entries)
                    if (record.EndTime.Length == 0 && active.TryGetValue(record.Id, out var running))
                    {
                        record.LastObservedAt = running.LastSeenAt.LocalDateTime;
                        if (DateTimeOffset.UtcNow - running.LastSeenAt < TimeSpan.FromSeconds(90))
                        {
                            record.Note = "运行中";
                            var expiry = running.LastSeenAt.AddSeconds(90);
                            if (expiry < refreshAt) refreshAt = expiry;
                        }
                    }
            }
            catch (Exception ex) { loadErrors.Add("后台检查点：" + ex.Message); }
        var merged = CalendarMerger.Merge(entries);
        var available = merged.Select(r => r.Date).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        revision = revisionAtStart;
        monitorRevision = currentMonitor;
        monitorConfigRevision = currentConfig;
        lastDay = DateTime.Today;
        lastMonth = month;
        earliest ??= FindEarliest();
        return new(merged, available, loadErrors, earliest.Value);
    }

    private DateTime FindEarliest()
    {
        var first = DateTime.Today;
        void Include(string path, bool directories = false)
        {
            if (!Directory.Exists(path)) return;
            foreach (var entry in directories ? Directory.EnumerateDirectories(path) : Directory.EnumerateFiles(path, "*.json"))
            {
                string name = Path.GetFileNameWithoutExtension(entry);
                if (name.Length == 7) name += "-01";
                if (LaunchStore.ValidDate(name))
                {
                    var date = DateTime.ParseExact(name, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                    if (date < first) first = date;
                }
            }
        }
        Include(store.Paths.LaunchHistory);
        Include(store.Paths.MonitorHistory);
        Include(Path.Combine(store.Root, "History"));
        Include(Path.Combine(MonitorData.DirectoryAt(store.Root), "History"), true);
        var boundary = new DateTime(first.Year, first.Month, 1);
        return first.Day == 1 && boundary > DateTime.MinValue && Directory.Exists(Path.Combine(MonitorData.DirectoryAt(store.Root), "History", first.ToString("yyyy-MM-dd")))
            ? boundary.AddMonths(-1) : boundary;
    }

    private void ReadMonitor(string key, MonitorConfig config, List<LaunchRecord> entries, List<string> errors, bool boundaryOnly = false)
    {
        try
        {
            var data = MonitorData.History(store.Root).Read(key, errors);
            foreach (var record in data.Values.SelectMany(day => day))
            {
                if (boundaryOnly && (record.ResetSeconds != null || record.StartedAt.LocalDateTime.Day != 1)) continue;
                var selected = config.Games.FirstOrDefault(g => g.Id == record.Game.Id)
                    ?? config.Games.FirstOrDefault(g => string.Equals(g.Path, record.Game.Path, StringComparison.OrdinalIgnoreCase));
                int reset = record.ResetSeconds ?? selected?.ResetSeconds ?? record.Game.ResetSeconds;
                entries.Add(new LaunchRecord
                {
                    Id = "monitor-" + record.Id, Name = record.Game.Name, Path = record.Game.Path, Date = MonitorData.Cycle(record.StartedAt, reset), ResetSeconds = reset,
                    Time = record.StartedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"), EndTime = record.EndedAt?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
                    Source = record.Game.FromQueue ? "进程监测 · 今日队列" : "进程监测", GameKey = record.Game.FromQueue ? "queue:" + record.Game.QueueTaskId : "",
                    StartedUtc = record.StartedAt.UtcDateTime, EndedUtc = record.EndedAt?.UtcDateTime,
                    LastObservedAt = record.LastSeenAt.LocalDateTime, Note = record.EndedAt is null ? "按最后观测时间统计" : record.EndReason == "进程退出" ? "" : record.EndReason
                });
            }
        }
        catch (Exception ex) { errors.Add(key + " 后台监测：" + ex.Message); }
    }
}
