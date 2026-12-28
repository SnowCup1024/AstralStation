using AstralStation.Monitoring;
using Microsoft.Win32;

namespace AstralStation.Services;

public sealed partial class MonitorClient(string root)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private readonly SemaphoreSlim lifecycle = Gates.GetOrAdd(MonitorData.Identity(root), _ => new(1, 1));

    public DateTime ConfigLastWrite => File.GetLastWriteTimeUtc(MonitorData.ConfigPath(root));

    public async Task UpdateConfig(Action<MonitorConfig> change)
    {
        await lifecycle.WaitAsync();
        try
        {
            var config = ReadConfig();
            change(config);
            MonitorData.SaveConfig(root, config);
        }
        finally { lifecycle.Release(); }
    }
    public string SteamConfigPath
    {
        get
        {
            var arguments = Environment.GetCommandLineArgs();
            return arguments.Contains("--steam-root") && arguments.Contains("--data-dir")
                ? Path.Combine(root, "SteamLaunch", SteamBridge.AppId, "config.json") : SteamBridge.DefaultConfigPath;
        }
    }
    private string Identity => MonitorData.Identity(root);
    private static string Executable => SteamBridge.ExecutablePath;
    private readonly MonitorWorker worker = new(root, Executable);
    public Task<MonitorStatus?> Status() => worker.Status();

    public async Task EnsureStarted()
    {
        await lifecycle.WaitAsync();
        try { RegisterLogin(); await worker.Start(); }
        finally { lifecycle.Release(); }
    }

    public async Task SetEnabled(bool enabled)
    {
        await lifecycle.WaitAsync();
        try
        {
            var config = MonitorData.ReadConfig(root);
            if (enabled && !Installation.Installed) throw new InvalidOperationException("请先安装星间驿站，再启用持续后台监测。");
            bool previous = config.Enabled;
            using var registry = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            string? previousCommand = registry.GetValue(Identity) as string;
            config.Enabled = enabled; MonitorData.SaveConfig(root, config);
            try
            {
                if (enabled) { RegisterLogin(); await worker.Start(); }
                else { registry.DeleteValue(Identity, false); await worker.Stop(); }
            }
            catch
            {
                var restore = MonitorData.ReadConfig(root); restore.Enabled = previous; MonitorData.SaveConfig(root, restore);
                if (previousCommand is null) registry.DeleteValue(Identity, false); else registry.SetValue(Identity, previousCommand);
                throw;
            }
        }
        finally { lifecycle.Release(); }
    }
    private void RegisterLogin()
    {
        if (!Installation.Installed || !MonitorData.ReadConfig(root).Enabled) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        key.SetValue(Identity, DesktopHost.Quote(Executable) + " --data-dir " + DesktopHost.Quote(root));
    }
    public static bool HandleInstaller(string[] args)
    {
        if (args.Length < 2) return false;
        try
        {
            if (args[1] == "--installer-prepare")
            {
                SteamBridge.RequireIdle();
                StopForInstaller(Environment.CurrentDirectory).GetAwaiter().GetResult();
                return true;
            }
            if (args[1] != "--uninstall-dialog") return false;
            // Direct launches hold Inno's .dat exclusively until the first instance exits.
            if (args.Length != 4 || !int.TryParse(args[2], out int pid) ||
                !System.Text.RegularExpressions.Regex.IsMatch(args[3], @"\Aunins[0-9]{3}\.exe\z",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException();
            try
            {
                using var caller = System.Diagnostics.Process.GetProcessById(pid);
                if (!caller.WaitForExit(15000)) throw new TimeoutException();
            }
            catch (ArgumentException) { } // Already exited.
            string exe = Path.Combine(Path.GetDirectoryName(Environment.ProcessPath!)!, args[3]);
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Arguments = "/SILENT /ASKDATA"
            });
        }
        catch { Environment.ExitCode = 1; }
        return true;
    }

    public static async Task StopForInstaller(string? installation = null)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MonitorData.DefaultRoot };
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            string folder = installation ?? Path.GetDirectoryName(Executable)!;
            string[] prefixes = [DesktopHost.Quote(Path.Combine(folder, "AstralStation.Monitor.exe")) + " --data-dir ",
                DesktopHost.Quote(Path.Combine(folder, "Monitor", "AstralStation.Monitor.exe")) + " --data-dir "];
            foreach (string name in key?.GetValueNames() ?? [])
            {
                if (!name.StartsWith("AstralStation.Monitor-", StringComparison.Ordinal) || key!.GetValue(name) is not string command
                    || prefixes.FirstOrDefault(p => command.StartsWith(p, StringComparison.OrdinalIgnoreCase)) is not string prefix) continue;
                string argument = command[prefix.Length..];
                // Registration always uses Quote. Accept only commands that round-trip exactly.
                string candidate = argument.Trim('"');
                if (Path.IsPathFullyQualified(candidate) && DesktopHost.Quote(candidate) == argument && MonitorData.Identity(candidate) == name) roots.Add(candidate);
            }
        }
        foreach (string dataRoot in roots) await new MonitorWorker(dataRoot, Executable).Stop();
    }
}
