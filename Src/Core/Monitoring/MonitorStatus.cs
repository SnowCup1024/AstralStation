using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstralStation.Monitoring;

public sealed record MonitorStatus(string Version, int ProcessId, DateTimeOffset UpdatedAt, int ActiveCount, string? Error, string? SteamLinkState = null);
