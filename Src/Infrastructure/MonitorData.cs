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
    public static string ConfigPath(string root) => System.IO.Path.Combine(DirectoryAt(root), "config.json");
    public static string Identity(string root) => "AstralStation.Monitor-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(root).TrimEnd('\\', '/').ToUpperInvariant())))[..20];
    public static MonitorConfig ReadConfig(string root)
    {
        var result = File.Exists(ConfigPath(root)) ? Read<MonitorConfig>(ConfigPath(root)) : new();
        result.Validate(); return result;
    }
    public static void SaveConfig(string root, MonitorConfig config) { config.Validate(); Atomic(ConfigPath(root), config); }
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
    public static List<string> HistoryDates(string root)
    {
        string folder = System.IO.Path.Combine(DirectoryAt(root), "History");
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateDirectories(folder).Select(System.IO.Path.GetFileName)
            .Where(name => DateTime.TryParseExact(name, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
            .Select(name => name!).Order(StringComparer.Ordinal).ToList();
    }
    public static (List<MonitorRecord> Records, List<string> Errors) Records(string root, string date)
    {
        if (!DateTime.TryParseExact(date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)) throw new InvalidDataException("无效的监测记录日期。");
        var records = new List<MonitorRecord>(); var errors = new List<string>();
        string folder = System.IO.Path.Combine(DirectoryAt(root), "History", date);
        if (!Directory.Exists(folder)) return (records, errors);
        foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
        {
            try
            {
                var record = Read<MonitorRecord>(file); record.Game.Validate();
                if (!string.Equals(RecordPath(root, record), System.IO.Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)
                    || record.Game.Path.Length == 0 || record.ResetSeconds is < 0 or > 86399 || record.ProcessId <= 0 || record.CreatedUtcTicks <= 0 || record.EndReason is null || record.StartedAt == default || record.LastSeenAt < record.StartedAt || record.EndedAt < record.StartedAt)
                    throw new InvalidDataException("记录身份、日期或起止时间无效。");
                records.Add(record);
            }
            catch (Exception ex) { errors.Add(System.IO.Path.GetFileName(file) + "：" + ex.Message); }
        }
        return (records.OrderBy(r => r.StartedAt).ToList(), errors);
    }
}
