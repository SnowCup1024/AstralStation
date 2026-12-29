using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using AstralStation.Monitoring;
using System.Reflection;

internal sealed class MonitorEngine(string root)
{
    private readonly Dictionary<string, SafeProcessHandle> tracked = [];
    private void Track(MonitorRecord record)
    {
        if (tracked.ContainsKey(record.Id)) return;
        var handle = OpenProcess(0x1000, false, record.ProcessId);
        if (!handle.IsInvalid && GetProcessTimes(handle, out long created, out _, out _, out _) && created == record.CreatedUtcTicks)
            tracked.Add(record.Id, handle);
        else handle.Dispose();
    }

    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exit, out long kernel, out long user);

    private readonly string activeFile = new AstralStation.Storage.DataPaths(root).Active;
    private List<MonitorRecord> active = [];
    private DateTimeOffset checkpoint;
    private bool loaded, recovered;
    private DateTimeOffset previousScan;
    private Task steamCheck = Task.CompletedTask;
    private readonly SteamLinkController steam = new(readConfig: () => MonitorData.ReadConfig(root));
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
                var pending = Hub.BeginSample();
                bool monitoring = active.Count > 0;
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
                    monitoring = config.Games.Count > 0;
                    Error = null; Tick(config, cancellation);
                }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { break; }
                catch (Exception ex) { Error = "监测暂停，可在设置检查数据或权限：" + ex.Message; pending?.TrySetResult(Error); }
                Volatile.Write(ref status, new(version, Environment.ProcessId, DateTimeOffset.Now, active.Count, Error, steam.State));
                pending?.TrySetResult(null);
                await Hub.Wait(monitoring, cancellation);
            } while (!cancellation.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            foreach (var handle in tracked.Values) handle.Dispose();
            if (loaded)
            {
                if (!MonitorData.ReadConfig(root).Enabled)
                    foreach (var record in active.ToArray()) Finish(record, record.LastSeenAt, "已停止监测");
                Checkpoint();
            }
            try { await steamCheck; }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        }
    }
    private void Tick(MonitorConfig config, CancellationToken cancellation)
    {
        var now = DateTimeOffset.Now;
        var found = new Dictionary<(int Pid, long Created), MonitorGame>();
        var targets = Hub.Targets;
        // Temporary targets live in this sample only. The persistent list always takes precedence.
        foreach (var target in targets.Where(t => t.Record))
        {
            if (config.Games.Any(g => g.ProcessName.Equals(target.Name, StringComparison.OrdinalIgnoreCase) &&
                (g.Path.Length == 0 || g.Path.Equals(target.Path, StringComparison.OrdinalIgnoreCase)))) continue;
            var prior = active.FirstOrDefault(r => r.Game.QueueTaskId == target.QueueId &&
                r.Game.ProcessName.Equals(target.Name, StringComparison.OrdinalIgnoreCase) &&
                (target.Path.Length == 0 || target.Path.Equals(r.Game.Path, StringComparison.OrdinalIgnoreCase)));
            var game = new MonitorGame { ProcessName = target.Name, Path = target.Path, DisplayName = target.DisplayName,
                QueueTaskId = target.QueueId, ResetSeconds = target.ResetSeconds };
            if (prior != null) game.Id = prior.Game.Id;
            game.Validate();
            config.Games.Add(game);
        }
        var scan = ProcessCatalog.Capture(config.Games.Select(g => g.ProcessName).Concat(targets.Select(t => t.Name)));
        var uncertain = scan.Uncertain;
        var ambiguous = scan.Candidates.Where(pair => pair.Value.Select(p => p.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any()).Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in config.Games.GroupBy(g => g.ProcessName, StringComparer.OrdinalIgnoreCase))
        foreach (var process in scan.Candidates[group.Key])
        {
            var game = group.Where(g => (g.Path.Length == 0 && !ambiguous.Contains(group.Key) && !uncertain.Contains(group.Key)) || string.Equals(g.Path, process.Path, StringComparison.OrdinalIgnoreCase))
                .OrderBy(g => g.Path.Length == 0).ThenBy(g => g.FromQueue).FirstOrDefault();
            if (game != null)
                found[(process.Id, process.Created)] = new MonitorGame { Id = game.Id, Path = process.Path,
                    ProcessName = game.ProcessName, DisplayName = game.Name, QueueTaskId = game.QueueTaskId, ResetSeconds = game.ResetSeconds };
        }
        bool changed = false;
        foreach (var record in active.ToArray())
        {
            // A settings change can reassign the same live process to another list entry.
            // Keep its original record ID, name and reset cycle through the handover.
            if (found.TryGetValue((record.ProcessId, record.CreatedUtcTicks), out var owner))
            {
                if (record.Game.Id != owner.Id) { record.Game.Id = owner.Id; changed = true; }
                record.LastSeenAt = now;
                Track(record);
                continue;
            }
            if (!config.Games.Any(g => g.Id == record.Game.Id && (g.Path.Length == 0 || string.Equals(g.Path, record.Game.Path, StringComparison.OrdinalIgnoreCase)) && string.Equals(g.ProcessName, record.Game.ProcessName, StringComparison.OrdinalIgnoreCase)))
            { Finish(record, now, "已移出或修改监测清单"); changed = true; continue; }
            if (uncertain.Contains(record.Game.ProcessName) || scan.Candidates[record.Game.ProcessName].Any(p =>
                p.Id == record.ProcessId && p.Created == record.CreatedUtcTicks && ambiguous.Contains(record.Game.ProcessName))) continue;
            // A crash/reboot has no exact exit event. Preserve the last observed time, never invent offline playtime.
            var end = record.LastSeenAt;
            long exit = 0; bool exact = tracked.TryGetValue(record.Id, out var handle) &&
                GetProcessTimes(handle, out _, out exit, out _, out _) && exit > 0;
            if (exact) end = DateTimeOffset.FromFileTime(exit);
            Finish(record, end < record.StartedAt ? record.StartedAt : end, exact ? "进程退出" : "按最后观测时间结束"); changed = true;
        }
        var existing = active.Select(r => (r.ProcessId, r.CreatedUtcTicks)).ToHashSet();
        foreach (var pair in found)
        {
            if (existing.Contains(pair.Key)) continue;
            var start = DateTimeOffset.FromFileTime(pair.Key.Created);
            var record = new MonitorRecord { Game = pair.Value, ProcessId = pair.Key.Pid, CreatedUtcTicks = pair.Key.Created, StartedAt = start < now && recovered && start >= previousScan ? start : now, LastSeenAt = now, ResetSeconds = pair.Value.ResetSeconds };
            MonitorData.SaveRecord(root, record); active.Add(record); Track(record); changed = true;
        }
        var observed = active.Select(r => new ObservedGame(r.Game.Id,
            new ProcessIdentity(r.ProcessId, r.CreatedUtcTicks, r.Game.Path))).ToList();
        var unknown = new HashSet<string>();
        foreach (var target in targets)
        {
            var candidates = scan.Candidates[target.Name];
            if (uncertain.Contains(target.Name) || (target.Path.Length == 0 && ambiguous.Contains(target.Name)))
            { unknown.Add(target.Key); continue; }
            foreach (var candidate in candidates)
                if (target.Path.Length == 0 || candidate.Path.Equals(target.Path, StringComparison.OrdinalIgnoreCase))
                    observed.Add(new(target.Key, candidate));
        }
        Hub.Publish(observed.ToArray(), unknown.ToArray());
        previousScan = now;
        recovered = true;
        if (changed || (active.Count > 0 && now - checkpoint >= TimeSpan.FromSeconds(30))) Checkpoint();
        if (steamCheck.IsCompleted)
            steamCheck = steam.Tick(config, found.Values.ToArray(), uncertain.Contains("Endfield"), now, cancellation);
        if (uncertain.Count > 0) Error = "部分进程身份无法确认。";
    }
    private void Finish(MonitorRecord record, DateTimeOffset end, string reason)
    {
        record.EndedAt = end; record.EndReason = reason;
        MonitorData.SaveRecord(root, record); active.Remove(record);
        if (tracked.Remove(record.Id, out var handle)) handle.Dispose();
    }
    private void Checkpoint() { MonitorData.Atomic(activeFile, active); checkpoint = DateTimeOffset.Now; }
}
