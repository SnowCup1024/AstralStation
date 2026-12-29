using System.Text.Json.Serialization;

namespace AstralStation.Monitoring;

public sealed class MonitorGame
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string QueueTaskId { get; set; } = "";
    public int ResetSeconds { get; set; } = 14400;
    [JsonIgnore] public string ResetLabel => $"{TimeSpan.FromSeconds(ResetSeconds):hh\\:mm}";
    [JsonIgnore] public bool FromQueue => QueueTaskId.Length > 0;
    [JsonIgnore] public string Name => DisplayName.Length > 0 ? DisplayName : Path.Length > 0 ? System.IO.Path.GetFileNameWithoutExtension(Path) : ProcessName;
    public void Validate()
    {
        if (Path is null || QueueTaskId is null || DisplayName is null || !Guid.TryParseExact(Id, "N", out _) || ResetSeconds is < 0 or > 86399)
            throw new InvalidDataException("监测条目字段无效。");
        // Queue tasks may launch a shortcut/script. Resolve their selected process names to
        // the actual EXE on observation, then persist its full path and process identity.
        if (!(FromQueue && Path.Length == 0) && (!System.IO.Path.IsPathFullyQualified(Path) || !Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("监测路径必须是完整的 EXE 路径。");
        if (Path.Length > 0) Path = System.IO.Path.GetFullPath(Path);
        ProcessName = ProcessName?.Trim() ?? "";
        if (ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) ProcessName = ProcessName[..^4];
        if (ProcessName.Length is 0 or > 260 || ProcessName.IndexOfAny(['\\', '/', ':', '*', '?', '"', '\r', '\n']) >= 0)
            throw new InvalidDataException("请填写有效的进程名称，不含目录。");
    }
}

public sealed class MonitorConfig
{
    public int Schema { get; set; } = 1;
    public bool Enabled { get; set; }
    public bool SteamLinkEnabled { get; set; }
    public string SteamLinkConfigPath { get; set; } = "";
    public List<MonitorGame> Games { get; set; } = [];
    public List<string> ExcludedRecommendationPaths { get; set; } = [];
    public void Validate()
    {
        if (Schema != 1 || Games is null || Games.Count > 256) throw new InvalidDataException("不支持的监测清单格式或条目过多。");
        if (ExcludedRecommendationPaths is null || ExcludedRecommendationPaths.Any(path => path is null || !System.IO.Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("排除的推荐路径无效。");
        if (SteamLinkEnabled && (string.IsNullOrWhiteSpace(SteamLinkConfigPath) || !System.IO.Path.IsPathFullyQualified(SteamLinkConfigPath))) throw new InvalidDataException("Steam 联动配置路径无效。");
        foreach (var game in Games) { if (game is null) throw new InvalidDataException("监测条目为空。"); game.Validate(); }
        if (Games.Select(g => g.Id).Distinct().Count() != Games.Count || Games.Select(g => g.Path.Length > 0 ? "path:" + g.Path : "name:" + g.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Games.Count)
            throw new InvalidDataException("监测条目重复。");
    }
}

public sealed class MonitorRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public MonitorGame Game { get; set; } = new();
    public int ProcessId { get; set; }
    public long CreatedUtcTicks { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string EndReason { get; set; } = "";
    // Null preserves the physical location of records written before reset-time support.
    public int? ResetSeconds { get; set; }
}

public sealed record MonitorStatus(string Version, int ProcessId, DateTimeOffset UpdatedAt, int ActiveCount, string? Error, string? SteamLinkState = null);

// Created is a Windows FILETIME. Never compare a PID alone across observations.
public sealed record ProcessIdentity(int Id, long Created, string Path)
{
    public DateTimeOffset Started => DateTimeOffset.FromFileTime(Created);
}
public sealed record WatchTarget(string Key, string Name, string Path, string QueueId, int ResetSeconds, string DisplayName = "", bool Record = false)
{
    public static string KeyOf(Launch.LaunchTask task) =>
        string.Join("|", task.Id, task.Path, string.Join(";", task.ProcessNames));

    public static WatchTarget[] For(Launch.LaunchTask task)
    {
        IEnumerable<string> names = task.ProcessNames.Count > 0 ? task.ProcessNames :
            task.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? [System.IO.Path.GetFileNameWithoutExtension(task.Path)] : [];
        return names.Select(name => Resolve(task, name)).ToArray();
    }

    private static WatchTarget Resolve(Launch.LaunchTask task, string name)
    {
        string path = "";
        if (task.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(System.IO.Path.GetFileNameWithoutExtension(task.Path), name, StringComparison.OrdinalIgnoreCase))
            path = System.IO.Path.GetFullPath(task.Path);
        else
        {
            var directory = task.WorkingDirectory.Length > 0 ? task.WorkingDirectory : System.IO.Path.GetDirectoryName(task.Path);
            if (directory != null && name.IndexOfAny(['/', '\\', ':']) < 0)
            {
                string candidate = System.IO.Path.Combine(directory, name + ".exe");
                if (System.IO.File.Exists(candidate)) path = System.IO.Path.GetFullPath(candidate);
            }
        }
        // Empty Steam placeholder executables cannot be the observed process.
        if (path.Length > 0 && System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length == 0) path = "";
        return new WatchTarget(KeyOf(task), name, path, task.Id, task.ResetSeconds, task.Name);
    }
}
public sealed record ObservedGame(string Key, ProcessIdentity Process, bool ConfirmingExit = false);
public sealed record WatchSnapshot(long Revision, ObservedGame[] Games, string[] Uncertain)
{
    public static readonly WatchSnapshot Empty = new(0, [], []);
}
public enum WatchAction { Query, Observe, Release, Discover, Refresh }
public sealed record WatchRequest(WatchAction Action, WatchTarget[] Targets, int Protocol = 1, DiscoveryProbe? Probe = null);
public sealed record DiscoveryProbe(Guid Session, string Entry, ProcessIdentity? Launcher = null);
public sealed record WatchReply(int Protocol, MonitorStatus Status, WatchSnapshot Snapshot, string? Failure = null);
