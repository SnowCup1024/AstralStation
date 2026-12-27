using AstralStation.Monitoring;
using AstralStation.Launch;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace AstralStation.Services;

public sealed partial class MonitorClient
{
    public Task<List<LaunchTask>> FindRecommendations(CancellationToken token = default)
        => Task.Run(() => Recommendations.Detect(token, monitoring: true, steamConfig: SteamConfigPath), token);
    public Task SyncRecommendations(List<LaunchTask> recommendations) => SyncQueue(QueueTasks(), recommendations);
    public async Task SyncQueue(IReadOnlyList<LaunchTask> tasks, IReadOnlyList<LaunchTask>? recommendations = null)
    {
        await lifecycle.WaitAsync();
        try { SyncCore(tasks, recommendations); }
        finally { lifecycle.Release(); }
    }

    private void SyncCore(IReadOnlyList<LaunchTask> tasks, IReadOnlyList<LaunchTask>? recommendations)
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
            int reset = MatchQueue(tasks, task.Path, task.Name, task.ProcessNames)?.ResetSeconds ?? task.ResetSeconds;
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
        if (first && next.Count > 0) config.Enabled = true;
        if ((first && next.Count > 0) || before != JsonSerializer.Serialize(next)) MonitorData.SaveConfig(root, config);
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
    internal static LaunchTask? MatchQueue(IEnumerable<LaunchTask> tasks, string path, string name, IEnumerable<string> processes)
    {
        var exact = tasks.FirstOrDefault(t => string.Equals(t.Path, path, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var matches = tasks.Where(t => t.ProcessNames.Intersect(processes, StringComparer.OrdinalIgnoreCase).Any()).ToArray();
        return matches.FirstOrDefault(t => t.Name == name) ?? (matches.Length == 1 ? matches[0] : null);
    }
    public int RecommendedReset(LaunchTask recommendation) => MatchQueue(QueueTasks(), recommendation.Path, recommendation.Name, recommendation.ProcessNames)?.ResetSeconds ?? recommendation.ResetSeconds;
    public int? QueueReset(MonitorGame game) => MatchQueue(QueueTasks(), game.Path, game.Name, [game.ProcessName])?.ResetSeconds;
}
