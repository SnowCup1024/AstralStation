using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace AstralStation.Launch;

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
    [JsonIgnore] public DateTime? LastObservedAt { get; set; }
    [JsonIgnore] public TimeSpan? ObservedDuration { get; set; }
}
