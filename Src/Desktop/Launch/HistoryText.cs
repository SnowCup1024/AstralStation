using System.Globalization;

namespace AstralStation.Launch;

internal sealed class HistoryText(LaunchRecord record)
{
    public string Summary => Format(record.Time) + (string.IsNullOrEmpty(record.EndTime) ? "" : " — " + Format(record.EndTime)) + (record.ResetSeconds is int reset ? $"（{TimeSpan.FromSeconds(reset):hh\\:mm}重置）" : "")
        + (record.ObservedDuration is TimeSpan duration ? (record.EndTime.Length == 0 ? " · 已记录 " : " · 共 ") + FormatDuration(duration) : "");
    public string CopyText => $"{record.Name}\n{record.Path}\n{record.Date}\n{Summary}\n{record.Source}" + (record.Note.Length == 0 ? "" : "\n" + record.Note);
    private string Format(string stamp)
    {
        var date = DateTime.ParseExact(stamp, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        int days = (date.Date - DateTime.ParseExact(record.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days;
        return days == 0 ? date.ToString("HH:mm:ss") : days == 1 ? "次日 " + date.ToString("HH:mm:ss") : stamp;
    }
    private static string FormatDuration(TimeSpan duration)
    {
        int hours = (int)duration.TotalHours;
        if (hours > 0) return $"{hours} 小时 {duration.Minutes} 分钟";
        return duration.Minutes > 0 ? $"{duration.Minutes} 分钟" : $"{duration.Seconds} 秒";
    }
}
