using AstralStation.Services;

namespace AstralStation.Modern;

public sealed partial class AboutPage : Microsoft.UI.Xaml.Controls.UserControl
{
    public string VersionText => AppUpdates.DisplayVersion;
    public Uri Repository { get; } = new(AppUpdates.Repository);
    public Uri History { get; } = new(AppUpdates.Repository + "/tree/main/Docs/Changelog");
    public AboutPage() => InitializeComponent();
}
