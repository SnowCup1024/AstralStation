using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Classic2;

public sealed partial class SettingsPage : UserControl
{
    internal SettingsViewModel Model { get; }
    private readonly Action<int> applyTheme;
    private bool ready;
    internal SettingsPage(SettingsViewModel model, Dialogs dialogs, MonitorClient monitor,
        string? loginError, Action<int> applyTheme, Action<InterfaceMode> switchUI)
    {
        Model = model;
        this.applyTheme = applyTheme;
        InitializeComponent();
        AppUpdates.Bind(dialogs, UpdateStatus, CheckUpdate, OpenSetup, Download);
        UpdateStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            UpdateStatus.Visibility = string.IsNullOrEmpty(UpdateStatus.Text) ? Visibility.Collapsed : Visibility.Visible);
        MonitoringCard.Content = new MonitorSettings(dialogs, monitor);
        SwitchUI.Click += (_, _) => switchUI(InterfaceMode.Classic);
        SwitchOther.Click += (_, _) => switchUI(InterfaceMode.Modern);
        void Updated(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => ShowError();
        Loaded += (_, _) => { Model.PropertyChanged += Updated; ShowError(); };
        Unloaded += (_, _) => Model.PropertyChanged -= Updated;
        Model.Error = loginError ?? "";
        Refresh();
    }

    private void ShowError()
    {
        Notice.Message = Model.Error;
        Notice.IsOpen = Model.Error.Length > 0;
    }

    private void Refresh()
    {
        ready = false;
        var settings = Model.Current;
        ThemeChoice.SelectedIndex = settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
        AutoClose.SelectedIndex = settings.AutoClose ? 1 : 0;
        Tray.IsOn = settings.Tray;
        CloseToTray.SelectedIndex = settings.CloseToTray ? 1 : 0;
        CloseToTray.IsEnabled = settings.Tray;
        TrayHint.Text = settings.Tray
            ? "可从托盘重新打开窗口，或退出主程序。退出不会关闭游戏。"
            : "关闭窗口时直接退出。开启托盘后，可改为最小化到托盘。";
        Login.IsOn = Model.Login;
        ready = true;
    }

    private void FitSections(object sender, SizeChangedEventArgs args)
    {
        bool wide = args.NewSize.Width >= 920;
        Grid.SetColumnSpan(Appearance, wide ? 1 : 2);
        Grid.SetColumn(Behavior, wide ? 1 : 0);
        Grid.SetRow(Behavior, wide ? 0 : 1);
        Grid.SetColumnSpan(Behavior, wide ? 1 : 2);
        Grid.SetRowSpan(Behavior, wide ? 2 : 1);
        Behavior.Margin = wide ? new(0) : new(0, 14, 0, 0);
        Grid.SetRow(Updates, wide ? 1 : 2);
        Grid.SetColumnSpan(Updates, wide ? 1 : 2);
        Updates.Margin = new(0, 14, 0, 0);
    }

    private void FitSetting(object sender, SizeChangedEventArgs args)
    {
        var row = (Grid)sender;
        if (row.RowDefinitions.Count == 0)
        {
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
        }
        bool stack = args.NewSize.Width < 380;
        Grid.SetColumnSpan((FrameworkElement)row.Children[0], stack ? 2 : 1);
        Grid.SetColumn((FrameworkElement)row.Children[1], stack ? 0 : 1);
        Grid.SetColumnSpan((FrameworkElement)row.Children[1], stack ? 2 : 1);
        Grid.SetRow((FrameworkElement)row.Children[1], stack ? 1 : 0);
    }

    private void Changed(object sender, RoutedEventArgs args)
    {
        if (!ready) return;
        if (ReferenceEquals(sender, Login)) Model.Login = Login.IsOn;
        else if (Model.Save(ThemeChoice.SelectedIndex, AutoClose.SelectedIndex == 1,
            Tray.IsOn, CloseToTray.SelectedIndex == 1)) applyTheme(ThemeChoice.SelectedIndex);
        Refresh();
    }
}
