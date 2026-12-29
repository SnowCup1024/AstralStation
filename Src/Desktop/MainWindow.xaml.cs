using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using AstralStation.Services;
using AstralStation.Launch;

namespace AstralStation;

public sealed partial class MainWindow : Window
{
    private readonly Dictionary<string, Func<FrameworkElement>> routes = new();
    private readonly Dictionary<string, FrameworkElement> pages = new();
    private readonly LaunchSession session;
    private readonly DesktopHost desktop;
    private readonly Dialogs dialogs;
    private readonly MonitorClient monitor;
    private LaunchPage? launchPage;
    private bool forceExit, closed, keepOpen, restoreAfterRuns, completionEligible;
    private readonly CancellationTokenSource recommendationScan = new();
    private double? closeDeadline;
    private ContentDialog? completionDialog;
    private TextBlock? countdownText;
    private IDisposable? trayScope;
    private readonly Dictionary<long, FocusRequest> running = [];
    private sealed class FocusRequest(LaunchTask task) { public LaunchTask Task = task; public bool Minimized, Attempted; public double Deadline; }
    public MainWindow(string dataRoot, bool paused, bool background, bool loginStartup, string? loginError = null)
    {
        InitializeComponent();
        VersionLabel.Text = AppUpdates.DisplayVersion;
        SystemBackdrop = new MicaBackdrop();
        Root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var services = new ServiceCollection()
            .AddSingleton(sp => new LaunchSession(dataRoot, paused, DispatcherQueue, sp.GetRequiredService<MonitorClient>()))
            .AddSingleton(_ => new DesktopHost(WinRT.Interop.WindowNative.GetWindowHandle(this), dataRoot))
            .AddSingleton(sp => new Dialogs(this, Root, sp.GetRequiredService<LaunchSession>()))
            .AddSingleton(_ => new MonitorClient(dataRoot))
            .AddSingleton<SettingsViewModel>()
            .BuildServiceProvider();
        session = services.GetRequiredService<LaunchSession>();

        session.TasksChanged += SyncMonitoring;
        completionEligible = loginStartup || !session.Scheduler.AllDone;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBar);
        double scale = DesktopHost.GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96d;
        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min(work.Width, (int)(1040 * scale));
        int height = Math.Min(work.Height, (int)(760 * scale));
        AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
        desktop = services.GetRequiredService<DesktopHost>();
        dialogs = services.GetRequiredService<Dialogs>();
        monitor = services.GetRequiredService<MonitorClient>();
        Root.RequestedTheme = session.Store.Settings.Theme switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
        Root.ActualThemeChanged += (_, _) => UpdateCaptionTheme();
        UpdateCaptionTheme();
        try { desktop.SetTray(session.Store.Settings.Tray); } catch (Exception ex)
        {
            session.Store.Settings.Tray = false;
            session.Store.Warn("托盘不可用：" + ex.Message);
        }
        routes["launch"] = () => launchPage = new(session, dialogs);
        routes["calendar"] = Calendar;
        routes["steam"] = () =>
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "--steam-root");
            string? testSteam = at >= 0 && at + 1 < args.Length && args.Contains("--data-dir") ? args[at + 1] : null;
            try { return new SteamLaunchPage(dialogs, monitor, testSteam is null ? null : Path.Combine(dataRoot, "SteamLaunch", SteamLaunch.AppId), testSteam); }
            catch (Exception ex) { return Intro("Steam 启动国服", "无法读取配置", ex.Message); }
        };
        routes["settings"] = () => new SettingsPage(services.GetRequiredService<SettingsViewModel>(),
            dialogs, monitor, loginError, theme => Root.RequestedTheme = (ElementTheme)theme);
        routes["about"] = () => new AboutPage();
        Navigation.SelectedItem = Navigation.MenuItems[0];
        session.RunsChanged += events => { foreach (var item in events) { if (item.Started) { completionEligible = true; keepOpen = false; if (item.LaunchedHere) running[item.Serial] = new(item.Task); CancelCountdown(); } else running.Remove(item.Serial); } };
        session.Changed += UpdateLifecycle;
        desktop.RestoreRequested += Restore;
        desktop.UserRestored += () => { foreach (var request in running.Values) request.Attempted = true; };
        desktop.PauseRequested += session.TogglePause;
        desktop.ExitRequested += RequestExit;
        bool preparingExit = false;
        desktop.UpgradeRequested += async () =>
        {
            if (closed || preparingExit) return;
            if (session.Interacting || session.Scheduler.Launching || session.Store.Error is not null) { Restore(); return; }
            preparingExit = true;
            try
            {
                // Stay inside the installer's 10-second wait and recheck state after yielding.
                await session.Store.PendingHistory.WaitAsync(TimeSpan.FromSeconds(7));
                if (closed) return;
                if (session.Interacting || session.Scheduler.Launching || !session.Store.TrySaveHandoff(session.Scheduler))
                { Restore(); return; }
                RequestExit();
            }
            catch (TimeoutException) { if (!closed) Restore(); }
            catch (Exception ex) { session.Store.Fail("版本交接失败：" + ex.Message); Restore(); }
            finally { preparingExit = false; }
        };
        desktop.MenuActive += active => { if (active) trayScope = session.Interaction(); else { trayScope?.Dispose(); trayScope = null; } };
        AppWindow.Closing += (_, args) =>
        {
            if (forceExit) return;
            if (session.Interacting || session.Scheduler.Launching) { args.Cancel = true; session.DiscoveryCancellation?.Cancel(); return; }
            if (session.Store.Settings.Tray && session.Store.Settings.CloseToTray) { args.Cancel = true; desktop.Minimize(); }
        };
        Closed += (_, _) => { closed = true; recommendationScan.Cancel(); recommendationScan.Dispose(); completionDialog?.Hide(); services.Dispose(); };
        Activated += async (_, args) =>
        {
            if (!closed && args.WindowActivationState != WindowActivationState.Deactivated &&
                PageHost.Content is SteamLaunchPage page) await page.CheckAutomaticLink();
        };
        Root.Loaded += async (_, _) =>
        {
            session.Start(); if (background && session.Store.Settings.Tray) desktop.Minimize();
            await SyncMonitoringAsync(startup: true);
            if (closed) return;
            await ScanRecommendedMonitoring();
            if (closed) return;
            if (!pages.TryGetValue("steam", out var steam)) pages["steam"] = steam = routes["steam"]();
            if (steam is SteamLaunchPage setup) await setup.ScanOnce();
        };
    }
    private async void SyncMonitoring() => await SyncMonitoringAsync();
    private async Task SyncMonitoringAsync(bool startup = false)
    {
        try
        {
            bool initialized = session.Store.Error is null && await monitor.SyncQueue(session.Store.Tasks);
            if (!closed && (startup || initialized)) await monitor.EnsureStarted();
        }
        catch (Exception ex) { await dialogs.Error("今日队列的进程监测同步失败：" + ex.Message); }
    }
    private async Task ScanRecommendedMonitoring()
    {
        try
        {
            var found = await monitor.FindRecommendations(recommendationScan.Token);
            if (closed || session.Store.Error is not null) return;
            if (await monitor.SyncQueue(session.Store.Tasks, found) && !closed) await monitor.EnsureStarted();
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception ex) { if (!closed) await dialogs.Error("推荐游戏的进程监测同步失败：" + ex.Message); }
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
        var panel = new Grid { Margin = new(16, 12, 16, 12), RowSpacing = 16 };
        panel.RowDefinitions.Add(new() { Height = GridLength.Auto }); panel.RowDefinitions.Add(new());
        panel.Children.Add(new TextBlock { Text = "运行日历", Style = (Style)Application.Current.Resources["PageTitleStyle"] });
        var history = new HistoryView(session, dialogs); panel.Children.Add(history); Grid.SetRow(history, 1);
        panel.Loaded += (_, _) => history.RefreshIfNeeded(true);
        session.Changed += () => { if (panel.IsLoaded) history.RefreshIfNeeded(); };
        return panel;
    }
    private void UpdateCaptionTheme()
    {
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        bool dark = Root.ActualTheme == ElementTheme.Dark;
        var foreground = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        var titleBar = AppWindow.TitleBar;
        titleBar.ButtonBackgroundColor = titleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        titleBar.ButtonForegroundColor = titleBar.ButtonHoverForegroundColor = titleBar.ButtonPressedForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = dark ? Microsoft.UI.Colors.Gray : Microsoft.UI.Colors.DimGray;
        titleBar.ButtonHoverBackgroundColor = dark ? Windows.UI.Color.FromArgb(32, 255, 255, 255) : Windows.UI.Color.FromArgb(24, 0, 0, 0);
        titleBar.ButtonPressedBackgroundColor = dark ? Windows.UI.Color.FromArgb(48, 255, 255, 255) : Windows.UI.Color.FromArgb(40, 0, 0, 0);
    }
    private void Restore() { foreach (var request in running.Values) request.Attempted = true; if (session.Scheduler.AllDone) { completionEligible = false; CancelCountdown(); } desktop.Restore(); }
    private void RequestExit() { if (session.Interacting || session.Scheduler.Launching) { Restore(); return; } forceExit = true; completionDialog?.Hide(); Close(); }
    private void CancelCountdown() { closeDeadline = null; completionDialog?.Hide(); }
    private bool CanClose => session.MonitorError is null && session.Store.HistorySaved && completionEligible && session.Store.Settings.AutoClose && !keepOpen && session.Scheduler.AllDone && !session.Interacting && session.Store.Error is null;
    private void UpdateLifecycle()
    {
        if (closed) return;
        if (session.Store.Tasks.Any(t => !session.Store.Done(t, DateTime.Now))) { completionEligible = true; keepOpen = false; }
        if (running.Count == 0 && restoreAfterRuns) { restoreAfterRuns = false; desktop.Restore(); }
        if (session.Interacting || session.Store.Error is not null) { CancelCountdown(); return; }
        foreach (var request in running.Values)
        {
            if (!request.Minimized) { request.Minimized = true; request.Deadline = Scheduler.Seconds + 15; restoreAfterRuns = true; desktop.Minimize(); }
            if (!request.Attempted)
            {
                if (Scheduler.Seconds >= request.Deadline) request.Attempted = true;
                else try { if (DesktopHost.Focus(request.Task, session.Processes)) request.Attempted = true; } catch { request.Attempted = true; }
            }
        }
        if (!CanClose) { CancelCountdown(); return; }
        closeDeadline ??= Scheduler.Seconds + 15;
        int remaining = Math.Max(0, (int)Math.Ceiling(closeDeadline.Value - Scheduler.Seconds));
        if (countdownText is not null) countdownText.Text = $"所有任务已完成，运行记录已保存。\n{remaining} 秒后退出星间驿站。";
        if (remaining == 0) { RequestExit(); return; }
        if (!desktop.IsHidden && completionDialog is null && Root.XamlRoot is not null) ShowCountdown(remaining);
    }
    private async void ShowCountdown(int remaining)
    {
        countdownText = new TextBlock { Text = $"所有任务已完成，运行记录已保存。\n{remaining} 秒后退出星间驿站。", TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(countdownText);
        var keepButton = new Button { Content = "保持打开（仅本次）", HorizontalAlignment = HorizontalAlignment.Right };
        ToolTipService.SetToolTip(keepButton, "仅本次保持打开");
        body.Children.Add(keepButton);
        var dialog = new ContentDialog { Title = "今日安排已完成", Content = body, XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme };
        keepButton.Click += (_, _) => { keepOpen = true; closeDeadline = null; dialog.Hide(); };
        completionDialog = dialog;
        dialog.CloseButtonClick += (_, _) => { keepOpen = true; closeDeadline = null; };
        dialog.KeyDown += (_, e) => { if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape) { keepOpen = true; closeDeadline = null; dialog.Hide(); e.Handled = true; } };
        try { await dialog.ShowAsync(); }
        finally { completionDialog = null; countdownText = null; }
    }
}
