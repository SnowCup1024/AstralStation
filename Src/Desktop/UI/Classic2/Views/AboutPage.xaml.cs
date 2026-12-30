using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Classic2;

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
        var entries = ProductVersion.ReadChanges(reader)
            .Select(entry => new VersionEntry(entry.Title, entry.Details)).ToArray();
        if (entries.Length == 0) return;
        LatestTitle.Text = entries[0].Title;
        LatestDetails.Text = entries[0].Details;
        Latest.Visibility = Visibility.Visible;
        if (entries.Length == 1) return;
        Earlier.Visibility = Visibility.Visible;
        Earlier.Expanding += (_, _) => Notes.ItemsSource ??= entries[1..];
    }
}
