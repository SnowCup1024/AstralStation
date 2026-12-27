using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using AstralStation.Services;

namespace AstralStation;

internal sealed class SteamLaunchPage : Grid
{
    private SteamLaunch service = null!;
    private readonly Task initialization;
    private readonly Dialogs dialogs;
    private readonly MonitorClient monitor;
    private readonly StackPanel page = new() { Spacing = 20, Margin = new Thickness(24) };
    private readonly StackPanel form = new() { Spacing = 12 };
    private readonly ContentControl formHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly InfoBar notice = new() { IsClosable = true, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(24) };
    private readonly TextBlock title = new() { Text = "Steam 启动国服", Style = (Style)Application.Current.Resources["PageTitleStyle"] };
    private readonly ComboBox accounts = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 120 };
    private readonly ComboBox libraries = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 120 };
    private Grid? libraryRow;
    private readonly PathLabel steam = PathDisplay(), launcher = PathDisplay(), game = PathDisplay(), exe = PathDisplay(), acf = PathDisplay();
    private readonly List<PathLabel> libraryLabels = [];
    private readonly List<(ContentControl Host, string Action)> steps = [];
    private readonly TextBox options = ReadOnly();
    private readonly TextBlock exeState = new(), acfState = new();
    // The enabled wrapper receives hover events while its child button is disabled.
    private readonly Border exeButtonHost = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Button applyAcf = new() { Content = "应用", IsEnabled = false };
    private readonly Border tile = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Padding = new Thickness(20) };
    private readonly GameIcon icon = new() { Width = 52, Height = 52 };
    private readonly Button back = new() { Content = "返回", Visibility = Visibility.Collapsed };
    private readonly Button linkSettings = new() { Content = "时长联动" };
    private readonly GridView games = new() { SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true };
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool busy, initialized;
    private readonly List<(Button Button, string Action)> guarded = [];
    private static TextBox ReadOnly() => new() { IsReadOnly = true, MinWidth = 80 };
    private static PathLabel PathDisplay() => new() { MinWidth = 0, FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
    private bool autoLinkAttempted;
    public SteamLaunchPage(Dialogs dialogs, MonitorClient monitor, string? testData = null, string? testSteam = null)
    {
        this.dialogs = dialogs; this.monitor = monitor;
        statusTimer.Tick += (_, _) => { if (initialized && !busy && !refreshing) Refresh(); };
        Loaded += (_, _) => { Refresh(); statusTimer.Start(); };
        Unloaded += (_, _) => statusTimer.Stop();
        initialization = Initialize(testData, testSteam);
    }
    private async Task Initialize(string? testData, string? testSteam)
    {
        try { await InitializePage(testData, testSteam); }
        catch (Exception ex)
        {
            initialized = false; Children.Clear();
            Children.Add(new TextBlock { Text = "Steam 启动国服 · 无法加载页面", Margin = new Thickness(24), FontSize = 23 });
            Children.Add(notice); ShowNotice(ErrorMessage(ex), true);
        }
    }
    private async Task InitializePage(string? testData, string? testSteam)
    {
        service = await Task.Run(() => new SteamLaunch(testData, testSteam));
        Children.Add(new ScrollViewer { Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        var heading = new Grid { ColumnSpacing = 16 };
        heading.ColumnDefinitions.Add(new ColumnDefinition()); heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var headingActions = Buttons(linkSettings, back);
        heading.Children.Add(title); Grid.SetColumn(headingActions, 1); heading.Children.Add(headingActions);
        linkSettings.Click += async (_, _) => await Run(ShowSteamLink);
        page.Children.Add(heading);
        // Overlay the viewport: opening or closing a notice must never move form controls.
        Children.Add(notice);
        var tileContent = new StackPanel { Spacing = 12, Width = 150, HorizontalAlignment = HorizontalAlignment.Center };
        tileContent.Children.Add(icon); tileContent.Children.Add(new TextBlock { Text = SteamLaunch.GameName, TextAlignment = TextAlignment.Center });
        games.Resources["GridViewItemCornerRadius"] = tile.CornerRadius;
        var tileStyle = new Style(typeof(GridViewItem)) { BasedOn = (Style)Application.Current.Resources["DefaultGridViewItemStyle"] };
        tileStyle.Setters.Add(new Setter(Control.CornerRadiusProperty, tile.CornerRadius));
        tileStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        tileStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        tileStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch));
        tileStyle.Setters.Add(new Setter(Control.FocusVisualMarginProperty, new Thickness(0)));
        games.ItemContainerStyle = tileStyle;
        tile.Child = tileContent; games.Items.Add(tile); page.Children.Add(games);
        form.Visibility = Visibility.Collapsed; formHost.Content = form; page.Children.Add(formHost);
        games.ItemClick += async (_, _) =>
        {
            games.Visibility = Visibility.Collapsed; form.Visibility = back.Visibility = Visibility.Visible; title.Text = SteamLaunch.GameName;
            await CheckVersion();
        };
        back.Click += (_, _) => ShowGames();
        ReloadSteamLocations();
        libraries.SizeChanged += (_, _) => { foreach (var label in libraryLabels) label.Width = Math.Max(80, libraries.ActualWidth - 64); };
        launcher.Text = service.Config.Launcher; game.Text = service.Config.GameDirectory;
        var basics = Card("1 · 账号与路径");
        basics.Children.Add(Row("Steam 路径", FieldActions(steam, Button("浏览", async () =>
        {
            string? selected = await dialogs.PickFolder();
            if (selected is not null) await SelectSteam(selected);
        }), Button("自动识别", async () =>
        {
            var found = await Task.Run(SteamLaunch.DetectSteam);
            if (found.Count == 0) throw new InvalidOperationException("未找到 Steam，请浏览选择包含 steam.exe 的安装目录。");
            string? selected = found[0];
            if (found.Count > 1)
            {
                var choice = new ComboBox { ItemsSource = found, SelectedIndex = 0, MaxWidth = 500, HorizontalAlignment = HorizontalAlignment.Stretch };
                selected = await dialogs.Show(new ContentDialog { Title = "选择 Steam 路径", Content = choice, PrimaryButtonText = "选择", CloseButtonText = "取消" }) == ContentDialogResult.Primary ? (string)choice.SelectedItem : null;
            }
            if (selected is not null) await SelectSteam(selected);
        }))));
        basics.Children.Add(Row("Steam 账号", accounts));
        basics.Children.Add(Row("官方启动器", PathInput(launcher, false)));
        basics.Children.Add(Row("国服游戏目录", PathInput(game, true)));
        libraryRow = Row("Steam 安装位置", libraries);
        libraryRow.Visibility = service.Libraries.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        basics.Children.Add(libraryRow);
        var executable = Card("2 · 空EXE占位文件", "inspect-exe");
        executable.Children.Add(Row("游戏 EXE 文件", FieldActions(exe, Button("打开所在目录", () => OpenFolder(service.ExePath)))));
        exeButtonHost.Child = Guarded("生成空EXE文件", "exe", () => Change("exe"));
        executable.Children.Add(Row(exeState, Buttons(exeButtonHost), actions: true));
        var manifest = Card("3 · ACF 安装清单", "generate");
        manifest.Children.Add(Row("ACF 安装清单", FieldActions(acf, Button("查看内容", ViewAcf), Button("打开所在目录", () => OpenFolder(service.AcfPath)))));
        applyAcf.Click += async (_, _) => await Run(() => Change("acf")); guarded.Add((applyAcf, "acf"));
        manifest.Children.Add(Row(acfState, Buttons(Guarded("获取最新数据并生成", "generate", async () => { Pull(); await service.Fetch(); ShowNotice("已生成 ACF 待应用内容，尚未修改 Steam 文件。", false); }), applyAcf), actions: true));
        var launching = Card("4 · Steam 启动选项", "runtime");
        launching.Children.Add(Row("Steam 启动选项", options));
        launching.Children.Add(Row("复制后在 Steam 游戏属性中替换旧启动选项。新版直接运行无窗口等待程序，已有脚本保留。", Buttons(Guarded("复制", "runtime", async () =>
        {
            if (await Change("runtime")) { Dialogs.Copy(service.LaunchOptions); ShowNotice("已复制新版无窗口启动选项，请在 Steam 游戏属性中手动替换。", false); }
        })), actions: true));
        accounts.SelectionChanged += (_, _) => { if (initialized && !busy) { Pull(); Refresh(); } };
        libraries.SelectionChanged += async (_, _) => { if (initialized && !busy) { Pull(); Refresh(); await CheckVersion(); } };
        ActualThemeChanged += (_, _) => Refresh();
        initialized = true; Pull(); Refresh();

    }
    private void ReloadSteamLocations()
    {
        bool wasInitialized = initialized; initialized = false;
        steam.Text = service.SteamRoot;
        accounts.ItemsSource = null; accounts.ItemsSource = service.Accounts;
        accounts.SelectedItem = service.Accounts.FirstOrDefault(a => a.Id == service.Config.Account);
        libraries.Items.Clear(); libraryLabels.Clear();
        foreach (string path in service.Libraries)
        {
            var label = new PathLabel { Text = path, FontSize = 15, Width = Math.Max(80, libraries.ActualWidth - 64) };
            libraryLabels.Add(label); libraries.Items.Add(new ComboBoxItem { Tag = path, Content = label });
        }
        libraries.SelectedItem = libraries.Items.Cast<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == service.Config.Library);
        if (libraryRow is not null) libraryRow.Visibility = service.Libraries.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        initialized = wasInitialized;
    }
    private async Task SelectSteam(string path)
    {
        if (!File.Exists(Path.Combine(path, "steam.exe"))) throw new InvalidOperationException("所选目录没有 steam.exe，请选择 Steam 安装目录。");
        Pull();
        // Read into a separate service so malformed account data cannot leave half-updated controls.
        var next = await Task.Run(() =>
        {
            var snapshot = service.Snapshot(); snapshot.SetSteamRoot(path); return snapshot;
        });
        service = next; versionChecks.Clear(); ReloadSteamLocations(); Pull();
        ShowNotice("已识别 Steam 路径，并刷新账号与安装位置。", false);
    }
    public void ShowGames()
    {
        games.Visibility = Visibility.Visible; form.Visibility = back.Visibility = Visibility.Collapsed;
        title.Text = "Steam 启动国服"; if (initialized) notice.IsOpen = false;
    }
    private Task? startupScan;
    public Task ScanOnce() => startupScan ??= ScanPaths();
    private async Task ScanPaths()
    {
        await initialization;
        if (!initialized) return;
        foreach (var item in new[] { (Field: launcher, Launcher: true), (Field: game, Launcher: false) })
        {
            if (!string.IsNullOrWhiteSpace(item.Field.Text)) continue;
            string hint = launcher.Text;
            try
            {
                var found = await Task.Run(() => SteamLaunch.Detect(item.Launcher, hint));
                // Preserve selections made while the background scan was running.
                if (found.Count == 1 && string.IsNullOrWhiteSpace(item.Field.Text)) item.Field.Text = found[0];
            }
            catch { /* Automatic discovery skips unavailable locations; explicit detection reports errors. */ }
        }
        Pull(); Refresh();
    }
    private void Pull()
    {
        service.Config.Account = (accounts.SelectedItem as SteamLaunch.Account)?.Id ?? "";
        service.Config.Library = (libraries.SelectedItem as ComboBoxItem)?.Tag as string ?? service.Config.Library;
        service.Config.Launcher = launcher.Text.Trim().Trim('"'); service.Config.GameDirectory = game.Text.Trim().Trim('"');
        launcher.Text = service.Config.Launcher; game.Text = service.Config.GameDirectory;
        string path = string.IsNullOrWhiteSpace(service.Config.GameDirectory) ? "" : Path.Combine(service.Config.GameDirectory, "Endfield.exe");
        if (icon.Path != path) icon.Path = path;
    }
    private int refreshRevision;
    private bool refreshing;
    private void Refresh()
    {
        refreshRevision++;
        if (initialized && !refreshing) _ = RefreshAsync();
    }
    private async Task RefreshAsync()
    {
        refreshing = true;
        try
        {
            int revision;
            do
            {
                revision = refreshRevision;
                var snapshot = service.Snapshot();
                var actions = guarded.Select(g => g.Action).ToArray();
                var prerequisites = steps.Select(s => s.Action).ToArray();
                try
                {
                    var view = await Task.Run(() =>
                    {
                        var checks = actions.Concat(prerequisites).Distinct().ToDictionary(action => action, snapshot.BlockReason);
                        var reasons = actions.Select(action => checks[action]).ToArray();
                        var stepReasons = prerequisites.Select(action => checks[action]).ToArray();
                        string target = "", manifest = "", manifestState = "请先完成账号与路径配置。";
                        if (Path.IsPathFullyQualified(snapshot.Config.Library))
                        {
                            manifest = snapshot.AcfPath;
                            try { target = snapshot.ExePath; manifestState = snapshot.AcfStatus(snapshot.Latest is not null); }
                            catch (Exception ex) { manifestState = ErrorMessage(ex); }
                        }
                        var placeholder = target.Length == 0 ? (Text: "当前不存在", BlockReason: (string?)null, NonEmpty: false) : snapshot.PlaceholderStatus();
                        return (Reasons: reasons, StepReasons: stepReasons, Exe: target, Acf: manifest, Placeholder: placeholder,
                            AcfState: manifestState, Exists: File.Exists(manifest), Status: snapshot.ConfigurationStatus());
                    });
                    if (revision != refreshRevision) continue;
                    for (int i = 0; i < guarded.Count; i++)
                    {
                        guarded[i].Button.IsEnabled = view.Reasons[i] is null;
                        ToolTipService.SetToolTip(guarded[i].Button, view.Reasons[i]);
                        if (guarded[i].Action == "exe") ToolTipService.SetToolTip(exeButtonHost, view.Reasons[i]);
                    }
                    for (int i = 0; i < steps.Count; i++)
                    {
                        bool enabled = view.StepReasons[i] is null;
                        steps[i].Host.IsEnabled = enabled; steps[i].Host.Opacity = enabled ? 1 : 0.4;
                        ToolTipService.SetToolTip(steps[i].Host, view.StepReasons[i]);
                    }
                    exe.Text = view.Exe; acf.Text = view.Acf; options.Text = service.LaunchOptions;
                    exeState.Text = view.Placeholder.Text;
                    exeState.Foreground = new SolidColorBrush(view.Placeholder.NonEmpty ? Microsoft.UI.Colors.Firebrick : ActualTheme == ElementTheme.Dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black);
                    acfState.Text = view.AcfState; applyAcf.Content = view.Exists ? "更新" : "应用";
                    tile.BorderBrush = new SolidColorBrush(view.Status.Ready ? Microsoft.UI.Colors.SeaGreen : Microsoft.UI.Colors.LightGray);
                    ToolTipService.SetToolTip(tile, view.Status.Message);
                    if (!view.Status.Ready) autoLinkAttempted = false;
                    else if (!autoLinkAttempted && !busy && !dialogs.Busy)
                    {
                        autoLinkAttempted = true;
                        try
                        {
                            if (await monitor.SetSteamLink(true, automatic: true)) ShowNotice("配置已就绪，已自动开启终末地 Steam 时长联动。", false);
                        }
                        catch (Exception ex) { ShowNotice("时长联动未能自动开启，可从右上角重试：" + ErrorMessage(ex), true); }
                    }
                }
                catch (Exception ex) { if (revision == refreshRevision) ShowNotice(ErrorMessage(ex), true); }
            } while (revision != refreshRevision);
        }
        finally { refreshing = false; }
    }
    private void ShowNotice(string message, bool error)
    {
        notice.Title = "";
        notice.Content = null;
        notice.Message = string.IsNullOrWhiteSpace(message) ? "操作失败，未返回详细信息。" : message;
        notice.Severity = error ? InfoBarSeverity.Error : InfoBarSeverity.Success; notice.IsOpen = true;
    }
    private async Task ShowSteamLink()
    {
        var config = monitor.ReadConfig();
        var snapshot = service.Snapshot();
        bool configured = await Task.Run(snapshot.Configured);
        var toggle = new ToggleSwitch { Header = "终末地 Steam 时长联动", OffContent = "关闭", OnContent = "开启", IsOn = config.SteamLinkEnabled, IsEnabled = config.SteamLinkEnabled || configured };
        var state = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        var body = new StackPanel { Spacing = 16, MaxWidth = 520 };
        body.Children.Add(toggle);
        body.Children.Add(new TextBlock { Text = "完整配置就绪后默认开启，手动关闭后会保留选择。联动会使用已保存的实际游戏路径并开启后台监测；其他入口启动游戏时只接管 Steam 计时，不打开或关闭官方启动器。", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "从 Steam 启动后最多等待 60 秒进入游戏，超时结束计时并保留启动器。稍后打开游戏，后台每 30 秒检测后会重新接管。", TextWrapping = TextWrapping.Wrap, FontSize = 13 });
        body.Children.Add(state);
        bool changing = false, checking = false, closed = false;
        async Task ReadState()
        {
            var selected = monitor.ReadConfig();
            var status = await monitor.Status();
            if (closed) return;
            state.Text = !configured ? "请先完成四步配置，并在 Steam 游戏属性中保存启动选项。"
                : !selected.SteamLinkEnabled ? "联动关闭，保留本地监测记录。"
                : !selected.Enabled ? "持续后台监测已关闭；重新开启时长联动可同时恢复后台。"
                : status?.SteamLinkState ?? status?.Error ?? "联动已开启，等待后台响应。";
        }
        toggle.Toggled += async (_, _) =>
        {
            if (changing) return;
            changing = true; toggle.IsEnabled = false;
            try { await monitor.SetSteamLink(toggle.IsOn); await ReadState(); }
            catch (Exception ex) { state.Text = ErrorMessage(ex); }
            finally
            {
                try { toggle.IsOn = monitor.ReadConfig().SteamLinkEnabled; }
                catch (Exception ex) { state.Text = ErrorMessage(ex); }
                toggle.IsEnabled = toggle.IsOn || configured; changing = false;
            }
        };
        var dialog = new ContentDialog { Title = "Steam 时长联动", Content = body, CloseButtonText = "关闭" };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) =>
        {
            if (changing || checking || closed) return;
            checking = true;
            try { await ReadState(); } catch (Exception ex) { if (!closed) state.Text = ErrorMessage(ex); }
            finally { checking = false; }
        };
        dialog.Closing += (_, args) => { if (changing) args.Cancel = true; };
        try { await ReadState(); timer.Start(); await dialogs.Show(dialog); }
        finally { closed = true; timer.Stop(); }
    }
    private static string ErrorMessage(Exception error)
    {
        var cause = error.GetBaseException();
        return string.IsNullOrWhiteSpace(cause.Message) ? $"{cause.GetType().Name}（0x{cause.HResult:X8}）：操作失败。" : cause.Message;
    }
    private int operationRevision;
    private readonly Dictionary<string, Task<bool>> versionChecks = new(StringComparer.OrdinalIgnoreCase);
    private async Task CheckVersion()
    {
        try
        {
            Pull();
            string library = service.Config.Library;
            if (!Path.IsPathFullyQualified(library)) return;
            if (!versionChecks.TryGetValue(library, out var work)) versionChecks[library] = work = ReadVersion(service.Snapshot(), library);
            if (!await work && versionChecks.TryGetValue(library, out var current) && ReferenceEquals(current, work)) versionChecks.Remove(library);
        }
        catch (Exception ex) { ShowNotice(ErrorMessage(ex), true); }
    }
    private async Task<bool> ReadVersion(SteamLaunch snapshot, string library)
    {
        int revision = operationRevision;
        try
        {
            await Task.Run(async () => { if (File.Exists(snapshot.AcfPath)) await snapshot.Fetch(false); });
            if (revision != operationRevision || !string.Equals(service.Config.Library, library, StringComparison.OrdinalIgnoreCase)) return false;
            service.UseVersion(snapshot); Refresh();
            return true;
        }
        catch (Exception ex)
        {
            if (form.Visibility == Visibility.Visible && revision == operationRevision && service.Config.Library == library) ShowNotice(ErrorMessage(ex), true);
            return false;
        }
    }
    private async Task Run(Func<Task> operation)
    {
        if (busy) return;
        using var scope = dialogs.Interaction();
        operationRevision++;
        busy = true; formHost.IsEnabled = back.IsEnabled = linkSettings.IsEnabled = false; notice.IsOpen = false;
        try { await operation(); }
        catch (Exception ex) { ShowNotice(ErrorMessage(ex), true); }
        finally { busy = false; formHost.IsEnabled = back.IsEnabled = linkSettings.IsEnabled = true; Refresh(); }
    }
    private Button Button(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 8, 12, 8) };
        button.Click += async (_, _) => await Run(action); return button;
    }
    private static StackPanel Buttons(params UIElement[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (var b in buttons) panel.Children.Add(b); return panel;
    }
    private static FrameworkElement Right(FrameworkElement control) { control.HorizontalAlignment = HorizontalAlignment.Right; return control; }
    private static Grid Row(string label, FrameworkElement control, bool actions = false) => Row(new TextBlock { Text = label }, control, actions);
    private static Grid Row(TextBlock label, FrameworkElement control, bool actions = false)
    {
        var grid = new Grid { ColumnSpacing = 16, MinHeight = 38 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 100 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = actions ? GridLength.Auto : new GridLength(2.5, GridUnitType.Star), MinWidth = actions ? 0 : 380 });
        label.VerticalAlignment = VerticalAlignment.Center; label.TextWrapping = TextWrapping.Wrap;
        control.VerticalAlignment = VerticalAlignment.Center;
        if (control is StackPanel) control.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(label); Grid.SetColumn(control, 1); grid.Children.Add(control); return grid;
    }
    private static Grid FieldActions(PathLabel field, params Button[] buttons)
    {
        var grid = new Grid { ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = field, Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(8) });
        var actions = Buttons(buttons); Grid.SetColumn(actions, 1); grid.Children.Add(actions); return grid;
    }
    private Grid PathInput(PathLabel field, bool directory)
    {
        return FieldActions(field, Button("浏览", async () => { string? selected = directory ? await dialogs.PickFolder() : await dialogs.Pick(".exe"); if (selected is not null) field.Text = await Task.Run(() => SteamLaunch.CanonicalPath(selected)); Pull(); }), Button("自动识别", async () =>
        {
            string hint = directory ? launcher.Text : field.Text;
            var found = await Task.Run(() => SteamLaunch.Detect(!directory, hint));
            if (found.Count == 0) throw new InvalidOperationException(directory
                ? "未找到国服 Endfield.exe。已检查官方启动器旁的游戏目录、注册表和常用安装位置；请确认游戏已安装，或点击浏览选择包含 Endfield.exe 的目录。"
                : "未找到官方 Launcher.exe。已检查注册表和常用鹰角安装位置；请确认官方启动器已安装，或点击浏览选择 Launcher.exe。");
            if (found.Count == 1) field.Text = found[0];
            else
            {
                var choice = new ComboBox { ItemsSource = found, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, MaxWidth = 500 };
                if (await dialogs.Show(new ContentDialog { Title = "选择安装路径", Content = choice, PrimaryButtonText = "选择", CloseButtonText = "取消" }) == ContentDialogResult.Primary) field.Text = (string)choice.SelectedItem;
            }
            Pull();
            ShowNotice((directory ? "已识别国服游戏目录：" : "已识别官方启动器：") + field.Text, false);
        }));
    }
    private StackPanel Card(string title, string? prerequisite = null)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var host = new ContentControl { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        if (prerequisite is not null) { host.IsEnabled = false; host.Opacity = 0.4; steps.Add((host, prerequisite)); }
        form.Children.Add(new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = host });
        return content;
    }
    private Button Guarded(string text, string action, Func<Task> operation)
    {
        var button = Button(text, async () => { Pull(); service.Require(action); await operation(); });
        button.IsEnabled = false; guarded.Add((button, action)); return button;
    }
    private static Task OpenFolder(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        while (directory is not null && !Directory.Exists(directory)) directory = Path.GetDirectoryName(directory);
        if (directory is null) throw new InvalidOperationException("找不到目标目录。");
        Process.Start(new ProcessStartInfo(directory) { UseShellExecute = true }); return Task.CompletedTask;
    }
    private static TextBlock CodeText(string text) => new() { Text = text, IsTextSelectionEnabled = true,
        TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 14, Margin = new Thickness(10, 3, 10, 3) };
    private async Task ViewAcf()
    {
        if (!File.Exists(service.AcfPath)) throw new InvalidOperationException("当前文件不存在，请先应用 ACF。");
        var dialog = new ContentDialog { Title = Path.GetFileName(service.AcfPath),
            Content = new ScrollViewer { Content = CodeText(File.ReadAllText(service.AcfPath)), HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, CloseButtonText = "关闭" };
        await dialogs.Show(dialog, expand: true);
    }
    private FrameworkElement Preview(SteamLaunch.Plan plan)
    {
        var content = new StackPanel { Spacing = 18 };
        var stroke = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
        foreach (var change in plan.Changes.Where(c => !SteamLaunch.Equal(c.Before, c.After)))
        {
            var file = new StackPanel { Spacing = 10 };
            file.Children.Add(new TextBlock { Text = change.Description + "\n" + change.Path, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Margin = new Thickness(12) });
            string Decode(byte[]? bytes) => bytes is null ? "（文件不存在）" : bytes.Length == 0 ? "（零字节空文件）" : Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
            string before = Decode(change.Before), after = Decode(change.After);
            var header = new Grid(); header.ColumnDefinitions.Add(new()); header.ColumnDefinitions.Add(new());
            void Header(int column, string label, string text)
            {
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Thickness(12, 0, 12, 8) };
                panel.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
                var copy = new Button { Content = "复制全文" }; copy.Click += (_, _) => Dialogs.Copy(text); panel.Children.Add(copy);
                Grid.SetColumn(panel, column); header.Children.Add(panel);
            }
            Header(0, "变更前 · 绿色", before); Header(1, "变更后 · 红色", after); file.Children.Add(header);
            var lines = new Grid(); lines.ColumnDefinitions.Add(new()); lines.ColumnDefinitions.Add(new());
            int row = 0;
            foreach (var line in SteamLaunch.CompareLines(before, after))
            {
                lines.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                void Cell(int column, string? text, bool changed)
                {
                    var border = new Border { Child = CodeText(text ?? ""), BorderBrush = stroke,
                        BorderThickness = new Thickness(column == 1 ? 1 : 0, 0, 0, 0),
                        Background = changed && text is not null ? new SolidColorBrush(column == 0 ? Windows.UI.Color.FromArgb(55, 40, 180, 80) : Windows.UI.Color.FromArgb(55, 230, 60, 60)) : null };
                    Grid.SetRow(border, row); Grid.SetColumn(border, column); lines.Children.Add(border);
                }
                Cell(0, line.Before, line.Changed); Cell(1, line.After, line.Changed); row++;
            }
            file.Children.Add(lines);
            content.Children.Add(new Border { Child = file, BorderBrush = stroke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(0, 0, 0, 10) });
        }
        return content;
    }
    private async Task<bool> Change(string action)
    {
        Pull(); service.Require(action);
        if (action == "exe" && service.Latest is null) await service.Fetch(false);
        var plan = service.Prepare(action);
        if (action == "exe")
        {
            await Task.Run(() => service.Apply(plan));
            ShowNotice("已生成空 EXE 文件：" + service.ExePath, false); return true;
        }
        if (string.IsNullOrEmpty(plan.Description)) { ShowNotice("配置已经一致，无需修改。", false); return true; }
        var text = Preview(plan);
        var dialog = new ContentDialog { Title = "应用配置 · 变更预览", Content = new ScrollViewer { Content = text }, PrimaryButtonText = "确认应用", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close };
        if (await dialogs.Show(dialog, expand: true) != ContentDialogResult.Primary) return false;
        await Task.Run(() => service.Apply(plan));
        ShowNotice("文件配置已应用。请复制启动选项并在 Steam 中手动填写。", false);
        return true;
    }
}
