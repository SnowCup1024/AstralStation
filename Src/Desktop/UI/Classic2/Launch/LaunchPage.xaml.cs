using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System.Collections.ObjectModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.System;
using Windows.UI.Core;

namespace AstralStation.Classic2;

public sealed partial class LaunchPage : UserControl
{
    private readonly LaunchSession session;
    private readonly Dialogs dialogs;
    internal LaunchViewModel Model { get; }
    private bool ready, commandBusy;
    private IDisposable? reorderScope;
    public bool IsLibrary => Tabs.SelectedIndex == 1;
    public LaunchPage(LaunchSession session, Dialogs dialogs)
    {
        this.session = session; this.dialogs = dialogs;
        Model = new(session, dialogs.Confirm, (task, options, adding) => TaskEditor.Edit(task, dialogs, session, options, adding));
        InitializeComponent();
        LibraryList.ItemsSource = Model.Library;
        QueueList.PointerPressed += ClearEmptySelection; LibraryList.PointerPressed += ClearEmptySelection;
        Loaded += (_, _) => { session.Changed += Refresh; session.TasksChanged += Reload; Reload(); };
        Unloaded += (_, _) => { session.Changed -= Refresh; session.TasksChanged -= Reload; };
        ready = true; Reload();
    }
    private void Reload()
    {
        string? selected = (LibraryList.SelectedItem as TaskRow)?.Id, queue = (QueueList.SelectedItem as TaskRow)?.Id;
        Model.Reload();
        QueueList.ItemsSource = Model.Queue;
        LibraryList.SelectedItem = Model.Library.FirstOrDefault(t => t.Id == selected);
        QueueList.SelectedItem = Model.Queue.FirstOrDefault(t => t.Id == queue);
        Refresh();
    }
    private void Refresh()
    {
        if (!ready || !IsLoaded) return;
        Model.UpdateRows();
        var (total, done) = Model.Progress;
        Summary.Text = $"今日已完成  {done} / {total}"; Progress.SetProgress(total == 0 ? 0 : (double)done / total);
        var display = session.Scheduler.QueueDisplay;
        RingLabel.Text = display.Label; RingValue.Text = display.Value; RingTask.Text = display.Name;
        RingTask.Visibility = display.Name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolTipService.SetToolTip(RingTask, display.Name);
        PauseButton.IsEnabled = total > 0 && !Model.Blocked;
        PauseButton.Content = session.Scheduler.UserPaused ? "恢复自动队列" : "暂停自动队列";
        QueueList.Visibility = LibraryList.Visibility = total == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyLibrary.Visibility = EmptyQueue.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        ErrorBar.Message = Model.Message;
        ErrorBar.Severity = !Model.Blocked ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        ErrorBar.IsOpen = ErrorBar.Message.Length > 0;
        RunButton.IsEnabled = MarkButton.IsEnabled = ClearButton.IsEnabled = QueueList.SelectedItem is not null && !Model.Blocked;
        ResetButton.IsEnabled = total > 0 && !Model.Blocked;
        bool selectedDone = QueueList.SelectedItem is TaskRow selected && Model.IsDone(selected);
        RunButton.Content = selectedDone ? "重试任务" : "启动任务";
        MarkButton.Visibility = selectedDone ? Visibility.Collapsed : Visibility.Visible;
        ClearButton.Visibility = selectedDone ? Visibility.Visible : Visibility.Collapsed;
        EditButton.IsEnabled = OptionsButton.IsEnabled = MoreButton.IsEnabled = LibraryList.SelectedIndex >= 0;
        UpButton.IsEnabled = LibraryList.SelectedIndex > 0;
        DownButton.IsEnabled = LibraryList.SelectedIndex >= 0 && LibraryList.SelectedIndex < Model.Library.Count - 1;
        UpdateLibraryHeader();
    }
    public static Brush StateBrush(string status) => (Brush)Application.Current.Resources[
        status.Length == 0 ? "SystemFillColorSuccessBrush" : "TextFillColorPrimaryBrush"];

