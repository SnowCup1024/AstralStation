using AstralStation.Launch;
using AstralStation.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AstralStation;

internal sealed class SettingsViewModel : ObservableObject
{
    private readonly LaunchSession session;
    private readonly DesktopHost desktop;
    public SettingsViewModel(LaunchSession session, DesktopHost desktop)
    {
        this.session = session;
        this.desktop = desktop;
        OpenFolder = new RelayCommand(() =>
        {
            try { DesktopHost.OpenFolder(DataPath); }
            catch (Exception ex) { Error = ex.Message; }
        });
    }

    public string DataPath => session.Store.Root;
    public IRelayCommand OpenFolder { get; }
    public LaunchSettings Current => session.Store.Settings;
    private string error = "";
    public string Error { get => error; set => SetProperty(ref error, value); }
    public bool Login
    {
        get
        {
            try { return desktop.Startup.LoginEnabled; }
            catch (Exception ex) { Error = ex.Message; return false; }
        }
        set
        {
            try { desktop.Startup.SetLogin(value); Error = ""; }
            catch (Exception ex) { Error = ex.Message; }
        }
    }

    public bool Save(int theme, bool autoClose, bool tray, bool closeToTray)
    {
        var old = Current;
        var next = old.Clone();
        next.Theme = theme switch { 1 => "Light", 2 => "Dark", _ => "Default" };
        next.AutoClose = autoClose;
        next.Tray = tray;
        next.CloseToTray = tray && closeToTray;
        try
        {
            desktop.SetTray(tray);
            session.Store.SaveSettings(next);
            Error = "";
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            try { desktop.SetTray(old.Tray); }
            catch (Exception restore) { Error += " " + restore.Message; }
            return false;
        }
        session.Notify();
        return true;
    }
}
