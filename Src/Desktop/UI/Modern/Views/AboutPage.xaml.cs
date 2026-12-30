using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Modern;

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
        if (stream is not null)
        {
            using var reader = new StreamReader(stream);
            foreach (var (title, details) in ProductVersion.ReadChanges(reader))
                Versions.Items.Add(new ComboBoxItem { Content = title, Tag = details });
        }
        if (Versions.Items.Count > 0) Versions.SelectedIndex = 0;
        else Versions.Visibility = Visibility.Collapsed;
    }

    private void FitSections(object sender, SizeChangedEventArgs args)
    {
        bool wide = args.NewSize.Width >= 920;
        Grid.SetColumnSpan(Identity, wide ? 1 : 2);
        Grid.SetColumn(Notes, wide ? 1 : 0);
        Grid.SetColumnSpan(Notes, wide ? 1 : 2);
        Grid.SetRow(Notes, wide ? 0 : 1);
    }

    private void SelectVersion(object sender, SelectionChangedEventArgs args)
    {
        if (Versions.SelectedItem is ComboBoxItem { Tag: string details }) Details.Text = details;
    }

    private async void CopyVersion(object sender, RoutedEventArgs args)
    {
        var button = (Button)sender;
        button.IsEnabled = false;
        try
        {
            Dialogs.Copy(VersionText);
            button.Content = "已复制";
        }
        catch (Exception)
        {
            button.Content = "复制失败，请手动选取版本号";
        }
        await Task.Delay(2000);
        button.Content = "复制版本号";
        button.IsEnabled = true;
    }
}