    private void TabChanged(object sender, SelectionChangedEventArgs e) { if (!ready || !ReferenceEquals(e.OriginalSource, Tabs)) return; session.SetManaging(Tabs.SelectedIndex == 1); }
    private void SelectionChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private static void ClearEmptySelection(object sender, PointerRoutedEventArgs e)
    {
        var element = e.OriginalSource as DependencyObject;
        while (element is not null && !ReferenceEquals(element, sender)) { if (element is ListViewItem) return; element = VisualTreeHelper.GetParent(element); }
        if (sender is ListView list) list.SelectedItem = null;
    }
    private async Task Guard(Func<Task> action)
    {
        if (commandBusy || dialogs.Busy || session.Scheduler.Launching) return;
        commandBusy = true; using var scope = session.Interaction();
        try { await action(); } catch (Exception ex) { await dialogs.Error(ex.Message); } finally { commandBusy = false; session.Notify(); }
    }
    private LaunchTask? Selected => ((Tabs.SelectedIndex == 1 ? LibraryList.SelectedItem : QueueList.SelectedItem) as TaskRow)?.Task;
    private bool CanPerform(string action) => !Model.Blocked || action is not ("run" or "mark" or "clear" or "skip");

    private Task Perform(string id, string action)
    {
        if (!CanPerform(action)) return Task.CompletedTask;
        if (IsLibrary && ((action == "up" && !UpButton.IsEnabled) || (action == "down" && !DownButton.IsEnabled)))
            return Task.CompletedTask;
        if (action is not ("copy" or "folder")) return Model.Action(id, action);
        var row = Model.Queue.FirstOrDefault(item => item.Id == id);
        if (row is not null)
        {
            if (action == "copy") Dialogs.Copy(row.Path);
            else DesktopHost.OpenFolder(row.Path);
        }
        return Task.CompletedTask;
    }

