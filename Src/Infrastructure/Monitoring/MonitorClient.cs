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

    private bool requested;
    public async Task ConnectForQueue()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (requested) return;
            await worker.Start(demand: true);
            requested = true;
        }
        finally { lifecycle.Release(); }
    }

    public async Task ReleaseQueue()
    {
        await lifecycle.WaitAsync();
        try
        {
            if (!requested) return;
            requested = false;
            latest = null;
            await MonitorProtocol.Exchange(root, new(WatchAction.Release, []), default);
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex); } // Lease expires on disconnect.
        finally { lifecycle.Release(); }
    }

    private WatchReply? latest;
    public event Action<WatchSnapshot>? ObservationsChanged;
    public async Task<WatchSnapshot> Observe(WatchRequest request, CancellationToken token = default)
    {
        // Every exchange returns the full state, including the first one after a disconnect.
        WatchReply reply;
        try { reply = await MonitorProtocol.Exchange(root, request, token); }
        catch (TimeoutException)
        {
            // Let an expired temporary worker restart, but respect a manually stopped persistent worker.
            if (!ReadConfig().Enabled) requested = false;
            latest = null;
            throw;
        }
        catch { latest = null; throw; }
        var previous = latest;
        latest = reply;
        if (previous?.Status.ProcessId != reply.Status.ProcessId || previous.Snapshot.Revision != reply.Snapshot.Revision)
            ObservationsChanged?.Invoke(reply.Snapshot);
        return reply.Snapshot;
    }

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
                else
                {
                    registry.DeleteValue(Identity, false);
                    if (!requested) await worker.Stop();
                    else if (await worker.Status() != null)
                        await MonitorProtocol.Exchange(root, new(WatchAction.Refresh, []), default);
                }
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
                Environment.ExitCode = StopForInstaller(Environment.CurrentDirectory).GetAwaiter().GetResult();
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
        catch (Exception ex)
        {
            Console.Error.WriteLine($"{ex.GetType().Name} (0x{ex.HResult:X8})");
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static async Task<int> StopForInstaller(string folder)
    {
        if (SteamBridge.Running) return 10;
        var desktop = SteamBridge.Find(Path.Combine(folder, "AstralStation.exe"));
        if (desktop.Uncertain || desktop.Processes.Any(p => p.Id != Environment.ProcessId)) return 11;
        var paths = new[] { Path.Combine(folder, "AstralStation.Monitor.exe"),
            Path.Combine(folder, "Monitor", "AstralStation.Monitor.exe") };
        var workers = new HashSet<ProcessIdentity>();
        foreach (var path in paths)
        {
            var found = SteamBridge.Find(path);
            if (found.Uncertain) return 12;
            workers.UnionWith(found.Processes.Where(p => p.Id != Environment.ProcessId));
        }
        if (workers.Count == 0) return 0;
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MonitorData.DefaultRoot };
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            string[] prefixes = paths.Select(path => DesktopHost.Quote(path) + " --data-dir ").ToArray();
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
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        foreach (string dataRoot in roots)
        {
            if (workers.Count == 0) break;
            int result = await MonitorWorker.StopInstalled(dataRoot, workers);
            if (result != 0) return result;
        }
        foreach (var path in paths)
        {
            var remaining = SteamBridge.Find(path);
            if (remaining.Uncertain || remaining.Processes.Any(p => p.Id != Environment.ProcessId)) return 13;
        }
        return 0;
    }
}
