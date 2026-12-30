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
                if (e.Key == VirtualKey.C && LaunchPage.Ctrl) { Dialogs.Copy(LaunchPage.Shift ? record.Path : new HistoryText(record, "，").CopyText); e.Handled = true; }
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
            var button = new ToggleButton { Tag = key, IsChecked = key == model.Selected, Content = day.ToString(), Padding = new(0), Width = 36, Height = 36, MinWidth = 0, MinHeight = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsEnabled = hasRecord || key == DateTime.Today.ToString("yyyy-MM-dd"), CornerRadius = new(18), BorderThickness = new(hasRecord ? 1.5 : 0) };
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
        records.Items.Clear(); dateTitle.Text = model.Selected is null ? "运行记录" : model.Selected + " 运行记录";
        empty.Text = model.Selected is null ? "本月没有运行记录。" : model.Selected == DateTime.Today.ToString("yyyy-MM-dd") ? "今日没有运行记录。" : "当天没有运行记录。";
        empty.Visibility = model.Selected is null ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            notice.Text = model.Snapshot.Errors.Count == 0 ? "" : "部分记录无法读取：\n" + string.Join("\n", model.Snapshot.Errors.Distinct());
            notice.Visibility = model.Snapshot.Errors.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (model.Selected is null) return;
            foreach (var record in model.Snapshot.Records.Where(r => r.Date == model.Selected))
            {
                var text = new HistoryText(record, "，");
                var panel = new StackPanel { Spacing = 1 };
                panel.VerticalAlignment = VerticalAlignment.Center;
                panel.Children.Add(new TextBlock { Text = Recommendations.DisplayTitle(record.Name), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
                panel.Children.Add(new PathLabel { Text = record.Path }); panel.Children.Add(new TextBlock { Text = text.Summary, FontSize = 13, TextWrapping = TextWrapping.Wrap });
                panel.Children.Add(new TextBlock { Text = text.Source + (text.Note.Length == 0 ? "" : "，" + text.Note), FontSize = 12, TextWrapping = TextWrapping.Wrap });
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
            var item = new MenuFlyoutItem { Text = label }; item.Click += async (_, _) => { try { if (label == "打开所在目录") DesktopHost.OpenFolder(record.Path); else Dialogs.Copy(label == "复制路径" ? record.Path : new HistoryText(record, "，").CopyText); } catch (Exception ex) { await dialogs.Error(ex.Message); } }; menu.Items.Add(item);
        }
        menu.Opened += (_, _) => { interacting = true; scope = session.Interaction(); }; menu.Closed += (_, _) => { scope?.Dispose(); interacting = false; }; menu.ShowAt(target);
    }
}
