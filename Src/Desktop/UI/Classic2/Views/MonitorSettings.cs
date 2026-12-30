using AstralStation.Services;
using AstralStation.Launch;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Classic2;

// A card in global settings; monitoring never creates launch tasks or executes a candidate.
public sealed class MonitorSettings : UserControl
{
    private readonly MonitorSettingsViewModel model;
    private readonly Dialogs dialogs;
    private readonly MonitorClient client;
    private readonly Expander inventory = new() { IsExpanded = true, Padding = new(16, 0, 16, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel games = new();
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = (double)Application.Current.Resources["CaptionSize"], IsTextSelectionEnabled = true };
    private readonly ToggleSwitch enabled = new() { OffContent = "按需", OnContent = "持续", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Right };
    private bool busy, syncing;
    private DateTime displayedConfig;
    private int statusRequest;
    public MonitorSettings(Dialogs dialogs, MonitorClient client)
    {
        model = new(client); this.dialogs = dialogs; this.client = client;
        var panel = new StackPanel { Spacing = 12 };
        Content = new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = panel };
        var header = new Grid { ColumnSpacing = 12 };
        header.ColumnDefinitions.Add(new());
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = "后台监测", Style = (Style)Application.Current.Resources["SectionTitleStyle"], VerticalAlignment = VerticalAlignment.Center });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(enabled, "持续后台监测");
        header.Children.Add(enabled);
        Grid.SetColumn(enabled, 1);
        panel.Children.Add(header);
        panel.Children.Add(status);
        panel.Children.Add(new TextBlock { Text = "持续监测会在退出主程序后继续记录。按需监测只记录队列发起的任务。今日队列和识别到的推荐游戏会自动加入清单。", Style = (Style)Application.Current.Resources["SupportingText"] });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var add = new Button { Content = "手动添加" };
        var recommend = new Button { Content = "推荐添加" };
        var check = new Button { Content = "重新扫描并检查后台" };
        actions.Children.Add(add);
        actions.Children.Add(recommend);
        actions.Children.Add(check);
        panel.SizeChanged += (_, e) => actions.Orientation = e.NewSize.Width < 460 ? Orientation.Vertical : Orientation.Horizontal;
        panel.Children.Add(actions);
        inventory.Content = games;
        panel.Children.Add(inventory);
        add.Click += async (_, _) => await Guard(() => Edit(null));
        recommend.Click += async (_, _) => await Guard(Recommend);
        check.Click += async (_, _) => await Guard(async () =>
        {
            await client.SyncRecommendations(await client.FindRecommendations());
            await client.EnsureStarted();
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
                if (model.LastWrite != displayedConfig) await Refresh();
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
        finally { IsEnabled = true; busy = false; }
        await Refresh();
    }
    private async Task Refresh()
    {
        try
        {
            displayedConfig = model.LastWrite;
            var config = client.ReadConfig();
            syncing = true;
            try { enabled.IsOn = config.Enabled; }
            finally { syncing = false; }
            games.Children.Clear();
            inventory.Header = $"监测清单 · {config.Games.Count}";
            if (config.Games.Count == 0) games.Children.Add(new TextBlock { Margin = new(0, 8, 0, 8), Text = "尚未添加监测对象。可使用推荐添加或手动添加。", TextWrapping = TextWrapping.Wrap });
            foreach (var game in config.Games)
            {
                if (games.Children.Count > 0) games.Children.Add(new Border { Style = (Style)Application.Current.Resources["RowDivider"] });
                games.Children.Add(GameRow(game));
            }
            await RefreshStatus(config);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private Grid GameRow(MonitorGame game)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new(0, 8, 0, 8) };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new());
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.Children.Add(new GameIcon { Path = game.Path });
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = game.Name, FontSize = (double)Application.Current.Resources["ItemTitleSize"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        text.Children.Add(new PathLabel { Text = game.Path.Length > 0 ? game.Path : "进程运行后自动识别 EXE 路径" });
        text.Children.Add(new TextBlock
        {
            Text = $"{game.ProcessName}.exe · 每日 {game.ResetLabel} 重置",
            Style = (Style)Application.Current.Resources["SupportingText"]
        });
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (game.FromQueue)
        {
            text.Children.Add(new TextBlock
            {
                Text = "来自今日队列。请在任务库编辑，移出队列后停止自动监测。",
                Style = (Style)Application.Current.Resources["SupportingText"]
            });
            return row;
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var edit = new Button { Content = "编辑" };
        var remove = new Button { Content = "移除" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(edit, "编辑监测 " + game.Name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "移除监测 " + game.Name);
        edit.Click += async (_, _) => await Guard(() => Edit(game));
        remove.Click += async (_, _) => await Guard(async () =>
        {
            if (await dialogs.Confirm("移除监测", game.Name + "\n" + game.Path + "\n停止此项监测，保留历史记录和正在运行的游戏。"))
                await model.Remove(game);
        });
        actions.Children.Add(edit);
        actions.Children.Add(remove);
        Grid.SetColumn(actions, 2);
        row.Children.Add(actions);
        return row;
    }

    private async Task RefreshStatus(MonitorConfig config)
    {
        // A previous poll can finish after a newer edit has refreshed the list.
        int request = ++statusRequest;
        var state = await client.Status();
        if (request == statusRequest) status.Text = MonitorSettingsViewModel.Describe(config, state);
    }
    private async Task Edit(MonitorGame? old)
    {
        var path = new TextBox { Header = "游戏 EXE 路径", Text = old?.Path ?? "" };
        var process = new TextBox { Header = "进程名称", Text = old?.ProcessName ?? "", PlaceholderText = "不含目录，可省略 .exe" };
        var reset = new TimePicker { Header = "每日重置时间（本地）", ClockIdentifier = "24HourClock", Time = TimeSpan.FromSeconds(old?.ResetSeconds ?? 14400) };
        var icon = new GameIcon { Path = path.Text };
        var pick = new Button { Content = "浏览…", VerticalAlignment = VerticalAlignment.Bottom };
        var hint = new TextBlock { Style = (Style)Application.Current.Resources["SupportingText"] };
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        void SyncReset()
        {
            try
            {
                var candidate = new MonitorGame { Path = path.Text.Trim().Trim('"'), ProcessName = process.Text.Trim(), DisplayName = old?.DisplayName ?? "" };
                icon.Path = candidate.Path;
                int? linkedReset = client.QueueReset(candidate);
                hint.Text = linkedReset.HasValue ? "重置时间跟随今日队列，请在任务库修改。" : "重置前的运行记录归入前一天。";
                reset.IsEnabled = linkedReset is null;
                if (linkedReset is int seconds) reset.Time = TimeSpan.FromSeconds(seconds);
            }
            catch (Exception ex) { error.Text = ex.Message; }
        }
        if (old is null) hint.Text = "重置前的运行记录归入前一天。";
        else SyncReset();
        path.LostFocus += (_, _) => SyncReset(); process.LostFocus += (_, _) => SyncReset();
        pick.Click += async (_, _) =>
        {
            try { var file = await dialogs.Pick(".exe"); if (file is not null) { path.Text = file; process.Text = Path.GetFileNameWithoutExtension(file); SyncReset(); } }
            catch (Exception ex) { error.Text = ex.Message; }
        };
        var panel = new StackPanel { Spacing = 14, Padding = new(0, 0, 8, 0) };
        var entry = new Grid { ColumnSpacing = 12 };
        entry.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        entry.ColumnDefinitions.Add(new());
        entry.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        entry.Children.Add(icon);
        entry.Children.Add(path);
        entry.Children.Add(pick);
        Grid.SetColumn(path, 1);
        Grid.SetColumn(pick, 2);
        panel.Children.Add(entry);
        panel.Children.Add(process);
        panel.Children.Add(reset);
        panel.Children.Add(hint);
        panel.Children.Add(error);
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
                if (client.ReadConfig().Games.Any(g => g.Id != game.Id && string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("这个 EXE 已在清单中。");
                accepted = game;
            }
            catch (Exception ex) { accepted = null; error.Text = ex.Message; e.Cancel = true; }
        };
        if (await dialogs.Show(dialog, preferredWidth: 720) != ContentDialogResult.Primary || accepted is null) return;
        await model.Save(old, accepted);
    }
    private async Task Recommend()
    {
        using var cancellation = new CancellationTokenSource();
        var label = new TextBlock { Text = "正在检测已安装游戏…", TextWrapping = TextWrapping.Wrap };
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Multiple,
            MaxHeight = 414,
            ItemTemplate = (DataTemplate)Application.Current.Resources["DetectedTaskTemplate"],
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        var panel = new StackPanel { Spacing = 12 }; panel.Children.Add(label); panel.Children.Add(list);
        var dialog = new ContentDialog { Title = "推荐添加进程监测", Content = panel, PrimaryButtonText = "添加所选", CloseButtonText = "取消", IsPrimaryButtonEnabled = false };
        list.SelectionChanged += (_, _) =>
        {
            int count = list.SelectedItems.Count;
            dialog.IsPrimaryButtonEnabled = count > 0;
            dialog.PrimaryButtonText = count > 0 ? $"添加所选 ({count})" : "添加所选";
        };
        async Task Detect()
        {
            try
            {
                var found = await client.FindRecommendations(cancellation.Token);
                if (cancellation.IsCancellationRequested) return;
                var config = client.ReadConfig();
                foreach (var task in found.Where(t => !config.Games.Any(g => string.Equals(g.Path, t.Path, StringComparison.OrdinalIgnoreCase))))
                {
                    var game = MonitorClient.RecommendedGame(task, client.RecommendedReset(task));
                    list.Items.Add(game);
                }
                label.Text = list.Items.Count == 0 ? "没有找到尚未加入的推荐游戏。" : $"找到 {list.Items.Count} 款游戏。勾选后只加入监测清单，不会创建启动任务。";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { label.Text = ex.Message; }
        }
        var work = Detect();
        dialog.Closing += async (_, args) => { cancellation.Cancel(); var deferral = args.GetDeferral(); try { await work; } finally { deferral.Complete(); } };
        if (await dialogs.Show(dialog, preferredWidth: 820) != ContentDialogResult.Primary) return;
        await model.Add(list.SelectedItems.Cast<MonitorGame>());
    }
}
