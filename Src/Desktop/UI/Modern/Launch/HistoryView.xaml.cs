using AstralStation.Launch;
using AstralStation.Services;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace AstralStation.Modern;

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
        SizeChanged += (_, _) =>
        {
            bool wide = ActualWidth >= 660;
            leftCard.MaxHeight = wide ? double.PositiveInfinity : Math.Max(98, ActualHeight * .48);
            Grid.SetRowSpan(leftCard, wide ? 2 : 1);
            content.ColumnDefinitions[0].Width = wide ? new(308) : new(1, GridUnitType.Star);
            content.ColumnDefinitions[1].Width = wide ? new(1, GridUnitType.Star) : new(0);
            Grid.SetColumn(detailCard, wide ? 1 : 0); Grid.SetRow(detailCard, wide ? 0 : 1); Grid.SetRowSpan(detailCard, wide ? 2 : 1);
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
        monthTitle.Text = model.Month.ToString("yyyy年M月");
        previous.IsEnabled = model.Month > model.Snapshot.Earliest;
        next.IsEnabled = model.Month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        calendar.Children.Clear(); calendar.RowDefinitions.Clear();
        int offset = ((int)model.Month.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(model.Month.Year, model.Month.Month);
        int weeks = (offset + days + 6) / 7;
        for (int row = 0; row <= weeks; row++) calendar.RowDefinitions.Add(new() { Height = new(38) });
        string[] weekdays = ["一", "二", "三", "四", "五", "六", "日"];
        for (int i = 0; i < 7; i++) { var label = new TextBlock { Text = weekdays[i], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; calendar.Children.Add(label); Grid.SetColumn(label, i); }
        for (int day = 1; day <= days; day++)
        {
            string key = model.Month.AddDays(day - 1).ToString("yyyy-MM-dd");
            bool hasRecord = model.Snapshot.Dates.BinarySearch(key, StringComparer.Ordinal) >= 0;
            bool isToday = key == DateTime.Today.ToString("yyyy-MM-dd");
            var face = new Grid { Width = 28, Height = 34 };
            face.Children.Add(new TextBlock
            {
                Text = day.ToString(), HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = isToday ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal
            });
            if (hasRecord) face.Children.Add(new TextBlock
            {
                Text = "•", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new(0, 0, 0, -3)
            });
            var button = new ToggleButton
            {
                Tag = key, IsChecked = key == model.Selected, Content = face, Padding = new(0),
                MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
                IsEnabled = hasRecord || isToday, CornerRadius = new(6), BorderThickness = new(isToday ? 2 : 0)
            };
            if (isToday) button.BorderBrush = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
            if (!hasRecord && !isToday) button.Opacity = .62;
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
    private void RenderRecords()
    {
        string? selectedId = (records.SelectedItem as ListViewItem)?.Tag is LaunchRecord old ? old.Id : null;
        records.Items.Clear(); dateTitle.Text = model.Selected is null ? "运行记录" : DateTime.ParseExact(model.Selected, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("M月d日 dddd");
        dayTotal.Text = "";
        empty.Text = model.Selected is null ? "本月没有运行记录。" : model.Selected == DateTime.Today.ToString("yyyy-MM-dd") ? "今日没有运行记录。" : "当天没有运行记录。";
        empty.Visibility = model.Selected is null ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            notice.Text = model.Snapshot.Errors.Count == 0 ? "" : "部分记录无法读取：\n" + string.Join("\n", model.Snapshot.Errors.Distinct());
            notice.Visibility = model.Snapshot.Errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (model.Selected is null) return;
            var day = model.Snapshot.Records.Where(r => r.Date == model.Selected).ToArray();
            var (games, duration, incomplete) = CalendarMerger.Summarize(day);
            if (day.Length > 0)
                dayTotal.Text = $"{games} 款游戏" + (duration.HasValue ? $" · 各游戏累计 {HistoryText.FormatDuration(duration.Value)}" : "")
                    + (incomplete ? " · 部分时长未知" : "");
            foreach (var record in day)
            {
                var text = new HistoryText(record);
                var panel = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                panel.Children.Add(new TextBlock { Text = record.Name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis });
                panel.Children.Add(new TextBlock { Text = text.Range, Style = (Style)Application.Current.Resources["SupportingText"] });
                if (record.Note.Length > 0)
                    panel.Children.Add(new TextBlock { Text = record.Note, FontSize = 13, TextWrapping = TextWrapping.Wrap });
                var row = new Grid { ColumnSpacing = 12, Padding = new(0, 10, 0, 10) };
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new());
                row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
                var icon = new GameIcon { Path = record.Path, Width = 38, Height = 38 };
                var elapsed = new TextBlock { Text = record.ObservedDuration is TimeSpan time ? HistoryText.FormatDuration(time) : "—",
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                row.Children.Add(icon);
                row.Children.Add(panel);
                row.Children.Add(elapsed);
                Grid.SetColumn(panel, 1);
                Grid.SetColumn(elapsed, 2);
                var item = new ListViewItem { Content = row, Tag = record, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                ToolTipService.SetToolTip(item, text.CopyText);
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
        foreach (var label in new[] { "复制完整记录", "复制路径", "打开所在目录" })
        {
            var item = new MenuFlyoutItem { Text = label }; item.Click += async (_, _) => { try { if (label == "打开所在目录") DesktopHost.OpenFolder(record.Path); else Dialogs.Copy(label == "复制路径" ? record.Path : new HistoryText(record).CopyText); } catch (Exception ex) { await dialogs.Error(ex.Message); } }; menu.Items.Add(item);
        }
        menu.Opened += (_, _) => { interacting = true; scope = session.Interaction(); }; menu.Closed += (_, _) => { scope?.Dispose(); interacting = false; }; menu.ShowAt(target);
    }
}
