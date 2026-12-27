using System.Globalization;

namespace AstralStation.Launch;

internal static class CalendarMerger
{
    internal static List<LaunchRecord> Merge(IEnumerable<LaunchRecord> records)
    {
        static DateTime Stamp(string value) => DateTime.ParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        static string Key(LaunchRecord record)
        {
            if (record.GameKey.Length > 0) return record.GameKey;
            try { return System.IO.Path.GetFullPath(record.Path); } catch { return record.Path; }
        }
        var result = new List<LaunchRecord>();
        foreach (var game in records.GroupBy(record => Key(record) + "|" + record.Date, StringComparer.OrdinalIgnoreCase))
        {
            var parts = new List<LaunchRecord>(); DateTime end = default;
            TimeSpan? duration = null;
            void Flush()
            {
                if (parts.Count == 0) return;
                var first = parts[0];
                bool running = parts.Any(p => p.EndTime.Length == 0 && p.Note == "运行中");
                var notes = parts.Select(p => p.Note).Where(n => n.Length > 0 && n != "运行中").Distinct().ToList();
                if (parts.Count > 1) notes.Add($"已合并 {parts.Count} 段记录");
                if (running) notes.Add("运行中");
                result.Add(new LaunchRecord
                {
                    Id = first.Id, Name = first.Name, Path = first.Path, Time = first.Time, Date = first.Date, ResetSeconds = first.ResetSeconds,
                    EndTime = running || parts.All(p => p.EndTime.Length == 0) ? "" : end.ToString("yyyy-MM-dd HH:mm:ss"),
                    Source = string.Join("、", parts.Select(p => p.Source).Distinct()), Note = string.Join(" · ", notes), GameKey = Key(first), LastObservedAt = end,
                    ObservedDuration = duration
                });
                parts.Clear(); end = default; duration = null;
            }
            foreach (var record in game.OrderBy(p => p.Time, StringComparer.Ordinal).ThenBy(p => p.Date, StringComparer.Ordinal))
            {
                DateTime start = Stamp(record.Time);
                if (parts.Count > 0 && start - end >= TimeSpan.FromMinutes(5)) Flush();
                DateTime? observed = record.EndTime.Length > 0 ? Stamp(record.EndTime) : record.LastObservedAt;
                DateTime boundary = start;
                if (observed is DateTime finish && finish >= start)
                {
                    // Count the union of observed intervals, excluding gaps within a merged card.
                    DateTime uncovered = start > end ? start : end;
                    duration = (duration ?? TimeSpan.Zero) + (finish > uncovered ? finish - uncovered : TimeSpan.Zero);
                    boundary = finish;
                }
                if (boundary > end) end = boundary;
                parts.Add(record);
            }
            Flush();
        }
        return result.OrderBy(p => p.Time, StringComparer.Ordinal).ToList();
    }
}
