using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Modern;

public static class TaskEditor
{
    public static async Task<IReadOnlyList<LaunchTask>?> Edit(LaunchTask task, Dialogs dialogs, LaunchSession session, bool options = false, bool isNew = false)
    {
        var next = task.Clone();
        var name = new TextBox { Header = "任务名称", Text = next.Name };
        var path = new TextBox { Header = "启动文件", Text = next.Path, PlaceholderText = "程序、快捷方式或脚本" };
        var processes = new TextBox { Header = "监测进程", Text = string.Join("; ", next.ProcessNames), PlaceholderText = "多个进程用分号分隔，不区分大小写" };
        var reset = new TimePicker { Header = "每日重置时间（本地）", ClockIdentifier = "24HourClock", Time = TimeSpan.FromSeconds(next.ResetSeconds) };
        var args = new TextBox { Header = "启动参数", Text = next.Arguments, MaxLength = 16000 };
        var directory = new TextBox { Header = "工作目录", Text = next.WorkingDirectory, PlaceholderText = "留空使用启动文件所在目录" };
        var delay = new NumberBox { Header = "启动前等待（秒，0–3600）", Value = next.DelaySeconds, Minimum = 0, Maximum = 3600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var timeout = new NumberBox { Header = "进程检测超时（秒，1–600）", Value = next.TimeoutSeconds, Minimum = 1, Maximum = 600, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var browse = new Button { Content = "浏览" };
        var discover = new Button { Content = "启动并识别" };
        var cancelDiscovery = new Button { Content = "取消识别", Visibility = Visibility.Collapsed };
        var detect = new Button { Content = "自动检测游戏", Visibility = isNew && !options ? Visibility.Visible : Visibility.Collapsed };
        var panel = new StackPanel { Spacing = 14, Padding = new(0, 4, 8, 8) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(discover);
        actions.Children.Add(cancelDiscovery);
        if (!options)
        {
            var entry = new Grid { ColumnSpacing = 8 };
            entry.ColumnDefinitions.Add(new());
            entry.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            Grid.SetColumn(browse, 1);
            browse.VerticalAlignment = VerticalAlignment.Bottom;
            entry.Children.Add(path);
            entry.Children.Add(browse);
            panel.Children.Add(entry);
            panel.Children.Add(name);
            panel.Children.Add(processes);
            panel.Children.Add(actions);
            panel.Children.Add(reset);
        }
        var timings = new Grid { ColumnSpacing = 12 };
        timings.ColumnDefinitions.Add(new());
        timings.ColumnDefinitions.Add(new());
        delay.Header = "启动等待（秒）";
        timeout.Header = "检测超时（秒）";
        Grid.SetColumn(timeout, 1);
        timings.Children.Add(delay);
        timings.Children.Add(timeout);
        panel.Children.Add(timings);
        var advanced = new StackPanel { Spacing = 12 };
        advanced.Children.Add(args);
        advanced.Children.Add(directory);
        var more = new Expander
        {
            Header = "高级选项", Content = advanced, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = options || args.Text.Length > 0 || directory.Text.Length > 0
        };
        panel.Children.Add(more);
        var form = new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var body = new Grid { RowSpacing = 8, MaxWidth = 480 };
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.RowDefinitions.Add(new());
        body.RowDefinitions.Add(new() { Height = GridLength.Auto });
        body.Children.Add(detect);
        Grid.SetRow(form, 1);
        body.Children.Add(form);
        Grid.SetRow(status, 2);
        body.Children.Add(status);
        var dialog = new ContentDialog
        {
            Title = options ? "启动选项" : isNew ? "添加任务" : "编辑任务",
            Content = body, PrimaryButtonText = isNew ? "添加" : "保存", CloseButtonText = "取消"
        };
        bool detecting = false;
        IReadOnlyList<LaunchTask>? detectedSelection = null;
        using var detectionCancellation = new CancellationTokenSource();
        Task? detectionWork = null;
        var detectionLabel = new TextBlock { Text = "正在检测游戏…", TextWrapping = TextWrapping.Wrap };
        var detectedList = new ListView { SelectionMode = ListViewSelectionMode.Multiple, MaxHeight = 240, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        detectedList.ItemTemplate = (DataTemplate)Application.Current.Resources["DetectedTaskTemplate"];
        var detectionPanel = new StackPanel { Spacing = 12, Visibility = Visibility.Collapsed };
        Grid.SetRow(detectionPanel, 1);
        body.Children.Add(detectionPanel);
        detectionPanel.Children.Add(detectionLabel);
        detectionPanel.Children.Add(detectedList);
        detectedList.SelectionChanged += (_, _) => { if (detecting) dialog.IsPrimaryButtonEnabled = detectedList.SelectedItems.Count > 0; };
        async Task Detect()
        {
            try
            {
                var found = await Task.Run(() => Recommendations.Detect(detectionCancellation.Token));
                if (detectionCancellation.IsCancellationRequested) return;
                detectedList.ItemsSource = found.Where(t => !session.Store.Tasks.Any(old => string.Equals(System.IO.Path.GetFullPath(old.Path), t.Path, StringComparison.OrdinalIgnoreCase))).ToList();
                detectionLabel.Text = detectedList.Items.Count == 0 ? "未找到新游戏。" : "选择游戏，默认每日 04:00 重置。";
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { detectionLabel.Text = ex.Message; }
        }
        detect.Click += (_, _) =>
        {
            detecting = !detecting;
            detect.Content = detecting ? "手动添加" : "自动检测游戏";
            form.Visibility = detecting ? Visibility.Collapsed : Visibility.Visible;
            detectionPanel.Visibility = detecting ? Visibility.Visible : Visibility.Collapsed;
            status.Text = "";
            dialog.PrimaryButtonText = detecting ? "添加所选" : "添加";
            dialog.IsPrimaryButtonEnabled = !detecting || detectedList.SelectedItems.Count > 0;
            if (detecting && detectionWork is null) detectionWork = Detect();
        };
        CancellationTokenSource? cancellation = null; Task? discovery = null; bool accepted = false;
        browse.Click += async (_, _) => { try { string? selected = await dialogs.Pick(".exe", ".lnk", ".bat", ".cmd", ".ps1"); if (selected is null) return; path.Text = selected; if (string.IsNullOrWhiteSpace(name.Text)) name.Text = System.IO.Path.GetFileNameWithoutExtension(selected); if (selected.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) processes.Text = System.IO.Path.GetFileNameWithoutExtension(selected); } catch (Exception ex) { status.Text = ex.Message; } };
        cancelDiscovery.Click += (_, _) => cancellation?.Cancel();
        discover.Click += async (_, _) =>
        {
            cancellation = new(); detect.IsEnabled = discover.IsEnabled = browse.IsEnabled = dialog.IsPrimaryButtonEnabled = false; cancelDiscovery.Visibility = Visibility.Visible;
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
                finally { detect.IsEnabled = discover.IsEnabled = browse.IsEnabled = dialog.IsPrimaryButtonEnabled = true; cancelDiscovery.Visibility = Visibility.Collapsed; session.DiscoveryCancellation = null; cancellation.Dispose(); cancellation = null; }
            }
            discovery = Identify(); await discovery;
        };
        dialog.Closing += async (_, e) => { if (discovery is { IsCompleted: false }) { var deferral = e.GetDeferral(); cancellation?.Cancel(); await discovery; deferral.Complete(); } };
        dialog.Closing += async (_, e) => { detectionCancellation.Cancel(); if (detectionWork is { IsCompleted: false }) { var deferral = e.GetDeferral(); await detectionWork; deferral.Complete(); } };
        dialog.PrimaryButtonClick += (_, e) =>
        {
            if (detecting) { detectedSelection = detectedList.SelectedItems.Cast<LaunchTask>().ToList(); e.Cancel = detectedSelection.Count == 0; return; }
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
        await dialogs.Show(dialog); return detectedSelection is { Count: > 0 } ? detectedSelection : accepted ? new[] { next } : null;
    }
}
