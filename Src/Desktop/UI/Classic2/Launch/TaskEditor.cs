using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Classic2;

public static class TaskEditor
{
    private static Grid Pair(FrameworkElement left, FrameworkElement right, bool fixedLeft = false)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        var stretch = new GridLength(1, GridUnitType.Star);
        grid.ColumnDefinitions.Add(new() { Width = fixedLeft ? GridLength.Auto : stretch });
        grid.ColumnDefinitions.Add(new() { Width = fixedLeft ? stretch : GridLength.Auto });
        right.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    public static async Task<IReadOnlyList<LaunchTask>?> Edit(LaunchTask task, Dialogs dialogs, LaunchSession session, bool options = false, bool isNew = false)
    {
        var next = task.Clone();
        var name = new TextBox { Header = "任务名称", Text = next.Name, PlaceholderText = "留空使用文件名" };
        var path = new TextBox { Header = "启动文件", Text = next.Path, PlaceholderText = "程序、快捷方式或脚本" };
        var processes = new TextBox { Header = "监测进程", Text = string.Join("; ", next.ProcessNames), PlaceholderText = "多个进程用分号分隔，不区分大小写" };
        var reset = new TimePicker { Header = "每日重置时间（本地）", ClockIdentifier = "24HourClock", Time = TimeSpan.FromSeconds(next.ResetSeconds) };
        var args = new TextBox { Header = "启动参数", Text = next.Arguments, MaxLength = 16000 };
        var directory = new TextBox { Header = "工作目录", Text = next.WorkingDirectory, PlaceholderText = "留空使用启动文件所在目录" };
        var delay = new NumberBox { Header = "启动前等待（秒）", Value = next.DelaySeconds, Minimum = 0, Maximum = 3600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var timeout = new NumberBox { Header = "检测超时（秒）", Value = next.TimeoutSeconds, Minimum = 1, Maximum = 600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Visibility = Visibility.Collapsed };
        status.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            status.Visibility = string.IsNullOrEmpty(status.Text) ? Visibility.Collapsed : Visibility.Visible);
        var browse = new Button { Content = "浏览…" };
        var discover = new Button { Content = "启动并识别进程" };
        var cancelDiscovery = new Button { Content = "取消识别", Visibility = Visibility.Collapsed };
        var detect = new Button { Content = "检测已安装游戏", Visibility = isNew && !options ? Visibility.Visible : Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 14, Padding = new(0, 4, 8, 8) };
        var icon = new GameIcon { Path = path.Text };
        if (!options)
        {
            path.LostFocus += (_, _) => icon.Path = path.Text.Trim();
            panel.Children.Add(Pair(icon, name, true));
            panel.Children.Add(Pair(path, browse));
            var actions = new Grid();
            actions.Children.Add(discover);
            actions.Children.Add(cancelDiscovery);
            panel.Children.Add(Pair(processes, actions));
            panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["RowDivider"] });
        }
        var timings = new Grid { ColumnSpacing = 12, RowSpacing = 10 };
        timings.ColumnDefinitions.Add(new());
        timings.ColumnDefinitions.Add(new());
        timings.RowDefinitions.Add(new() { Height = GridLength.Auto });
        timings.RowDefinitions.Add(new() { Height = GridLength.Auto });
        timings.Children.Add(delay);
        timings.Children.Add(timeout);
        if (!options)
        {
            timings.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            timings.Children.Insert(0, reset);
            void Arrange(bool wide)
            {
                Grid.SetRow(delay, wide ? 0 : 1);
                Grid.SetRow(timeout, wide ? 0 : 1);
                Grid.SetColumn(delay, wide ? 1 : 0);
                Grid.SetColumn(timeout, wide ? 2 : 1);
                Grid.SetColumnSpan(reset, wide ? 1 : 2);
                timings.ColumnDefinitions[0].Width = wide ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
                timings.ColumnDefinitions[2].Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            }
            Arrange(false);
            timings.SizeChanged += (_, e) => Arrange(e.NewSize.Width >= 660);
        }
        else Grid.SetColumn(timeout, 1);
        panel.Children.Add(timings);
        var advanced = new StackPanel { Spacing = 12 };
        advanced.Children.Add(args);
        advanced.Children.Add(directory);
        var more = new Expander
        {
            Header = "高级选项 · 启动参数与工作目录", Content = advanced, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = options || args.Text.Length > 0 || directory.Text.Length > 0
        };
        panel.Children.Add(more);

        var title = options ? "启动选项" : isNew ? "添加任务" : "编辑任务";
        var heading = new TextBlock { Text = title, Style = (Style)Application.Current.Resources["PageTitleStyle"], VerticalAlignment = VerticalAlignment.Center };
        var form = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var body = new Grid { RowSpacing = 12 };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new());
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.Children.Add(Pair(heading, detect));
        Grid.SetRow(form, 1);
        body.Children.Add(form);
        Grid.SetRow(status, 2);
        body.Children.Add(status);
        var dialog = new ContentDialog
        {
            Content = body, PrimaryButtonText = isNew ? "添加" : "保存", CloseButtonText = "取消"
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dialog, title);
        bool detecting = false;
        IReadOnlyList<LaunchTask>? detectedSelection = null;
        using var detectionCancellation = new CancellationTokenSource();
        Task? detectionWork = null;
        var detectionLabel = new TextBlock { Text = "正在检测游戏…", TextWrapping = TextWrapping.Wrap };
        var detectedList = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 414, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        detectedList.ItemTemplate = (DataTemplate)Application.Current.Resources["DetectedTaskTemplate"];
        var detectionPanel = new Grid { RowSpacing = 12, Visibility = Visibility.Collapsed };
        detectionPanel.RowDefinitions.Add(new() { Height = GridLength.Auto });
        detectionPanel.RowDefinitions.Add(new());
        Grid.SetRow(detectedList, 1);
        Grid.SetRow(detectionPanel, 1);
        body.Children.Add(detectionPanel);
        detectionPanel.Children.Add(detectionLabel);
        detectionPanel.Children.Add(detectedList);
        void UpdateSelection()
        {
            int count = detectedList.SelectedItems.Count;
            dialog.IsPrimaryButtonEnabled = !detecting || count > 0;
            dialog.PrimaryButtonText = !detecting ? "添加" : count == 0 ? "添加所选" : $"添加所选 ({count})";
        }
        detectedList.SelectionChanged += (_, _) => { if (detecting) UpdateSelection(); };
        async Task Detect()
        {
            try
            {
                var found = await Task.Run(() => Recommendations.Detect(detectionCancellation.Token));
                if (detectionCancellation.IsCancellationRequested) return;
                var existing = session.Store.Tasks.Select(t => Path.GetFullPath(t.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                detectedList.ItemsSource = found.Where(t => !existing.Contains(t.Path))
                    .Select((task, index) => new TaskRow(task, index + 1)).ToList();
                detectionLabel.Text = detectedList.Items.Count == 0
                    ? "没有找到尚未加入任务库的游戏。可以返回手动添加，浏览选择启动文件。"
                    : $"找到 {detectedList.Items.Count} 款新游戏。勾选要加入今日队列的游戏，稍后可在任务库调整顺序。";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { detectionLabel.Text = ex.Message; }
        }
        void ToggleDetection()
        {
            detecting = !detecting;
            heading.Text = detecting ? "检测已安装游戏" : title;
            detect.Content = detecting ? "返回手动添加" : "检测已安装游戏";
            form.Visibility = detecting ? Visibility.Collapsed : Visibility.Visible;
            detectionPanel.Visibility = detecting ? Visibility.Visible : Visibility.Collapsed;
            status.Text = "";
            UpdateSelection();
            if (detecting && detectionWork is null) detectionWork = Detect();
        }
        detect.Click += (_, _) => ToggleDetection();
        CancellationTokenSource? cancellation = null; Task? discovery = null; bool accepted = false;
        browse.Click += async (_, _) =>
        {
            try
            {
                string? selected = await dialogs.Pick(".exe", ".lnk", ".bat", ".cmd", ".ps1");
                if (selected is null) return;
                path.Text = icon.Path = selected;
                if (string.IsNullOrWhiteSpace(name.Text)) name.Text = System.IO.Path.GetFileNameWithoutExtension(selected);
                if (selected.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) processes.Text = System.IO.Path.GetFileNameWithoutExtension(selected);
            }
            catch (Exception ex) { status.Text = ex.Message; }
        };
        cancelDiscovery.Click += (_, _) => cancellation?.Cancel();
        discover.Click += async (_, _) =>
        {
            cancellation = new(); detect.IsEnabled = browse.IsEnabled = dialog.IsPrimaryButtonEnabled = false;
            discover.Visibility = Visibility.Collapsed;
            cancelDiscovery.Visibility = Visibility.Visible;
            session.DiscoveryCancellation = cancellation;
            async Task Identify()
            {
                try
                {
                    status.Text = "正在识别进程…";
                    var names = await session.Monitor.DiscoverAsync(path.Text, args.Text, directory.Text, cancellation.Token);
                    if (names.Length > 0) processes.Text = string.Join("; ", names);
                    status.Text = names.Length == 0 ? "未识别到目标，请手动填写。" : "识别完成，请核对目标进程。";
                }
                catch (OperationCanceledException) { status.Text = "已取消识别。"; }
                catch (Exception ex) { status.Text = ex.Message; }
                finally
                {
                    detect.IsEnabled = browse.IsEnabled = dialog.IsPrimaryButtonEnabled = true;
                    discover.Visibility = Visibility.Visible;
                    cancelDiscovery.Visibility = Visibility.Collapsed;
                    session.DiscoveryCancellation = null;
                    cancellation.Dispose();
                    cancellation = null;
                }
            }
            discovery = Identify(); await discovery;
        };
        dialog.Closing += async (_, e) => { if (discovery is { IsCompleted: false }) { var deferral = e.GetDeferral(); cancellation?.Cancel(); await discovery; deferral.Complete(); } };
        dialog.Closing += async (_, e) => { detectionCancellation.Cancel(); if (detectionWork is { IsCompleted: false }) { var deferral = e.GetDeferral(); await detectionWork; deferral.Complete(); } };
        dialog.PrimaryButtonClick += (_, e) =>
        {
            if (detecting) { detectedSelection = detectedList.SelectedItems.Cast<TaskRow>().Select(row => row.Task).ToList(); e.Cancel = detectedSelection.Count == 0; return; }
            try
            {
                if (double.IsNaN(delay.Value) || double.IsNaN(timeout.Value) || delay.Value != Math.Floor(delay.Value) || timeout.Value != Math.Floor(timeout.Value)) throw new InvalidDataException("等待时间必须为整数。");
                next.Name = string.IsNullOrWhiteSpace(name.Text) ? System.IO.Path.GetFileNameWithoutExtension(path.Text) : name.Text;
                next.Path = path.Text; next.ProcessNames = processes.Text.Split([';', '；'], StringSplitOptions.RemoveEmptyEntries).ToList(); next.ResetSeconds = (int)reset.Time.TotalSeconds;
                next.Arguments = args.Text; next.WorkingDirectory = directory.Text; next.DelaySeconds = (int)delay.Value; next.TimeoutSeconds = (int)timeout.Value; next.Validate();
                if (next.ProcessNames.Count == 0) throw new InvalidDataException("请填写至少一个监测进程。");
                if (next.WorkingDirectory.Length > 0 && !Directory.Exists(next.WorkingDirectory)) more.IsExpanded = true;
                if (!File.Exists(next.Path)) throw new FileNotFoundException("启动文件不存在。");
                if (next.WorkingDirectory.Length > 0 && !Directory.Exists(next.WorkingDirectory)) throw new DirectoryNotFoundException("工作目录不存在。");
                accepted = true;
            }
            catch (Exception ex) { e.Cancel = true; status.Text = ex.Message; }
        };
        await dialogs.Show(dialog, preferredWidth: options ? 680 : 820);
        return detectedSelection is { Count: > 0 } ? detectedSelection : accepted ? new[] { next } : null;
    }
}
