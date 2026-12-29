using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Modern;

public sealed partial class SettingsPage : UserControl
{
    internal SettingsViewModel Model { get; }
    private readonly Action<int> applyTheme;
    private bool ready;
    internal SettingsPage(SettingsViewModel model, Dialogs dialogs, MonitorClient monitor,
        string? loginError, Action<int> applyTheme, Action switchUI)
    {
        Model = model;
        this.applyTheme = applyTheme;
        InitializeComponent();
        AppUpdates.Bind(dialogs, UpdateStatus, CheckUpdate, OpenSetup, Download);
        UpdateStatus.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
            UpdateStatus.Visibility = string.IsNullOrEmpty(UpdateStatus.Text) ? Visibility.Collapsed : Visibility.Visible);
        MonitoringCard.Content = new MonitorSettings(dialogs, monitor);
        SwitchUI.Click += (_, _) => switchUI();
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
        Login.IsOn = Model.Login;
        ready = true;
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
