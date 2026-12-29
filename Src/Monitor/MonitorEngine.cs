using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

internal sealed class MonitorEngine(string root)
{
    private readonly string activeFile = new AstralStation.Storage.DataPaths(root).Active;
    private List<MonitorRecord> active = [];
    private DateTimeOffset checkpoint;
    private bool loaded, recovered;
    private readonly SteamLinkController steam = new(readConfig: () => MonitorData.ReadConfig(root));
    private readonly int sessionId = CurrentSession();
    private static int CurrentSession() { using var current = Process.GetCurrentProcess(); return current.SessionId; }
    public string? Error { get; set; }
    private readonly string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    public WatchHub Hub { get; } = new();
    private MonitorStatus? status;
    public MonitorStatus Status => Volatile.Read(ref status) ?? new(version, Environment.ProcessId, default, 0, Error, null);
    public async Task Run(CancellationToken cancellation)
    {
        try
        {
            do
            {
                try
                {
                    if (!loaded)
                    {
                        active = File.Exists(activeFile) ? MonitorData.Read<List<MonitorRecord>>(activeFile) : [];
                        foreach (var record in active.ToArray())
                        {
                            record.Game.Validate();
                            // Finish may have committed just before a crash interrupted the active checkpoint.
                            if (MonitorData.Finished(root, record)) active.Remove(record);
                        }
                        loaded = true;
                    }
                    var config = MonitorData.ReadConfig(root);
                    if (!config.Enabled && !Hub.Leased) break;
                    if (!config.Enabled) { config.Games.Clear(); config.SteamLinkEnabled = false; }
                    await Tick(config, cancellation); Error = null;
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { break; }
                catch (Exception ex) { Error = "监测暂停，可在设置检查数据或权限：" + ex.Message; }
                Volatile.Write(ref status, new(version, Environment.ProcessId, DateTimeOffset.Now, active.Count, Error, steam.State));
                await Hub.Wait(cancellation);
            } while (!cancellation.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            if (loaded)
            {
                if (!MonitorData.ReadConfig(root).Enabled)
                    foreach (var record in active.ToArray()) Finish(record, record.LastSeenAt, "已停止监测");
                Checkpoint();
            }
        }
    }
    private async Task Tick(MonitorConfig config, CancellationToken cancellation)
    {
        var now = DateTimeOffset.Now;
        var found = new Dictionary<(string Game, int Pid, long Created), MonitorGame>();
        var uncertain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selected = config.Games.ToDictionary(g => g.Id);
        var groups = config.Games.Concat(active.Select(r => r.Game)).DistinctBy(g => g.Id)
            .GroupBy(g => g.ProcessName, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        // GetProcessesByName enumerates the system too. One snapshot serves every selected game.
        foreach (var process in groups.Count == 0 ? Array.Empty<Process>() : Process.GetProcesses())
        {
            using (process)
            {
                string? name = null;
                try
                {
                    name = process.ProcessName;
                    if (!groups.TryGetValue(name, out var group)) continue;
                    if (process.SessionId != sessionId) continue;
                    var handle = OpenProcess(0x1000, false, process.Id);
                    if (handle == 0) { if (!process.HasExited) uncertain.Add(name); continue; }
                    try
                    {
                        var path = new StringBuilder(32768); int length = path.Capacity;
                        if (!QueryFullProcessImageNameW(handle, 0, path, ref length) || !GetProcessTimes(handle, out long created, out _, out _, out _))
                        { uncertain.Add(name); continue; }
                        string actualPath = path.ToString();
                        var game = group.Where(g => selected.ContainsKey(g.Id) && (g.Path.Length == 0 || string.Equals(g.Path, actualPath, StringComparison.OrdinalIgnoreCase)))
                            .OrderBy(g => g.Path.Length == 0).ThenBy(g => g.FromQueue).FirstOrDefault();
                        if (game is not null)
                            found[(game.Id, process.Id, created)] = new MonitorGame { Id = game.Id, Path = actualPath, ProcessName = game.ProcessName, DisplayName = game.DisplayName, QueueTaskId = game.QueueTaskId, ResetSeconds = game.ResetSeconds };
                    }
                    finally { CloseHandle(handle); }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                { if (name is not null && groups.ContainsKey(name)) uncertain.Add(name); }
            }
        }
        bool changed = false;
        foreach (var record in active.ToArray())
        {
            if (!config.Games.Any(g => g.Id == record.Game.Id && (g.Path.Length == 0 || string.Equals(g.Path, record.Game.Path, StringComparison.OrdinalIgnoreCase)) && string.Equals(g.ProcessName, record.Game.ProcessName, StringComparison.OrdinalIgnoreCase)))
            { Finish(record, now, "已移出或修改监测清单"); changed = true; continue; }
            if (found.ContainsKey((record.Game.Id, record.ProcessId, record.CreatedUtcTicks))) { record.LastSeenAt = now; continue; }
            if (uncertain.Contains(record.Game.ProcessName)) continue;
            // A crash/reboot has no exact exit event. Preserve the last observed time, never invent offline playtime.
            Finish(record, recovered ? now : record.LastSeenAt, recovered ? "进程退出" : "监测中断后恢复，退出时间按最后观测记录"); changed = true;
        }
        var existing = active.Select(r => (r.Game.Id, r.ProcessId, r.CreatedUtcTicks)).ToHashSet();
        foreach (var pair in found)
        {
            if (existing.Contains(pair.Key)) continue;
            var record = new MonitorRecord { Game = pair.Value, ProcessId = pair.Key.Pid, CreatedUtcTicks = pair.Key.Created, StartedAt = now, LastSeenAt = now, ResetSeconds = pair.Value.ResetSeconds };
            MonitorData.SaveRecord(root, record); active.Add(record); changed = true;
        }
        Hub.Publish(active.Select(r => new ObservedGame(r.Game.Id,
            new ProcessIdentity(r.ProcessId, r.CreatedUtcTicks, r.Game.Path))).ToArray(), uncertain.ToArray());
        recovered = true;
        if (changed || (active.Count > 0 && now - checkpoint >= TimeSpan.FromSeconds(30))) Checkpoint();
        await steam.Tick(config, found.Values.ToArray(), uncertain.Contains("Endfield"), now, cancellation);
        if (uncertain.Count > 0) throw new IOException("无法确认进程路径或身份：" + string.Join("、", uncertain) + "。不会误记为游戏退出。");
    }
    private void Finish(MonitorRecord record, DateTimeOffset end, string reason)
    {
        record.EndedAt = end; record.EndReason = reason;
        MonitorData.SaveRecord(root, record); active.Remove(record);
    }
    private void Checkpoint() { MonitorData.Atomic(activeFile, active); checkpoint = DateTimeOffset.Now; }
    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageNameW(nint handle, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetProcessTimes(nint handle, out long created, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
}
