using AstralStation.Launch;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Services;

// A card in global settings; monitoring never creates launch tasks or executes a candidate.
public sealed class MonitorSettings : UserControl
{
    private readonly string root;
    private readonly Dialogs dialogs;
    private readonly MonitorClient client;
    private readonly StackPanel games = new() { Spacing = 8 };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly ToggleSwitch enabled = new() { Header = "持续后台监测", OffContent = "关闭", OnContent = "开启" };
    private bool busy, syncing;
    private DateTime displayedConfig;
    public MonitorSettings(string root, Dialogs dialogs, MonitorClient client)
    {
        this.root = root; this.dialogs = dialogs; this.client = client;
        var panel = new StackPanel { Spacing = 12 };
        Content = new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = panel };
        panel.Children.Add(new TextBlock { Text = "实时进程监测", Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        panel.Children.Add(new TextBlock { Text = "今日队列和已识别的推荐游戏会自动加入。后台开启时每 30 秒检测进程，记录进入运行日历；关闭主应用后继续记录。", FontSize = 13, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(enabled); panel.Children.Add(status);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = "手动添加" }; var recommend = new Button { Content = "推荐添加" }; var check = new Button { Content = "重新扫描并检查后台" };
        actions.Children.Add(add); actions.Children.Add(recommend); actions.Children.Add(check); panel.Children.Add(actions); panel.Children.Add(games);
        add.Click += async (_, _) => await Guard(() => Edit(null));
        recommend.Click += async (_, _) => await Guard(Recommend);
        check.Click += async (_, _) => await Guard(async () =>
        {
            client.SyncRecommendations(await client.FindRecommendations());
            client.RegisterLogin(); await client.EnsureStarted();
        });
        enabled.Toggled += async (_, _) => { if (!syncing) await Guard(() => client.SetEnabled(enabled.IsOn)); };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        bool checking = false;
        timer.Tick += async (_, _) =>
        {
            if (busy || syncing || checking || dialogs.Busy) return;
            checking = true;
            try
            {
                if (File.GetLastWriteTimeUtc(MonitorData.ConfigPath(root)) != displayedConfig) await Refresh();
                else await RefreshStatus(client.ReadConfig());
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { checking = false; }
        };
        Loaded += async (_, _) => { await Refresh(); if (IsLoaded) timer.Start(); };
        Unloaded += (_, _) => timer.Stop();
    }
    private async Task Guard(Func<Task> action)
    {
        if (busy || dialogs.Busy) return;
        busy = true; IsEnabled = false; using var scope = dialogs.Interaction();
        try { await action(); }
        catch (Exception ex) { await dialogs.Error(ex.Message); }
        finally { await Refresh(); IsEnabled = true; busy = false; }
    }
    private async Task Refresh()
    {
        syncing = true;
        try
        {
            displayedConfig = File.GetLastWriteTimeUtc(MonitorData.ConfigPath(root));
            var config = client.ReadConfig(); enabled.IsOn = config.Enabled; games.Children.Clear();
            if (config.Games.Count == 0) games.Children.Add(new TextBlock { Text = "尚未添加监测对象。可使用推荐添加或手动添加。", TextWrapping = TextWrapping.Wrap });
            foreach (var game in config.Games)
            {
                var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = game.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                text.Children.Add(new PathLabel { Text = game.Path.Length > 0 ? game.Path : "等待进程出现后识别实际 EXE 路径" });
                text.Children.Add(new TextBlock { Text = "进程：" + game.ProcessName + ".exe · 每日 " + game.ResetLabel + " 重置", FontSize = 13 });
                if (game.FromQueue) text.Children.Add(new TextBlock { Text = "来自今日队列 · 移出队列后停止自动监测", FontSize = 12 });
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new() { Width = new(40) }); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.Children.Add(new GameIcon { Path = game.Path, Width = 40, Height = 40 }); row.Children.Add(text); Grid.SetColumn(text, 1);
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                var edit = new Button { Content = "编辑" }; var remove = new Button { Content = "移除" };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(edit, "编辑监测 " + game.Name);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "移除监测 " + game.Name);
                edit.Click += async (_, _) => await Guard(() => Edit(game));
                remove.Click += async (_, _) => await Guard(async () =>
                {
                    if (!await dialogs.Confirm("移除监测", game.Path + "\n停止此项监测，保留历史记录和正在运行的游戏。")) return;
                    var next = client.ReadConfig(); next.Games.RemoveAll(g => g.Id == game.Id);
                    MonitorClient.ExcludeRecommendation(next, game.Path); MonitorData.SaveConfig(root, next);
                });
                if (!game.FromQueue) { buttons.Children.Add(edit); buttons.Children.Add(remove); }
                row.Children.Add(buttons); Grid.SetColumn(buttons, 2);
                games.Children.Add(row);
            }
            await RefreshStatus(config);
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { syncing = false; }
    }
    private async Task RefreshStatus(MonitorConfig config)
    {
        var state = await client.Status();
        status.Text = state is null ? config.Enabled ? "已启用，但后台未运行。可点击“重新扫描并检查后台”。" : "后台监测已关闭。清单保留，启用后开始记录。"
            : state.Error ?? $"后台独立运行中 · 正在监测 {state.ActiveCount} 个进程 · {state.UpdatedAt:HH:mm:ss} 检查";
    }
    private async Task Edit(MonitorGame? old)
    {
        var path = new TextBox { Header = "游戏 EXE 路径", Text = old?.Path ?? "", MinWidth = 420 };
        var process = new TextBox { Header = "进程名称", Text = old?.ProcessName ?? "", PlaceholderText = "不含目录，可省略 .exe" };
        var reset = new TimePicker { Header = "每日重置时间（本地）", ClockIdentifier = "24HourClock", Time = TimeSpan.FromSeconds(old?.ResetSeconds ?? 14400) };
        if (old is not null && client.QueueReset(old) is int linked) { reset.Time = TimeSpan.FromSeconds(linked); reset.IsEnabled = false; }
        var pick = new Button { Content = "选择 EXE 文件" }; var error = new TextBlock { TextWrapping = TextWrapping.Wrap };
        void SyncReset()
        {
            try
            {
                var candidate = new MonitorGame { Path = path.Text.Trim().Trim('"'), ProcessName = process.Text.Trim(), DisplayName = old?.DisplayName ?? "" };
                int? linkedReset = client.QueueReset(candidate);
                reset.IsEnabled = linkedReset is null;
                if (linkedReset is int seconds) reset.Time = TimeSpan.FromSeconds(seconds);
            }
            catch (Exception ex) { error.Text = ex.Message; }
        }
        path.LostFocus += (_, _) => SyncReset(); process.LostFocus += (_, _) => SyncReset();
        pick.Click += async (_, _) =>
        {
            try { var file = await dialogs.Pick(".exe"); if (file is not null) { path.Text = file; process.Text = Path.GetFileNameWithoutExtension(file); SyncReset(); } }
            catch (Exception ex) { error.Text = ex.Message; }
        };
        var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(path); panel.Children.Add(pick); panel.Children.Add(process); panel.Children.Add(reset); panel.Children.Add(error);
        panel.Children.Add(new TextBlock { Text = "同一游戏已在今日队列时，重置时间跟随队列任务，请在任务库修改。", FontSize = 13, TextWrapping = TextWrapping.Wrap });
        var dialog = new ContentDialog { Title = old is null ? "添加进程监测" : "编辑进程监测", Content = new ScrollViewer { Content = panel }, PrimaryButtonText = "保存", CloseButtonText = "取消" };
        MonitorGame? accepted = null;
        dialog.PrimaryButtonClick += (_, e) =>
        {
            try
            {
                var game = new MonitorGame { Path = path.Text.Trim().Trim('"'), ProcessName = process.Text, DisplayName = old?.DisplayName ?? "", ResetSeconds = (int)reset.Time.TotalSeconds };
                if (old is not null) game.Id = old.Id;
                if (string.IsNullOrWhiteSpace(game.ProcessName)) game.ProcessName = Path.GetFileNameWithoutExtension(game.Path);
                game.ResetSeconds = client.QueueReset(game) ?? game.ResetSeconds;
                game.Validate(); if (!File.Exists(game.Path)) throw new FileNotFoundException("游戏 EXE 文件不存在。");
                if (new FileInfo(game.Path).Length == 0) throw new InvalidDataException("不能监测空 EXE 占位文件，请选择实际游戏进程的文件。");
                if (MonitorData.ReadConfig(root).Games.Any(g => g.Id != game.Id && string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("这个 EXE 已在清单中。");
                accepted = game;
            }
            catch (Exception ex) { accepted = null; error.Text = ex.Message; e.Cancel = true; }
        };
        if (await dialogs.Show(dialog) != ContentDialogResult.Primary || accepted is null) return;
        var next = MonitorData.ReadConfig(root);
        if (old is not null && next.Games.RemoveAll(g => g.Id == old.Id) == 0) throw new InvalidDataException("监测清单已改变，请重新打开编辑。");
        if (old is not null && !string.Equals(old.Path, accepted.Path, StringComparison.OrdinalIgnoreCase)) MonitorClient.ExcludeRecommendation(next, old.Path);
        MonitorClient.IncludeRecommendation(next, accepted.Path);
        next.Games.Add(accepted); MonitorData.SaveConfig(root, next);
    }
    private async Task Recommend()
    {
        using var cancellation = new CancellationTokenSource();
        var label = new TextBlock { Text = "正在检测已安装游戏…", TextWrapping = TextWrapping.Wrap };
        var list = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 300, MinWidth = 420 };
        var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(label); panel.Children.Add(list);
        var dialog = new ContentDialog { Title = "推荐添加进程监测", Content = panel, PrimaryButtonText = "添加所选", CloseButtonText = "取消", IsPrimaryButtonEnabled = false };
        list.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = list.SelectedItems.Count > 0;
        async Task Detect()
        {
            try
            {
                var found = await client.FindRecommendations(cancellation.Token);
                if (cancellation.IsCancellationRequested) return;
                var config = MonitorData.ReadConfig(root);
                foreach (var task in found.Where(t => !config.Games.Any(g => string.Equals(g.Path, t.Path, StringComparison.OrdinalIgnoreCase))))
                {
                    var game = MonitorClient.RecommendedGame(task, client.RecommendedReset(task));
                    list.Items.Add(new ListViewItem { Content = new TextBlock { Text = task.Name + " · 每日 " + game.ResetLabel + " 重置\n" + task.Path, TextWrapping = TextWrapping.Wrap }, Tag = game });
                }
                label.Text = list.Items.Count == 0 ? "没有找到尚未加入的推荐游戏。" : "选择要加入监测的游戏；已移除的推荐也可以在这里重新添加。";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { label.Text = ex.Message; }
        }
        var work = Detect();
        dialog.Closing += async (_, args) => { cancellation.Cancel(); var deferral = args.GetDeferral(); try { await work; } finally { deferral.Complete(); } };
        if (await dialogs.Show(dialog) != ContentDialogResult.Primary) return;
        var next = MonitorData.ReadConfig(root);
        foreach (var game in list.SelectedItems.Cast<ListViewItem>().Select(i => (MonitorGame)i.Tag))
        {
            MonitorClient.IncludeRecommendation(next, game.Path);
            if (!next.Games.Any(g => string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase))) next.Games.Add(game);
        }
        MonitorData.SaveConfig(root, next);
    }
}
