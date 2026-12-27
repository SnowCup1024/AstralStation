using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Serialization;

namespace AstralStation.Launch;

public sealed class LaunchSettings
{
    public string Theme { get; set; } = "Default";
    public bool AutoClose { get; set; }
    public bool Tray { get; set; }
    public bool CloseToTray { get; set; }
    public LaunchSettings Clone() => (LaunchSettings)MemberwiseClone();
}
