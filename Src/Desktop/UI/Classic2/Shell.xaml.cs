using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace AstralStation.Classic2;

public sealed partial class Shell : UserControl, IWindowSurface
{
    private readonly Dictionary<string, Func<FrameworkElement>> routes = new();
    private readonly Dictionary<string, FrameworkElement> pages = new();
    private readonly LaunchSession session;
    private readonly Dialogs dialogs;
    private LaunchPage? launchPage;

    internal Shell(LaunchSession session, Dialogs dialogs, MonitorClient monitor, SteamWorkspace workspace,
        SettingsViewModel settings, string? loginError, Action<int> applyTheme, Action<InterfaceMode> switchUI, bool settingsOpen)
    {
        this.session = session;
        this.dialogs = dialogs;
        InitializeComponent();
        AppUpdates.BindTitleBarVersion(VersionLabel);
        routes["launch"] = () => launchPage = new(session, dialogs);
        routes["calendar"] = Calendar;
        routes["steam"] = () =>
        {
            try { return new SteamLaunchPage(dialogs, monitor, workspace); }
            catch (Exception ex) { return Intro("Steam 启动国服", "无法读取配置", ex.Message); }
        };
        routes["settings"] = () => new SettingsPage(settings, dialogs, monitor, loginError, applyTheme, switchUI);
        routes["about"] = () => new AboutPage();
        Navigation.SelectedItem = settingsOpen ? Navigation.FooterMenuItems[0] : Navigation.MenuItems[0];
    }

    public UIElement DragRegion => TitleBar;
    public Task CheckLink() => PageHost.Content is SteamLaunchPage page ? page.CheckAutomaticLink() : Task.CompletedTask;
    public Task Scan()
    {
        if (!pages.TryGetValue("steam", out var steam)) pages["steam"] = steam = routes["steam"]();
        return steam is SteamLaunchPage page ? page.ScanOnce() : Task.CompletedTask;
    }
    private void NavigationInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is NavigationViewItem { Tag: string key } && pages.TryGetValue(key, out var page)) ResetPage(page);
    }
    private static void ResetPage(FrameworkElement page)
    {
        if (page is SteamLaunchPage steam) steam.ShowGames();
    }
    private void Navigate(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: string key } || !routes.TryGetValue(key, out var factory)) return;
        if (!pages.TryGetValue(key, out var page)) pages[key] = page = factory();
        ResetPage(page);
        // Constrain the viewport itself. Centering its child can offset the scroll extent.
        PageHost.MaxWidth = key switch
        {
            "settings" => 1080,
            "about" => 1286,
            _ => double.PositiveInfinity
        };
        PageHost.Content = page;
        PageHost.ContentTransitions = new TransitionCollection { new EntranceThemeTransition() };
        if (session is not null) session.SetManaging(key == "launch" && launchPage?.IsLibrary == true);
    }
    private static StackPanel Intro(string title, string subtitle, string body)
    {
        var panel = new StackPanel { Margin = new Thickness(28), Spacing = 20 };
        panel.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.Resources["PageTitleStyle"] });
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = subtitle, Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        if (!string.IsNullOrEmpty(body)) content.Children.Add(new TextBlock { Text = body });
        panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = content });
        return panel;
    }
    private FrameworkElement Calendar()
    {
        var panel = new Grid { Margin = (Thickness)Application.Current.Resources["PageInsets"], RowSpacing = 16 };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto }); panel.RowDefinitions.Add(new());
        panel.Children.Add(new TextBlock { Text = "运行日历", Style = (Style)Application.Current.Resources["PageTitleStyle"] });
        var history = new HistoryView(session, dialogs); panel.Children.Add(history); Grid.SetRow(history, 1);
        panel.Loaded += (_, _) => history.RefreshIfNeeded(true);
        void Refresh() => history.RefreshIfNeeded();
        panel.Loaded += (_, _) => session.Changed += Refresh;
        panel.Unloaded += (_, _) => session.Changed -= Refresh;
        return panel;
    }
}
