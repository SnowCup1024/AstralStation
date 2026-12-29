using AstralStation.Services;
using AstralStation.Launch;
namespace AstralStation.Modern;

public sealed partial class AboutPage : Microsoft.UI.Xaml.Controls.UserControl
{
    public string VersionText => Services.AppUpdates.DisplayVersion;
    public AboutPage() => InitializeComponent();
}
