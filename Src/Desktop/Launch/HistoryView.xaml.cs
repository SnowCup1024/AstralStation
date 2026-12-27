using AstralStation.Services;
using AstralStation.Monitoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace AstralStation.Launch;

public sealed partial class HistoryView : UserControl
{
    private readonly LaunchSession session;
    private readonly Dialogs dialogs;
    private readonly HistoryViewModel model;
    private DateTime month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private string? selected = DateTime.Today.ToString("yyyy-MM-dd");
    private List<string> available = [], loadErrors = [];
    private List<LaunchRecord> merged = [];
    private bool interacting;

    public HistoryView(LaunchSession session, Dialogs dialogs)
    {
        this.session = session;
        this.dialogs = dialogs;
        model = new(session.Store);
        InitializeComponent();
        previous.Click += (_, _) => MoveMonth(-1);
        next.Click += (_, _) => MoveMonth(1);
        for (int i = 0; i < 7; i++) calendar.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        SizeChanged += (_, _) =>
        {
            bool wide = ActualWidth >= 620;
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
        monthTitle.Text = month.ToString("yyyy年M月");
        var earliest = available.Count > 0 ? DateTime.ParseExact(available[0][..7] + "-01", "yyyy-MM-dd", null) : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        previous.IsEnabled = month > earliest;
        next.IsEnabled = month < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        calendar.Children.Clear(); calendar.RowDefinitions.Clear();
        int offset = ((int)month.DayOfWeek + 6) % 7, days = DateTime.DaysInMonth(month.Year, month.Month);
        int weeks = (offset + days + 6) / 7;
        for (int row = 0; row <= weeks; row++) calendar.RowDefinitions.Add(new() { Height = new(38) });
        string[] weekdays = ["一", "二", "三", "四", "五", "六", "日"];
        for (int i = 0; i < 7; i++) { var label = new TextBlock { Text = weekdays[i], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; calendar.Children.Add(label); Grid.SetColumn(label, i); }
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
            int cell = offset + day - 1; Grid.SetRow(button, cell / 7 + 1); Grid.SetColumn(button, cell % 7); calendar.Children.Add(button);
        }
    }
    public async void RefreshIfNeeded(bool force = false)
    {
        if (interacting) return;
        try
        {
            var snapshot = await model.RefreshAsync(force);
            if (snapshot is null) return;
            available = snapshot.Dates;
            merged = snapshot.Records;
            loadErrors = snapshot.Errors;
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
                row.Children.Add(icon); row.Children.Add(panel); Grid.SetColumn(panel, 1);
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
