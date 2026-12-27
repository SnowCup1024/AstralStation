using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstralStation.Monitoring;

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
