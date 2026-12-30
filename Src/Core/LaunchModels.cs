using System.Globalization;
using System.Text.Json.Serialization;

namespace AstralStation.Launch;

public sealed class LaunchTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public List<string> ProcessNames { get; set; } = [];
    public int ResetSeconds { get; set; } = 14400;
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public int DelaySeconds { get; set; } = 30;
    public int TimeoutSeconds { get; set; } = 15;
    public override string ToString() => Name;
    public LaunchTask Clone() => new() { Id = Id, Name = Name, Path = Path, ProcessNames = [.. ProcessNames], ResetSeconds = ResetSeconds, Arguments = Arguments, WorkingDirectory = WorkingDirectory, DelaySeconds = DelaySeconds, TimeoutSeconds = TimeoutSeconds };
    public static string Normalize(string name)
    {
        name = name.Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
    public string Cycle(DateTime time) => Cycle(time, ResetSeconds);
    public static string Cycle(DateTime time, int reset) => (time.TimeOfDay.TotalSeconds < reset ? time.Date.AddDays(-1) : time.Date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static LaunchTask? MatchQueue(IEnumerable<LaunchTask> tasks, string path, string name, IEnumerable<string> processes)
    {
        var exact = tasks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var matches = tasks.Where(t => t.ProcessNames.Intersect(processes, StringComparer.OrdinalIgnoreCase).Any()).ToArray();
        return matches.FirstOrDefault(t => t.Name == name) ?? (matches.Length == 1 ? matches[0] : null);
    }

    public void Validate()
    {
        if (Id is null || Name is null || Path is null || ProcessNames is null || Arguments is null || WorkingDirectory is null) throw new InvalidDataException("任务字段不能为空。");
        Id = Id.Trim(); Name = Name.Trim(); Path = Path.Trim(); WorkingDirectory = WorkingDirectory.Trim();
        if (Id.Length == 0 || Name.Length == 0 || Path.Length == 0) throw new InvalidDataException("任务名称、路径和 ID 不能为空。");
        if (ResetSeconds is < 0 or > 86399 || DelaySeconds is < 0 or > 3600 || TimeoutSeconds is < 1 or > 600) throw new InvalidDataException("重置时间或等待时间超出范围。");
        if (Arguments.Length > 16000 || Arguments.Contains('\r') || Arguments.Contains('\n')) throw new InvalidDataException("启动参数必须是单行且不超过 16000 字符。");
        if (ProcessNames.Any(p => p is null)) throw new InvalidDataException("进程名称无效。");
        ProcessNames = ProcessNames.Select(Normalize).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}

[JsonConverter(typeof(JsonStringEnumConverter<InterfaceMode>))]
public enum InterfaceMode { Classic2, Classic, Modern }

public sealed class LaunchSettings
{
    private InterfaceMode? selected;
    private bool legacyClassic;
    public InterfaceMode Interface
    {
        get => selected ?? (legacyClassic ? InterfaceMode.Classic : InterfaceMode.Classic2);
        set => selected = Enum.IsDefined(value) ? value : null;
    }

    // Read the Beta 3 flag only when no explicit interface was saved.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ClassicInterface { get => null; set => legacyClassic = value == true; }

    public string Theme { get; set; } = "Default";
    public bool AutoClose { get; set; }
    public bool Tray { get; set; }
    public bool CloseToTray { get; set; }
    public LaunchSettings Clone() => (LaunchSettings)MemberwiseClone();
}

public sealed class LaunchRecord
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Time { get; set; } = "";
    public string Id { get; set; } = "";
    public string EndTime { get; set; } = "";
    public int? ResetSeconds { get; set; }
    [JsonIgnore] public string Date { get; set; } = "";
    [JsonIgnore] public string Source { get; set; } = "启动队列";
    [JsonIgnore] public string Note { get; set; } = "";
    [JsonIgnore] public string GameKey { get; set; } = "";
    [JsonIgnore] public DateTime? StartedUtc { get; set; }
    [JsonIgnore] public DateTime? EndedUtc { get; set; }
    [JsonIgnore] public DateTime? LastObservedAt { get; set; }
    [JsonIgnore] public TimeSpan? ObservedDuration { get; set; }
}

public sealed record Activity(DateTime Time, string Message)
{
    public override string ToString() => $"{Time:MM-dd HH:mm:ss}  {Message}";
}
