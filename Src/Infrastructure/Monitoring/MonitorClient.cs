using AstralStation.Monitoring;
using AstralStation.Launch;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace AstralStation.Services;

public sealed partial class MonitorClient(string root)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private readonly SemaphoreSlim lifecycle = Gates.GetOrAdd(MonitorData.Identity(root), _ => new(1, 1));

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
    public async Task<MonitorStatus?> Status()
    {
        try { return await Send(1); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { return null; }
    }
    private async Task<MonitorStatus?> Send(byte command)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var pipe = new NamedPipeClientStream(".", Identity, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);
        await pipe.WriteAsync(new byte[] { command }, timeout.Token); await pipe.FlushAsync(timeout.Token);
        return await JsonSerializer.DeserializeAsync<MonitorStatus>(pipe, cancellationToken: timeout.Token);
    }
    public async Task Stop()
    {
        await lifecycle.WaitAsync();
        try { await StopCore(); }
        finally { lifecycle.Release(); }
    }
    private async Task StopCore()
    {
        var status = await Status(); if (status is null) return;
        await Send(2);
        try
        {
            using var worker = Process.GetProcessById(status.ProcessId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await worker.WaitForExitAsync(timeout.Token);
            if (worker.ExitCode != 0) throw new IOException("后台退出时记录保存失败，请检查监测数据后重试。");
        }
        catch (ArgumentException) { }
    }
    public async Task EnsureStarted()
    {
        await lifecycle.WaitAsync();
        try { await StartCore(); }
        finally { lifecycle.Release(); }
    }
    private async Task StartCore()
    {
        if (!MonitorData.ReadConfig(root).Enabled) return;
        if (!File.Exists(Executable)) throw new FileNotFoundException("后台监测程序缺失，请重新安装。", Executable);
        var status = await Status();
        string version = FileVersionInfo.GetVersionInfo(Executable).ProductVersion ?? "";
        if (status is not null)
        {
            if (ProductVersion.Compare(status.Version, version) >= 0) return;
            await StopCore();
        }
        using var process = Process.Start(new ProcessStartInfo(Executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, ArgumentList = { "--data-dir", root } });
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (await Status() is not null) return;
            if (process?.HasExited == true) break;
            await Task.Delay(150);
        }
        throw new IOException("后台监测未启动，请检查监测配置与安装目录。");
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
                if (enabled) { RegisterLogin(); await StartCore(); }
                else { registry.DeleteValue(Identity, false); await StopCore(); }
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
    public void RegisterLogin()
    {
        if (!Installation.Installed || !MonitorData.ReadConfig(root).Enabled) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        key.SetValue(Identity, DesktopHost.Quote(Executable) + " --data-dir " + DesktopHost.Quote(root));
    }
    public static void RemoveLogin()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
        string prefix = DesktopHost.Quote(Executable) + " --data-dir ";
        foreach (var name in key?.GetValueNames() ?? [])
            if (name.StartsWith("AstralStation.Monitor-", StringComparison.Ordinal) && key!.GetValue(name) is string command && command.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) key.DeleteValue(name, false);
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
        foreach (string dataRoot in roots) await new MonitorClient(dataRoot).Stop();
    }
}
