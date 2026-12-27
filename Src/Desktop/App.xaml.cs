using Microsoft.UI.Xaml;
using System.Globalization;
using AstralStation.Services;

namespace AstralStation;

public partial class App : Application
{
    private MainWindow? window;
    private Mutex? mutex;
    private string? dataRoot;
    public App()
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo("zh-CN");
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
        InitializeComponent();
        UnhandledException += (_, e) => { try { if (dataRoot is not null) { Directory.CreateDirectory(dataRoot); File.AppendAllText(Path.Combine(dataRoot, "crash.log"), DateTime.Now + "\n" + e.Exception + "\n"); } } catch { } };
    }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var arguments = Environment.GetCommandLineArgs();
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstralStation", "Launch");
        int index = Array.IndexOf(arguments, "--data-dir");
        if (index >= 0 && index + 1 < arguments.Length) root = Path.GetFullPath(arguments[index + 1]);
        dataRoot = root;
        bool repairOnly = arguments.Contains("--repair-login-startup");
        string? loginError = null;
        // Update before single-instance routing: an existing window may prevent this launch from creating a new one.
        try { LoginStartup.RefreshLoginTarget(root); }
        catch (Exception ex)
        {
            loginError = ex.Message;
            try { Directory.CreateDirectory(root); File.AppendAllText(Path.Combine(root, "startup-error.log"), DateTime.Now + "\n" + ex + "\n"); } catch { }
        }
        if (repairOnly) { if (loginError is not null) Environment.ExitCode = 1; Exit(); return; }
        mutex = new Mutex(true, "Local\\" + DesktopHost.Identity(root), out bool first);
        if (!first)
        {
            // Keep ownership on this UI thread, including when the previous process exits.
            var deadline = Environment.TickCount64 + 15000;
            while (!first)
            {
                try { first = mutex.WaitOne(0); } catch (AbandonedMutexException) { first = true; }
                if (first) break;
                if (!DesktopHost.RequestUpgrade(root) || Environment.TickCount64 >= deadline)
                {
                    DesktopHost.ActivateExisting(root); mutex.Dispose(); Exit(); return;
                }
                Thread.Sleep(150);
            }
        }
        window = new MainWindow(root, arguments.Contains("--paused"), arguments.Contains("--background"), arguments.Contains("--login-startup"), loginError);
        window.Closed += (_, _) => { mutex.ReleaseMutex(); mutex.Dispose(); };
        window.Activate();
    }
}
