using AstralStation.Launch;
using AstralStation.Services;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace AstralStation.Classic2;

public sealed partial class HistoryView : UserControl
{
    private readonly LaunchSession session;
    private readonly Dialogs dialogs;
    private readonly HistoryViewModel model;
    private bool interacting;

    public HistoryView(LaunchSession session, Dialogs dialogs)
    {
        this.session = session;
        this.dialogs = dialogs;
        model = new(session.Store);
        InitializeComponent();
        today.Click += (_, _) =>
        {
            var now = DateTime.Today;
            model.Move((now.Year - model.Month.Year) * 12 + now.Month - model.Month.Month);
            RefreshIfNeeded(true);
        };
        previous.Click += (_, _) => MoveMonth(-1);
        next.Click += (_, _) => MoveMonth(1);
        for (int i = 0; i < 7; i++) calendar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        content.SizeChanged += (_, _) =>
        {
            bool wide = content.ActualWidth >= 660;
            // Keep the six-week grid and totals header outside the scrolling game list.
            double height = wide ? content.ActualHeight : content.ActualHeight * .61;
            leftCard.MaxHeight = height;
            monthDays.MaxHeight = Math.Max(100, height - (wide ? 182 : 82));
            monthPanel.ColumnDefinitions[1].Width = wide ? new(0) : new(1, GridUnitType.Star);
            monthPanel.ColumnSpacing = wide ? 0 : 12;
            Grid.SetColumn(gameTotals, wide ? 0 : 1);
            Grid.SetRow(gameTotals, wide ? 1 : 0);
            gameTotals.BorderThickness = wide ? new(0, 1, 0, 0) : new(1, 0, 0, 0);
            gameTotals.Margin = wide ? new(0, 8, 0, 0) : new(0);
            gameTotals.Padding = wide ? new(0, 8, 0, 0) : new(12, 0, 0, 0);
            gameTotals.MaxHeight = Math.Max(0, height - 36);
            Grid.SetRowSpan(leftCard, wide ? 2 : 1);
            content.ColumnDefinitions[0].Width = wide ? new(308) : new(1, GridUnitType.Star);
            content.ColumnDefinitions[1].Width = wide ? new(1, GridUnitType.Star) : new(0);
            Grid.SetColumn(detailCard, wide ? 1 : 0); Grid.SetRow(detailCard, wide ? 0 : 1); Grid.SetRowSpan(detailCard, wide ? 2 : 1);
        };
        records.RightTapped += RecordMenu;
        records.SelectionChanged += (_, _) => recordActions.IsEnabled = records.SelectedItem is ListViewItem;
        recordActions.Click += (_, _) =>
        {
            if (records.SelectedItem is ListViewItem { Tag: LaunchRecord record }) Menu(recordActions, record);
        };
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
        monthTitle.Text = model.Month.ToString("yyyy年M月");
        previous.IsEnabled = model.Month > model.Snapshot.Earliest;
        next.IsEnabled = model.Month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        calendar.Children.Clear(); calendar.RowDefinitions.Clear();
        int offset = ((int)model.Month.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(model.Month.Year, model.Month.Month);
        int weeks = (offset + days + 6) / 7;
        for (int row = 0; row <= weeks; row++) calendar.RowDefinitions.Add(new() { Height = new(38) });
        string[] weekdays = ["一", "二", "三", "四", "五", "六", "日"];
        for (int i = 0; i < 7; i++) { var label = new TextBlock { Text = weekdays[i], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; calendar.Children.Add(label); Grid.SetColumn(label, i); }
        var blue = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 65, 105, 193));
        var white = new SolidColorBrush(Microsoft.UI.Colors.White);
        for (int day = 1; day <= days; day++)
        {
            string key = model.Month.AddDays(day - 1).ToString("yyyy-MM-dd");
            bool hasRecord = model.Snapshot.Dates.BinarySearch(key, StringComparer.Ordinal) >= 0;
            bool isToday = key == DateTime.Today.ToString("yyyy-MM-dd");
            var button = new ToggleButton
            {
                Tag = key, IsChecked = key == model.Selected, Content = day.ToString(), Padding = new(0),
                Width = 35, Height = 35, MinWidth = 0, MinHeight = 0, CornerRadius = new(18),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = hasRecord || isToday, BorderThickness = new(hasRecord ? 1.5 : 0),
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent)
            };
            if (hasRecord || isToday)
            {
                button.BorderBrush = blue;
                foreach (var state in new[] { "Checked", "CheckedPointerOver", "CheckedPressed" })
                {
                    button.Resources["ToggleButtonBackground" + state] = blue;
                    button.Resources["ToggleButtonBorderBrush" + state] = blue;
                    button.Resources["ToggleButtonForeground" + state] = white;
                }
            }
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button,
                key + (isToday ? " 今天" : "") + (hasRecord ? " 有运行记录" : ""));
            button.Click += (_, _) =>
            {
                model.Selected = key;
                foreach (var date in calendar.Children.OfType<ToggleButton>()) date.IsChecked = (string)date.Tag == model.Selected;
                RenderRecords();
            };
            int cell = offset + day - 1; Grid.SetRow(button, cell / 7 + 1); Grid.SetColumn(button, cell % 7); calendar.Children.Add(button);
        }
    }
    public async void RefreshIfNeeded(bool force = false)
    {
        if (interacting) return;
        try
        {
            var requested = model.Month;
            var snapshot = await model.RefreshAsync(requested, force);
            if (requested != model.Month) { RefreshIfNeeded(true); return; }
            if (snapshot is null) return;
            RenderMonth(); RenderRecords();
        }
        catch (Exception ex) { notice.Text = ex.Message; notice.Visibility = Visibility.Visible; }
    }
    private void MoveMonth(int direction)
    {
        model.Move(direction);
        previous.IsEnabled = next.IsEnabled = false;
        RefreshIfNeeded(true);
    }
    private void RenderTotals(LaunchRecord[] day)
    {
        foreach (var (game, duration, incomplete) in CalendarMerger.SummarizeGames(day))
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new());
            row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var name = new TextBlock { Text = game.Name, MaxLines = 1, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTipService.SetToolTip(name, game.Name + "\n" + game.Path);
            var time = new TextBlock
            {
                Text = HistoryText.Total(duration, incomplete),
                Style = (Style)Application.Current.Resources["SupportingText"]
            };
            Grid.SetColumn(time, 1);
            row.Children.Add(name);
            row.Children.Add(time);
            totalRows.Children.Add(row);
        }
        gameTotals.Visibility = totalRows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderRecords()
    {
        string? selectedId = (records.SelectedItem as ListViewItem)?.Tag is LaunchRecord old ? old.Id : null;
        records.Items.Clear(); dateTitle.Text = model.Selected is null ? "运行记录" : DateTime.ParseExact(model.Selected, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("M月d日 dddd");
        dayTotal.Text = "";
        totalRows.Children.Clear();
        gameTotals.Visibility = Visibility.Collapsed;
        empty.Text = model.Selected is null ? "本月没有运行记录。" : model.Selected == DateTime.Today.ToString("yyyy-MM-dd") ? "今日没有运行记录。" : "当天没有运行记录。";
        empty.Visibility = model.Selected is null ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            notice.Text = model.Snapshot.Errors.Count == 0 ? "" : "部分记录无法读取：\n" + string.Join("\n", model.Snapshot.Errors.Distinct());
            notice.Visibility = model.Snapshot.Errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (model.Selected is null) return;
            var day = model.Snapshot.Records.Where(r => r.Date == model.Selected).ToArray();
            RenderTotals(day);
            var (_, duration, incomplete) = CalendarMerger.Summarize(day);
            dayTotal.Text = HistoryText.Total(duration, incomplete);
            foreach (var record in day)
            {
                var text = new HistoryText(record);
                var item = new ListViewItem
                {
                    Content = text, Tag = record, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    ContentTemplate = (DataTemplate)Resources["RunEntry"]
                };
                var description = string.Join("，", new[] { text.Name, text.CalendarTime, text.DurationText, text.Path }
                    .Where(part => part.Length > 0));
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, description);
                records.Items.Add(item);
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
        foreach (var (label, shortcut) in new[] { ("复制完整记录", "Ctrl+C"), ("复制路径", "Ctrl+Shift+C"), ("打开所在目录", "Enter") })
        {
            var item = new MenuFlyoutItem { Text = label, KeyboardAcceleratorTextOverride = shortcut };
            item.Click += async (_, _) =>
            {
                try
                {
                    if (label == "打开所在目录") DesktopHost.OpenFolder(record.Path);
                    else Dialogs.Copy(label == "复制路径" ? record.Path : new HistoryText(record).CopyText);
                }
                catch (Exception ex) { await dialogs.Error(ex.Message); }
            };
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) => { interacting = true; scope = session.Interaction(); }; menu.Closed += (_, _) => { scope?.Dispose(); interacting = false; }; menu.ShowAt(target);
    }
}
