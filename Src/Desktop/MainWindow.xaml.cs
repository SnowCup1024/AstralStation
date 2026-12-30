using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using AstralStation.Services;
using AstralStation.Launch;

namespace AstralStation;

public sealed partial class MainWindow : Window
{
    private readonly SettingsViewModel settings;
    private readonly SteamWorkspace workspace;
    private readonly string? startupError;
    private IWindowSurface surface = null!;
    private bool classic, switching, scanning;
    private ResourceDictionary? styles;
    private readonly LaunchSession session;
    private readonly DesktopHost desktop;
    private readonly Dialogs dialogs;
    private readonly MonitorClient monitor;
    private bool forceExit, closed, keepOpen, restoreAfterRuns, completionEligible;
    private readonly CancellationTokenSource recommendationScan = new();
    private double? closeDeadline;
    private ContentDialog? completionDialog;
    private TextBlock? countdownText;
    private ProgressBar? countdownProgress;
    private const int ExitDelaySeconds = 15;
    private IDisposable? trayScope;
    private readonly Dictionary<long, FocusRequest> running = [];
    private sealed class FocusRequest(LaunchTask task) { public LaunchTask Task = task; public bool Minimized, Attempted; public double Deadline; }
    public MainWindow(string dataRoot, bool paused, bool background, bool loginStartup, string? loginError = null)
    {
        InitializeComponent();
        SystemBackdrop = new MicaBackdrop();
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
        workspace = new SteamWorkspace(dataRoot);
        settings = services.GetRequiredService<SettingsViewModel>();
        startupError = loginError;
        try { LoadSurface(session.Store.Settings.Interface, false); }
        catch (Exception ex) when (session.Store.Settings.Interface != InterfaceMode.Classic)
        {
            LoadSurface(InterfaceMode.Classic, false);
            session.Store.Warn($"{session.Store.Settings.Interface} 加载失败，已切换至 Classic：" + ex.Message);
        }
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
            if (!closed && args.WindowActivationState != WindowActivationState.Deactivated) await surface.CheckLink();
        };
        Root.Loaded += async (_, _) =>
        {
            session.Start(); if (background && session.Store.Settings.Tray) desktop.Minimize();
            await SyncMonitoringAsync(startup: true);
            if (closed) return;
            await ScanRecommendedMonitoring();
            if (closed) return;
            scanning = true;
            try { await surface.Scan(); }
            finally { scanning = false; }
        };
    }
    private void LoadSurface(InterfaceMode mode, bool settingsOpen)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var next = new ResourceDictionary { Source = new Uri($"ms-appx:///UI/{mode}/Resources.xaml") };
        var previous = styles;
        if (previous != null) dictionaries.Remove(previous);
        dictionaries.Add(next);
        void Theme(int value) => Root.RequestedTheme = (ElementTheme)value;
        try
        {
            IWindowSurface candidate = mode switch
            {
                InterfaceMode.Classic => new Classic.Shell(session, dialogs, monitor, workspace, settings, startupError, Theme, SwitchInterface, settingsOpen),
                InterfaceMode.Classic2 => new Classic2.Shell(session, dialogs, monitor, workspace, settings, startupError, Theme, SwitchInterface, settingsOpen),
                InterfaceMode.Modern => new Modern.Shell(session, dialogs, monitor, workspace, settings, startupError, Theme, SwitchInterface, settingsOpen),
                _ => throw new ArgumentOutOfRangeException(nameof(mode))
            };
            Root.Children.Clear();
            Root.Children.Add((UIElement)candidate);
            SetTitleBar(candidate.DragRegion);
            if (settingsOpen)
            {
                var value = settings.Current.Clone();
                value.Interface = mode;
                session.Store.SaveSettings(value);
            }
            styles = next;
            surface = candidate;
            classic = mode != InterfaceMode.Classic2;
            desktop.SetTrayTitle(mode == InterfaceMode.Modern ? "星间驿站（启动管理）" : "星间驿站 · 启动管理");
            dialogs.Classic = classic;
        }
        catch
        {
            dictionaries.Remove(next);
            if (previous != null) dictionaries.Add(previous);
            if (surface != null)
            {
                Root.Children.Clear();
                Root.Children.Add((UIElement)surface);
                SetTitleBar(surface.DragRegion);
            }
            throw;
        }
    }

    private void SwitchInterface(InterfaceMode mode)
    {
        if (switching || dialogs.Busy || completionDialog != null) return;
        if (scanning || session.Interacting || session.Scheduler.Launching)
        {
            settings.Error = "当前操作完成后可切换界面。";
            return;
        }
        switching = true;
        try { LoadSurface(mode, true); }
        catch (Exception ex) { settings.Error = "切换界面失败：" + ex.Message; }
        finally { switching = false; }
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
            if (!request.Minimized) { request.Minimized = true; request.Deadline = Scheduler.Seconds + ExitDelaySeconds; restoreAfterRuns = true; desktop.Minimize(); }
            if (!request.Attempted)
            {
                if (Scheduler.Seconds >= request.Deadline) request.Attempted = true;
                else try { if (DesktopHost.Focus(request.Task, session.Snapshot)) request.Attempted = true; } catch { request.Attempted = true; }
            }
        }
        if (!CanClose) { CancelCountdown(); return; }
        closeDeadline ??= Scheduler.Seconds + ExitDelaySeconds;
        int remaining = Math.Max(0, (int)Math.Ceiling(closeDeadline.Value - Scheduler.Seconds));
        if (countdownText is not null) UpdateCountdown(remaining);
        if (remaining == 0) { RequestExit(); return; }
        if (!desktop.IsHidden && completionDialog is null && Root.XamlRoot is not null) ShowCountdown(remaining);
    }
    private void UpdateCountdown(int remaining)
    {
        if (countdownText is null) return;
        countdownText.Text = classic
            ? $"所有任务已完成，运行记录已保存。\n{remaining} 秒后退出星间驿站。"
            : $"运行记录已保存。星间驿站将在 {remaining} 秒后退出。";
        if (countdownProgress is not null) countdownProgress.Value = remaining;
    }

    private async void ShowCountdown(int remaining)
    {
        countdownText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var body = new StackPanel { Spacing = 16 };
        body.Children.Add(countdownText);
        if (!classic)
        {
            countdownProgress = new ProgressBar { Maximum = ExitDelaySeconds };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(countdownProgress, "退出前剩余秒数");
            body.Children.Add(countdownProgress);
        }
        UpdateCountdown(remaining);
        var keepButton = new Button { Content = "保持打开（仅本次）", HorizontalAlignment = HorizontalAlignment.Right };
        ToolTipService.SetToolTip(keepButton, "仅本次保持打开");
        body.Children.Add(keepButton);
        var dialog = new ContentDialog { Title = "今日安排已完成", Content = body, XamlRoot = Root.XamlRoot, RequestedTheme = Root.ActualTheme };
        keepButton.Click += (_, _) => { keepOpen = true; closeDeadline = null; dialog.Hide(); };
        completionDialog = dialog;
        dialog.CloseButtonClick += (_, _) => { keepOpen = true; closeDeadline = null; };
        dialog.KeyDown += (_, e) => { if (e.Key is Windows.System.VirtualKey.Enter or Windows.System.VirtualKey.Escape) { keepOpen = true; closeDeadline = null; dialog.Hide(); e.Handled = true; } };
        try { await dialog.ShowAsync(); }
        finally { completionDialog = null; countdownText = null; countdownProgress = null; }
    }
}

internal interface IWindowSurface
{
    UIElement DragRegion { get; }
    Task CheckLink();
    Task Scan();
}

internal sealed class SteamWorkspace(string root)
{
    private Task<SteamLaunch>? current;
    public void Replace(SteamLaunch service) => current = Task.FromResult(service);
    public Task<SteamLaunch> Get()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--steam-root");
        string? steam = at >= 0 && at + 1 < args.Length && args.Contains("--data-dir") ? args[at + 1] : null;
        return current ??= Task.Run(() => new SteamLaunch(steam == null ? null : Path.Combine(root, "SteamLaunch", SteamLaunch.AppId), steam));
    }
}
