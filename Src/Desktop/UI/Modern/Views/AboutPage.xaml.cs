using AstralStation.Services;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Modern;

public sealed record VersionEntry(string Title, string Details);

public sealed partial class AboutPage : UserControl
{
    public string VersionText => AppUpdates.DisplayVersion;
    public Uri Repository { get; } = new(AppUpdates.Repository);
    public Uri History { get; } = new(AppUpdates.Repository + "/tree/main/Docs/Changelog");

    public AboutPage()
    {
        InitializeComponent();
        var assembly = typeof(AboutPage).Assembly;
        var file = ProductVersion.ChangelogFile(assembly.GetName().Version!);
        using var stream = assembly.GetManifestResourceStream("AstralStation.Changelog." + file);
        if (stream is null) return;
        using var reader = new StreamReader(stream);
        Notes.ItemsSource = ProductVersion.ReadChanges(reader)
            .Select(entry => new VersionEntry(entry.Title, entry.Details)).ToArray();
    }
}
