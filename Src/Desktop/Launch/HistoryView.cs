using AstralStation.Services;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace AstralStation.Launch;

public sealed class HistoryView : Grid
{
    private readonly LaunchSession session;
    private readonly Dialogs dialogs;
    private readonly Grid content = new() { ColumnSpacing = 16, RowSpacing = 16 };
    private readonly Grid calendar = new() { ColumnSpacing = 1, RowSpacing = 1 };
    private readonly TextBlock monthTitle = new() { FontSize = 17, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button previous = new() { Content = new FontIcon { Glyph = "\uE76B", FontSize = 14 }, Padding = new(10) };
    private readonly Button next = new() { Content = new FontIcon { Glyph = "\uE76C", FontSize = 14 }, Padding = new(10) };
    private DateTime month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private readonly TextBlock dateTitle = new() { FontSize = 19, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
    private readonly TextBlock empty = new() { Text = "选择有标记的日期，查看当天的运行记录。", TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260 };
    private readonly TextBlock notice = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly ListView records = new() { SelectionMode = ListViewSelectionMode.Single, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private List<string> available = [];
    private List<LaunchRecord> merged = [];
    private readonly Dictionary<string, (string Stamp, List<LaunchRecord> Records, List<string> Errors)> dateCache = [];
    private string? selected;
    private int revision = -1;
    private long monitorRevision = -1;
    private long monitorConfigRevision = -1;
    private List<string> loadErrors = [];
    private DateTime lastDay;
    private bool interacting;
    public HistoryView(LaunchSession session, Dialogs dialogs)
    {
        this.session = session; this.dialogs = dialogs;
        RowDefinitions.Add(new() { Height = GridLength.Auto });
        RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) }); RowSpacing = 0;
        Children.Add(notice); Children.Add(content); SetRow(content, 1);
        content.ColumnDefinitions.Add(new() { Width = new(308) });
        content.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new() { Height = GridLength.Auto });
        content.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        var left = new StackPanel { Spacing = 14 };
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); header.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        header.Children.Add(monthTitle); header.Children.Add(previous); header.Children.Add(next);
        SetColumn(previous, 1); SetColumn(next, 2);
        ToolTipService.SetToolTip(previous, "上一月"); ToolTipService.SetToolTip(next, "下一月");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(previous, "上一月");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(next, "下一月");
        previous.Click += (_, _) => MoveMonth(-1); next.Click += (_, _) => MoveMonth(1);
        left.Children.Add(header); left.Children.Add(calendar);
        for (int i = 0; i < 7; i++) calendar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        var leftCard = new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
        content.Children.Add(leftCard); SetRowSpan(leftCard, 2);
        var detail = new Grid { RowSpacing = 14 };
        detail.RowDefinitions.Add(new() { Height = GridLength.Auto }); detail.RowDefinitions.Add(new() { Height = new(1, GridUnitType.Star) });
        detail.Children.Add(dateTitle); detail.Children.Add(records); SetRow(records, 1); detail.Children.Add(empty); SetRow(empty, 1);
        var detailCard = new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = detail };
        content.Children.Add(detailCard); SetColumn(detailCard, 1); SetRowSpan(detailCard, 2);
        SizeChanged += (_, _) =>
        {
            bool wide = ActualWidth >= 620;
            SetRowSpan(leftCard, wide ? 2 : 1);
            content.ColumnDefinitions[0].Width = wide ? new(308) : new(1, GridUnitType.Star);
            content.ColumnDefinitions[1].Width = wide ? new(1, GridUnitType.Star) : new(0);
            SetColumn(detailCard, wide ? 1 : 0); SetRow(detailCard, wide ? 0 : 1); SetRowSpan(detailCard, wide ? 2 : 1);
        };
        records.RightTapped += RecordMenu;
        records.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { records.SelectedItem = null; e.Handled = true; return; }
            if (records.SelectedItem is not ListViewItem { Tag: LaunchRecord record }) return;
            try
            {
                if (e.Key == VirtualKey.C && LaunchPage.Ctrl) { Dialogs.Copy(LaunchPage.Shift ? record.Path : new HistoryText(record).CopyText); e.Handled = true; }
                if (e.Key == VirtualKey.Enter) { DesktopHost.OpenFolder(record.Path); e.Handled = true; }
                if (e.Key == VirtualKey.Application || (e.Key == VirtualKey.F10 && LaunchPage.Shift)) { Menu(records, record); e.Handled = true; }
            }
            catch (Exception ex) { await dialogs.Error(ex.Message); }
        };
    }
    private void RenderMonth()
    {
        monthTitle.Text = month.ToString("yyyy年M月");
        var earliest = available.Count > 0 ? DateTime.ParseExact(available[0][..7] + "-01", "yyyy-MM-dd", null) : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        previous.IsEnabled = month > earliest;
        next.IsEnabled = month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        calendar.Children.Clear(); calendar.RowDefinitions.Clear();
        int offset = ((int)month.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(month.Year, month.Month);
        int weeks = (offset + days + 6) / 7;
        for (int row = 0; row <= weeks; row++) calendar.RowDefinitions.Add(new() { Height = new(38) });
        string[] weekdays = ["一", "二", "三", "四", "五", "六", "日"];
        for (int i = 0; i < 7; i++) { var label = new TextBlock { Text = weekdays[i], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; calendar.Children.Add(label); SetColumn(label, i); }
        for (int day = 1; day <= days; day++)
        {
            string key = month.AddDays(day - 1).ToString("yyyy-MM-dd");
            // HistoryDates returns dates sorted with the same ordinal comparer.
            bool hasRecord = available.BinarySearch(key, StringComparer.Ordinal) >= 0;
            var button = new ToggleButton { Tag = key, IsChecked = key == selected, Content = day.ToString(), Padding = new(0), Width = 36, Height = 36, MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsEnabled = hasRecord || key == DateTime.Today.ToString("yyyy-MM-dd"), CornerRadius = new(18), BorderThickness = new(hasRecord ? 1.5 : 0) };
            button.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            // Selected dates keep the same fill and text through hover and press.
            foreach (string state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
            {
                button.Resources["ToggleButtonBackground" + state] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 62, 101, 185));
                button.Resources["ToggleButtonForeground" + state] = new SolidColorBrush(Microsoft.UI.Colors.White);
                button.Resources["ToggleButtonBorderBrush" + state] = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 62, 101, 185));
            }
            if (hasRecord) button.BorderBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 79, 117, 197));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, key);
            button.Click += (_, _) =>
            {
                selected = key;
                foreach (var date in calendar.Children.OfType<ToggleButton>()) date.IsChecked = (string)date.Tag == selected;
                RenderRecords();
            };
            int cell = offset + day - 1; SetRow(button, cell / 7 + 1); SetColumn(button, cell % 7); calendar.Children.Add(button);
        }
    }
    public void RefreshIfNeeded(bool force = false)
    {
        if (interacting) return;
        try
        {
            long currentMonitor = File.GetLastWriteTimeUtc(System.IO.Path.Combine(MonitorData.DirectoryAt(session.Store.Root), "active.json")).Ticks;
            long currentConfig = File.GetLastWriteTimeUtc(MonitorData.ConfigPath(session.Store.Root)).Ticks;
            if (!force && revision == session.Store.Revision && monitorRevision == currentMonitor && monitorConfigRevision == currentConfig && lastDay == DateTime.Today) return;
            var result = session.Store.HistoryDates();
            var dates = result.Dates.Concat(MonitorData.HistoryDates(session.Store.Root)).Distinct(StringComparer.Ordinal).Where(d => string.CompareOrdinal(d, DateTime.Today.ToString("yyyy-MM-dd")) <= 0).Order(StringComparer.Ordinal).ToList();
            loadErrors = result.Errors;
            MonitorConfig config = new();
            try { config = MonitorData.ReadConfig(session.Store.Root); } catch (Exception ex) { loadErrors.Add("监测清单：" + ex.Message); }
            var entries = new List<LaunchRecord>();
            foreach (string date in dates)
            {
                var day = ReadEntries(date, config, currentConfig); entries.AddRange(day.Records); loadErrors.AddRange(day.Errors);
            }
            foreach (string removed in dateCache.Keys.Except(dates).ToArray()) dateCache.Remove(removed);
            // Queue records may point to a shortcut. Link them through the existing queue ID
            // to the actual observed EXE, without guessing identity from a game's display name.
            foreach (var record in entries.Where(r => r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
            {
                var task = MonitorClient.MatchQueue(session.Store.Tasks, record.Path, record.Name, [System.IO.Path.GetFileNameWithoutExtension(record.Path)]);
                if (task is not null) record.GameKey = "queue:" + task.Id;
            }
            var queuePaths = entries.Where(e => e.GameKey.StartsWith("queue:", StringComparison.Ordinal))
                .GroupBy(e => e.GameKey).ToDictionary(g => g.Key, g => g.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
            foreach (var record in entries.Where(r => !r.Id.StartsWith("monitor-", StringComparison.Ordinal)))
            {
                var task = session.Store.Tasks.FirstOrDefault(t => string.Equals(t.Path, record.Path, StringComparison.OrdinalIgnoreCase) && t.Name == record.Name);
                record.GameKey = task is not null && queuePaths.TryGetValue("queue:" + task.Id, out var paths) && paths.Length == 1 ? paths[0] : "";
            }
            foreach (var record in entries.Where(e => e.GameKey.StartsWith("queue:", StringComparison.Ordinal))) record.GameKey = record.Path;
            string activeFile = System.IO.Path.Combine(MonitorData.DirectoryAt(session.Store.Root), "active.json");
            if (File.Exists(activeFile))
                try
                {
                    var active = MonitorData.Read<List<MonitorRecord>>(activeFile).ToDictionary(r => "monitor-" + r.Id);
                    foreach (var record in entries)
                        if (active.TryGetValue(record.Id, out var running)) record.LastObservedAt = running.LastSeenAt.LocalDateTime;
                }
                catch (Exception ex) { loadErrors.Add("后台检查点：" + ex.Message); }
            merged = CalendarMerger.Merge(entries);
            available = merged.Select(r => r.Date).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            if (revision < 0)
            {
                selected = DateTime.Today.ToString("yyyy-MM-dd");
                month = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            }
            revision = session.Store.Revision; monitorRevision = currentMonitor; monitorConfigRevision = currentConfig; lastDay = DateTime.Today;
            RenderMonth(); RenderRecords();
        }
        catch (Exception ex) { notice.Text = ex.Message; notice.Visibility = Visibility.Visible; }
    }
    private void MoveMonth(int direction)
    {
        month = month.AddMonths(direction);
        selected = month.Year == DateTime.Today.Year && month.Month == DateTime.Today.Month
            ? DateTime.Today.ToString("yyyy-MM-dd")
            : available.LastOrDefault(d => d.StartsWith(month.ToString("yyyy-MM")));
        RenderMonth(); RenderRecords();
    }
    private (string Stamp, List<LaunchRecord> Records, List<string> Errors) ReadEntries(string date, MonitorConfig config, long configRevision)
    {
        string queue = session.Store.FileAt($"History/{date}.json");
        string folder = System.IO.Path.Combine(MonitorData.DirectoryAt(session.Store.Root), "History", date);
        var files = new[] { queue }.Concat(Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.json").Order(StringComparer.Ordinal) : []);
        string stamp = configRevision + "|" + string.Join('|', files.Select(file => { var info = new FileInfo(file); return file + ":" + (info.Exists ? $"{info.LastWriteTimeUtc.Ticks}:{info.Length}" : "missing"); }));
        if (dateCache.TryGetValue(date, out var cached) && cached.Stamp == stamp && cached.Errors.Count == 0)
            return (cached.Stamp, cached.Records.Select(Clone).ToList(), cached.Errors);
        var entries = new List<LaunchRecord>(); var errors = new List<string>();
        try { entries.AddRange(session.Store.Records(date)); } catch (Exception ex) { errors.Add(date + " 启动队列：" + ex.Message); }
        try
        {
            var result = MonitorData.Records(session.Store.Root, date); errors.AddRange(result.Errors.Select(e => date + " 后台监测：" + e));
            foreach (var record in result.Records)
            {
                var selected = config.Games.FirstOrDefault(g => g.Id == record.Game.Id)
                    ?? config.Games.FirstOrDefault(g => string.Equals(g.Path, record.Game.Path, StringComparison.OrdinalIgnoreCase));
                int reset = record.ResetSeconds ?? selected?.ResetSeconds ?? record.Game.ResetSeconds;
                entries.Add(new LaunchRecord
                {
                    Id = "monitor-" + record.Id, Name = record.Game.Name, Path = record.Game.Path, Date = MonitorData.Cycle(record.StartedAt, reset), ResetSeconds = reset,
                    Time = record.StartedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"), EndTime = record.EndedAt?.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
                    Source = record.Game.FromQueue ? "进程监测 · 今日队列" : "进程监测", GameKey = record.Game.FromQueue ? "queue:" + record.Game.QueueTaskId : "",
                    LastObservedAt = record.LastSeenAt.LocalDateTime, Note = record.EndedAt is null ? "运行中" : record.EndReason == "进程退出" ? "" : record.EndReason
                });
            }
        }
        catch (Exception ex) { errors.Add(date + " 后台监测：" + ex.Message); }
        dateCache[date] = (stamp, entries.Select(Clone).ToList(), errors);
        return (stamp, entries, errors);
    }
    private static LaunchRecord Clone(LaunchRecord record) => new()
    {
        Id = record.Id, Name = record.Name, Path = record.Path, Date = record.Date, Time = record.Time, EndTime = record.EndTime,
        Source = record.Source, Note = record.Note, ResetSeconds = record.ResetSeconds, GameKey = record.GameKey, LastObservedAt = record.LastObservedAt
    };
    private void RenderRecords()
    {
        string? selectedId = (records.SelectedItem as ListViewItem)?.Tag is LaunchRecord old ? old.Id : null;
        records.Items.Clear(); dateTitle.Text = selected is null ? "运行记录" : selected + " · 运行记录";
        empty.Text = selected is null ? "本月没有运行记录。" : selected == DateTime.Today.ToString("yyyy-MM-dd") ? "今日没有运行记录。" : "当天没有运行记录。";
        empty.Visibility = selected is null ? Visibility.Visible : Visibility.Collapsed;
        if (selected is null) return;
        try
        {
            notice.Text = loadErrors.Count == 0 ? "" : "部分记录无法读取：\n" + string.Join("\n", loadErrors.Distinct());
            notice.Visibility = loadErrors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            foreach (var record in merged.Where(r => r.Date == selected))
            {
                var panel = new StackPanel { Spacing = 1 };
                panel.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(new TextBlock { Text = record.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                panel.Children.Add(new PathLabel { Text = record.Path }); panel.Children.Add(new TextBlock { Text = new HistoryText(record).Summary, FontSize = 13, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = record.Source + (record.Note.Length == 0 ? "" : " · " + record.Note), FontSize = 12, TextWrapping = TextWrapping.Wrap });
                var row = new Grid { ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new() { Width = new(52) }); row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
                var icon = new GameIcon { Path = record.Path };
                row.Children.Add(icon); row.Children.Add(panel); SetColumn(panel, 1);
                var item = new ListViewItem { Content = new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = row, Margin = new(0, 4, 0, 4) }, Tag = record, HorizontalContentAlignment = HorizontalAlignment.Stretch }; records.Items.Add(item);
                if (!string.IsNullOrEmpty(selectedId) && record.Id == selectedId) records.SelectedItem = item;
            }
            empty.Visibility = records.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { notice.Text = ex.Message; notice.Visibility = Visibility.Visible; }
    }
    private void RecordMenu(object sender, RightTappedRoutedEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not ListViewItem) element = VisualTreeHelper.GetParent(element);
        if (element is ListViewItem { Tag: LaunchRecord record } item) { records.SelectedItem = item; Menu(item, record); e.Handled = true; }
    }
    private void Menu(FrameworkElement target, LaunchRecord record)
    {
        var menu = new MenuFlyout(); IDisposable? scope = null;
        foreach (var label in new[] { "复制完整记录", "复制路径", "打开所在目录" })
        {
            var item = new MenuFlyoutItem { Text = label }; item.Click += async (_, _) => { try { if (label == "打开所在目录") DesktopHost.OpenFolder(record.Path); else Dialogs.Copy(label == "复制路径" ? record.Path : new HistoryText(record).CopyText); } catch (Exception ex) { await dialogs.Error(ex.Message); } }; menu.Items.Add(item);
        }
        menu.Opened += (_, _) => { interacting = true; scope = session.Interaction(); }; menu.Closed += (_, _) => { scope?.Dispose(); interacting = false; }; menu.ShowAt(target);
    }
}
