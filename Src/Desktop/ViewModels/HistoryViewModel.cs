using System.Globalization;

namespace AstralStation.Launch;

internal sealed class HistoryViewModel(LaunchStore store)
{
    private readonly HistoryQuery query = new(store);
    public DateTime Month { get; private set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    public string? Selected { get; set; } = DateTime.Today.ToString("yyyy-MM-dd");
    public HistorySnapshot Snapshot { get; private set; } = new([], [], [], DateTime.Today);

    public void Move(int direction)
    {
        Month = Month.AddMonths(direction);
        Selected = Month == new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)
            ? DateTime.Today.ToString("yyyy-MM-dd") : null;
    }

    private bool loading;
    private bool pending;
    public async Task<HistorySnapshot?> RefreshAsync(DateTime month, bool force)
    {
        pending |= force;
        if (loading) return null;
        loading = true;
        try
        {
            var refresh = pending;
            pending = false;
            var revision = store.Revision;
            var tasks = store.Tasks.ToArray();
            var result = await Task.Run(() => query.Read(month, refresh, revision, tasks));
            if (result is not null && month == Month)
            {
                Snapshot = result;
                Selected ??= result.Dates.LastOrDefault();
            }
            return result;
        }
        finally { loading = false; }
    }
}

public sealed class HistoryText(LaunchRecord record, string separator = " · ")
{
    public string Name => record.Name;
    public string Path => record.Path;
    public string CalendarTime => TimeText + (record.EndTime.Length == 0 && record.Note.EndsWith("运行中", StringComparison.Ordinal) ? separator + "运行中" : "");
    public static string Total(TimeSpan? duration, bool incomplete) =>
        duration.HasValue ? (incomplete ? "至少 " : "") + FormatDuration(duration.Value) : "时长未知";
    public string DurationText => record.ObservedDuration is TimeSpan time ? FormatDuration(time) : "";
    public string Range => Format(record.Time) + (string.IsNullOrEmpty(record.EndTime) ? "" : " — " + Format(record.EndTime));
    public string TimeText => Range + (record.ResetSeconds is int reset ? $"（{TimeSpan.FromSeconds(reset):hh\\:mm}重置）" : "");
    public string Summary => TimeText
        + (record.ObservedDuration is TimeSpan duration ? (record.EndTime.Length == 0 ? separator + "已记录 " : separator + "共 ") + FormatDuration(duration) : "");
    public string Source => record.Source.Replace(" · ", separator);
    public string Note => record.Note.Replace(" · ", separator);
    public string CopyText => $"{record.Name}\n{record.Path}\n{record.Date}\n{Summary}\n{Source}" + (Note.Length == 0 ? "" : "\n" + Note);
    private string Format(string stamp)
    {
        var date = DateTime.ParseExact(stamp, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        int days = (date.Date - DateTime.ParseExact(record.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days;
        return days == 0 ? date.ToString("HH:mm:ss") : days == 1 ? "次日 " + date.ToString("HH:mm:ss") : stamp;
    }
    public static string FormatDuration(TimeSpan duration)
    {
        int hours = (int)duration.TotalHours;
        if (hours > 0) return $"{hours} 小时 {duration.Minutes} 分钟";
        return duration.Minutes > 0 ? $"{duration.Minutes} 分钟" : $"{duration.Seconds} 秒";
    }
}
