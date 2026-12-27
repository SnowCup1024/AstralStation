using AstralStation.Storage;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstralStation.Monitoring;

public static class MonitorData
{
    public static string DefaultRoot => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstralStation", "Launch");
    public static string DirectoryAt(string root) => System.IO.Path.Combine(root, "Monitor");
    public static string ConfigPath(string root) => new DataPaths(root).Monitoring;
    public static string Identity(string root) => "AstralStation.Monitor-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(root).TrimEnd('\\', '/').ToUpperInvariant())))[..20];
    public static MonitorConfig ReadConfig(string root)
    {
        var result = File.Exists(ConfigPath(root)) ? Read<MonitorConfig>(ConfigPath(root)) : new();
        result.Validate(); return result;
    }
    internal static void SaveConfig(string root, MonitorConfig config) { config.Validate(); Atomic(ConfigPath(root), config); }
    public static T Read<T>(string file) => JsonFile.Read<T>(file);
    public static void Atomic(string file, object value) => JsonFile.Write(file, value);
    public static string RecordPath(string root, MonitorRecord record)
    {
        if (!Guid.TryParseExact(record.Id, "N", out _)) throw new InvalidDataException("监测记录 ID 无效。");
        string date = record.ResetSeconds is int reset ? Cycle(record.StartedAt, reset) : record.StartedAt.ToLocalTime().ToString("yyyy-MM-dd");
        return System.IO.Path.Combine(DirectoryAt(root), "History", date, record.Id + ".json");
    }
    public static string Cycle(DateTimeOffset time, int reset)
    {
        if (reset is < 0 or > 86399) throw new InvalidDataException("每日重置时间无效。");
        var local = time.LocalDateTime;
        return (local.TimeOfDay.TotalSeconds < reset ? local.Date.AddDays(-1) : local.Date).ToString("yyyy-MM-dd");
    }
    internal static MonthlyHistory<MonitorRecord> History(string root) =>
        new(new DataPaths(root).MonitorHistory, day => LegacyRecords(root, day), ValidateDay);

    private static List<MonitorRecord> LegacyRecords(string root, string date)
    {
        string folder = Path.Combine(DirectoryAt(root), "History", date);
        if (!Directory.Exists(folder)) return [];
        var records = new List<MonitorRecord>();
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            var record = Read<MonitorRecord>(file);
            if (!string.Equals(RecordPath(root, record), file, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"监测记录路径无效：{file}");
            records.Add(record);
        }
        return records;
    }

    private static void ValidateDay(string day, List<MonitorRecord> records)
    {
        var ids = new HashSet<string>();
        foreach (var record in records)
        {
            record.Game.Validate();
            if (!Guid.TryParseExact(record.Id, "N", out _) || !ids.Add(record.Id)
                || Cycle(record.StartedAt, record.ResetSeconds ?? 0) != day
                || record.Game.Path.Length == 0 || record.ProcessId <= 0 || record.CreatedUtcTicks <= 0
                || record.EndReason is null || record.StartedAt == default || record.LastSeenAt < record.StartedAt
                || record.EndedAt < record.StartedAt)
                throw new InvalidDataException("监测记录身份、日期或起止时间无效。");
        }
    }

    public static bool Finished(string root, MonitorRecord record)
    {
        string day = Cycle(record.StartedAt, record.ResetSeconds ?? 0);
        return History(root).Read(day[..7]).GetValueOrDefault(day)?.Any(r => r.Id == record.Id && r.EndedAt != null) == true;
    }

    public static void SaveRecord(string root, MonitorRecord record)
    {
        string day = Cycle(record.StartedAt, record.ResetSeconds ?? 0);
        var history = History(root);
        var month = history.Read(day[..7]);
        if (!month.TryGetValue(day, out var records)) month[day] = records = [];
        records.RemoveAll(r => r.Id == record.Id);
        records.Add(record);
        history.Save(day[..7], month);
    }
}
