using AstralStation.Launch;
using AstralStation.Services;
using Microsoft.UI.Xaml.Controls;

namespace AstralStation.Classic;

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
        MonitoringCard.Content = new MonitorSettings(dialogs, monitor);
        SwitchUI.Click += (_, _) => switchUI(InterfaceMode.Classic2);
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
        Tray.SelectedIndex = settings.Tray ? 1 : 0;
        CloseToTray.SelectedIndex = settings.CloseToTray ? 1 : 0;
        CloseToTray.IsEnabled = settings.Tray;
        Login.SelectedIndex = Model.Login ? 1 : 0;
        ready = true;
    }

    private void Changed(object sender, SelectionChangedEventArgs args)
    {
        if (!ready) return;
        if (ReferenceEquals(sender, Login)) Model.Login = Login.SelectedIndex == 1;
        else if (Model.Save(ThemeChoice.SelectedIndex, AutoClose.SelectedIndex == 1,
            Tray.SelectedIndex == 1, CloseToTray.SelectedIndex == 1)) applyTheme(ThemeChoice.SelectedIndex);
        Refresh();
    }
}
