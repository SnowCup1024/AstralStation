using AstralStation.Monitoring;
using AstralStation.Launch;
using System.Text.Json;

namespace AstralStation.Services;

public sealed partial class MonitorClient
{
    public async Task<string[]> DiscoverAsync(string path, string arguments, string directory, CancellationToken token)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("启动文件不存在。");
        await ConnectForQueue();
        var probe = new DiscoveryProbe(Guid.NewGuid(), Path.GetFullPath(path));
        async Task<WatchSnapshot> Sample() =>
            (await MonitorProtocol.Exchange(root, new(WatchAction.Discover, [], Probe: probe), token)).Snapshot;
        await Sample();
        token.ThrowIfCancellationRequested();
        using var process = WindowsProcessHost.Start(path, true, arguments, directory);
        if (process != null)
        {
            var identity = SteamBridge.Identity(process.Id);
            try { identity ??= new(process.Id, process.StartTime.ToFileTimeUtc(), probe.Entry); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            probe = probe with { Launcher = identity };
        }
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 15000)
        {
            await Task.Delay(250, token);
            var games = (await Sample()).Games.Where(g =>
                g.Key.ToLowerInvariant() is not ("cmd" or "powershell" or "pwsh" or "conhost")).ToArray();
            if (games.Length == 0 || Environment.TickCount64 - start < 2500) continue;
            var children = games.Where(g => g.Process.Id != probe.Launcher?.Id).ToArray();
            return (children.Length > 0 ? children : games).Select(g => g.Key).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        return [];
    }

    public Task<List<LaunchTask>> FindRecommendations(CancellationToken token = default)
        => Task.Run(() => Recommendations.Detect(token, monitoring: true, steamConfig: SteamConfigPath), token);
    public Task SyncRecommendations(List<LaunchTask> recommendations) => SyncQueue(QueueTasks(), recommendations);
    // Only the first populated configuration may opt into monitoring during sync.
    public async Task<bool> SyncQueue(IReadOnlyList<LaunchTask> tasks, IReadOnlyList<LaunchTask>? recommendations = null)
    {
        await lifecycle.WaitAsync();
        try { return SyncCore(tasks, recommendations); }
        finally { lifecycle.Release(); }
    }

    private bool SyncCore(IReadOnlyList<LaunchTask> tasks, IReadOnlyList<LaunchTask>? recommendations)
    {
        bool first = !File.Exists(MonitorData.ConfigPath(root));
        var config = MonitorData.ReadConfig(root);
        string before = JsonSerializer.Serialize(config.Games);
        var next = config.Games.Where(g => !g.FromQueue).ToList();
        foreach (var task in recommendations ?? [])
        {
            if (config.ExcludedRecommendationPaths.Contains(task.Path, StringComparer.OrdinalIgnoreCase)
                || next.Any(g => string.Equals(g.Path, task.Path, StringComparison.OrdinalIgnoreCase))) continue;
            var previous = config.Games.FirstOrDefault(g => g.FromQueue && string.Equals(g.Path, task.Path, StringComparison.OrdinalIgnoreCase));
            int reset = LaunchTask.MatchQueue(tasks, task.Path, task.Name, task.ProcessNames)?.ResetSeconds ?? task.ResetSeconds;
            next.Add(RecommendedGame(task, reset, previous?.Id));
        }
        var synchronized = new HashSet<string>();
        foreach (var task in tasks)
        {
            IEnumerable<string> names = task.ProcessNames.Count > 0 ? task.ProcessNames : task.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? [Path.GetFileNameWithoutExtension(task.Path)] : [];
            foreach (string name in names)
            {
                string path = "";
                // A Steam placeholder is never an actual process target.
                foreach (string candidate in new[] { task.Path, Path.Combine(task.WorkingDirectory.Length > 0 ? task.WorkingDirectory : Path.GetDirectoryName(task.Path) ?? "", name + ".exe") })
                    if (Path.IsPathFullyQualified(candidate) && Path.GetFileNameWithoutExtension(candidate).Equals(name, StringComparison.OrdinalIgnoreCase) && candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate) && new FileInfo(candidate).Length > 0)
                    { path = Path.GetFullPath(candidate); break; }
                var existing = next.FirstOrDefault(g => path.Length > 0 ? string.Equals(g.Path, path, StringComparison.OrdinalIgnoreCase) : g.Path.Length == 0 && g.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (existing is null && path.Length == 0)
                {
                    var manual = next.Where(g => !g.FromQueue && g.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                    if (manual.Length == 1) existing = manual[0];
                }
                if (existing is not null) { if (synchronized.Add(existing.Id)) existing.ResetSeconds = task.ResetSeconds; continue; }
                var previous = config.Games.FirstOrDefault(g => g.FromQueue && g.QueueTaskId == task.Id && g.ProcessName.Equals(name, StringComparison.OrdinalIgnoreCase));
                var game = new MonitorGame { Id = previous?.Id ?? Guid.NewGuid().ToString("N"), Path = path, ProcessName = name, DisplayName = task.Name, QueueTaskId = task.Id, ResetSeconds = task.ResetSeconds };
                game.Validate(); next.Add(game); synchronized.Add(game.Id);
            }
        }
        config.Games = next;
        bool initialized = first && next.Count > 0;
        if (initialized) config.Enabled = true;
        if (initialized || before != JsonSerializer.Serialize(next)) MonitorData.SaveConfig(root, config);
        return initialized;
    }
    public MonitorConfig ReadConfig() => MonitorData.ReadConfig(root);
    public static MonitorGame RecommendedGame(LaunchTask task, int resetSeconds, string? id = null)
    {
        var game = new MonitorGame { Path = task.Path, ProcessName = Path.GetFileNameWithoutExtension(task.Path), DisplayName = task.Name, ResetSeconds = resetSeconds };
        if (id is not null) game.Id = id;
        game.Validate(); return game;
    }
    public static void ExcludeRecommendation(MonitorConfig config, string path)
    {
        if (path.Length > 0 && !config.ExcludedRecommendationPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) config.ExcludedRecommendationPaths.Add(path);
    }
    public static void IncludeRecommendation(MonitorConfig config, string path)
        => config.ExcludedRecommendationPaths.RemoveAll(excluded => string.Equals(excluded, path, StringComparison.OrdinalIgnoreCase));
    private List<LaunchTask> QueueTasks() => File.Exists(new Storage.DataPaths(root).Tasks) ? LaunchStore.ReadTasks(new Storage.DataPaths(root).Tasks) : [];
    public int RecommendedReset(LaunchTask recommendation) => LaunchTask.MatchQueue(QueueTasks(), recommendation.Path, recommendation.Name, recommendation.ProcessNames)?.ResetSeconds ?? recommendation.ResetSeconds;
    public int? QueueReset(MonitorGame game) => LaunchTask.MatchQueue(QueueTasks(), game.Path, game.Name, [game.ProcessName])?.ResetSeconds;
}
