using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AstralStation;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var arguments = Environment.GetCommandLineArgs();
        if (Services.MonitorClient.HandleInstaller(arguments)) return;
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }
}
