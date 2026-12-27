using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace AstralStation.Launch;

public sealed record Activity(DateTime Time, string Message)
{
    public override string ToString() => $"{Time:MM-dd HH:mm:ss}  {Message}";
}