    private Task SelectedAction(string action) { string? id = Selected?.Id; return id is null ? Task.CompletedTask : Guard(() => Perform(id, action)); }
    private async void AddTask(object sender, RoutedEventArgs e) => await Guard(() => Model.Edit(null));
    private async void RunSelected(object sender, RoutedEventArgs e) => await SelectedAction("run");
    private async void ClearSelected(object sender, RoutedEventArgs e) => await SelectedAction("clear");
    private async void MarkSelected(object sender, RoutedEventArgs e) => await SelectedAction("mark");
    private async void EditSelected(object sender, RoutedEventArgs e) => await SelectedAction("edit");
    private async void OptionsSelected(object sender, RoutedEventArgs e) => await SelectedAction("options");
    private void MoreActions(object sender, RoutedEventArgs args) => ShowMenu((FrameworkElement)sender, Selected);
    private bool CompactLibrary => LibraryList.ActualWidth < 636;
    private void LibrarySizeChanged(object sender, SizeChangedEventArgs args) => UpdateLibraryHeader();
    private void UpdateLibraryHeader() =>
        LibraryHead.Visibility = CompactLibrary || Model.Library.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    private void LibraryRowSize(object sender, SizeChangedEventArgs args)
    {
        var row = (Grid)sender;
        bool compact = CompactLibrary;
        if (row.FindName("CompactDetail") is TextBlock detail && row.FindName("Timing") is TextBlock timing)
        {
            detail.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
            timing.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private async void MoveUp(object sender, RoutedEventArgs e) => await SelectedAction("up");
    private async void MoveDown(object sender, RoutedEventArgs e) => await SelectedAction("down");
    private async void DoubleRun(object sender, DoubleTappedRoutedEventArgs e) => await SelectedAction("run");
    private async void DoubleEdit(object sender, DoubleTappedRoutedEventArgs e) => await SelectedAction("edit");
    private async void ResetAll(object sender, RoutedEventArgs e) => await Guard(async () => { if (await dialogs.Confirm("重置全部进度", "清除完成状态并暂停队列，已发起的运行继续监测。")) Model.Reset(); });
    internal static bool Ctrl => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
    internal static bool Shift => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
    private async void TaskKey(object sender, KeyRoutedEventArgs e)
    {
        string? action = e.Key switch { VirtualKey.Enter => Tabs.SelectedIndex == 1 ? "edit" : "run", VirtualKey.F2 => "edit", VirtualKey.Delete => "delete", VirtualKey.E when Ctrl => "options", VirtualKey.D when Ctrl => "duplicate", VirtualKey.C when Ctrl => "copy", VirtualKey.Up when Ctrl => "up", VirtualKey.Down when Ctrl => "down", _ => null };
        if (e.Key == VirtualKey.Escape) { ((ListView)sender).SelectedItem = null; e.Handled = true; }
        if (e.Key == VirtualKey.Application || (Shift && e.Key == VirtualKey.F10)) { ShowMenu((ListView)sender, Selected); e.Handled = true; }
        if (action is not null) { e.Handled = true; await SelectedAction(action); }
    }
    private void TaskMenu(object sender, RightTappedRoutedEventArgs e)
    {
        var element = e.OriginalSource as FrameworkElement; while (element is not null && element.DataContext is not TaskRow) element = VisualTreeHelper.GetParent(element) as FrameworkElement;
        if (element?.DataContext is TaskRow task) { ((ListView)sender).SelectedItem = task; ShowMenu(element, task.Task); e.Handled = true; }
    }
    private void ShowMenu(FrameworkElement target, LaunchTask? task)
    {
        if (task is null) return; string id = task.Id; var menu = new MenuFlyout(); IDisposable? scope = null;
        bool done = session.Store.Done(task, DateTime.Now);
        foreach (var (label, action) in new[] { (done ? "重试" : "启动", "run"), ("编辑", "edit"), ("启动选项", "options"), ("复制任务", "duplicate"), done ? ("重置进度", "clear") : ("标记完成", "mark"), ("跳过本周期", "skip"), ("打开所在目录", "folder"), ("复制路径", "copy"), ("删除", "delete") })
        {
            if (action is "edit" or "mark" or "folder" or "delete") menu.Items.Add(new MenuFlyoutSeparator());
            var item = new MenuFlyoutItem { Text = label, IsEnabled = CanPerform(action) };
            item.Click += (_, _) => { menu.Hide(); DispatcherQueue.TryEnqueue(async () => await Guard(() => Perform(id, action))); };
            menu.Items.Add(item);
        }
        menu.Opened += (_, _) => scope = session.Interaction(); menu.Closed += (_, _) => scope?.Dispose(); menu.ShowAt(target);
    }
    private void ReorderStarting(object sender, DragItemsStartingEventArgs e) { if (commandBusy) { e.Cancel = true; return; } reorderScope = session.Interaction(); }
    private async void Reordered(ListViewBase sender, DragItemsCompletedEventArgs args)
    {
        try { Model.Reorder(); }
        catch (Exception ex) { Reload(); await dialogs.Error(ex.Message); } finally { reorderScope?.Dispose(); reorderScope = null; }
    }
    private void FilesOver(object sender, DragEventArgs e) { if (e.DataView.Contains(StandardDataFormats.StorageItems)) { e.AcceptedOperation = DataPackageOperation.Copy; e.Handled = true; } }
    private async void FilesDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return; e.Handled = true; var deferral = e.GetDeferral();
        try { var files = await e.DataView.GetStorageItemsAsync(); await Guard(async () => { foreach (var file in files.OfType<StorageFile>().Where(f => new[] { ".exe", ".lnk", ".bat", ".cmd", ".ps1" }.Contains(f.FileType.ToLowerInvariant())).Take(16)) await Model.Edit(null, path: file.Path); }); }
        catch (Exception ex) { await dialogs.Error(ex.Message); } finally { deferral.Complete(); }
    }
}
