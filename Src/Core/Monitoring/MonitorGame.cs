using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
