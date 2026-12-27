using AstralStation.Monitoring;

namespace AstralStation.Services;

internal sealed class MonitorSettingsViewModel(string root, MonitorClient client)
{
    public DateTime LastWrite => File.GetLastWriteTimeUtc(MonitorData.ConfigPath(root));

    public Task Remove(MonitorGame game) => client.UpdateConfig(next =>
    {
        next.Games.RemoveAll(g => g.Id == game.Id);
        MonitorClient.ExcludeRecommendation(next, game.Path);
    });

    public Task Save(MonitorGame? old, MonitorGame accepted) => client.UpdateConfig(next =>
    {
        if (old is not null && next.Games.RemoveAll(g => g.Id == old.Id) == 0) throw new InvalidDataException("监测清单已改变，请重新打开编辑。");
        if (old is not null && !string.Equals(old.Path, accepted.Path, StringComparison.OrdinalIgnoreCase)) MonitorClient.ExcludeRecommendation(next, old.Path);
        MonitorClient.IncludeRecommendation(next, accepted.Path);
        next.Games.Add(accepted);
    });

    public Task Add(IEnumerable<MonitorGame> games) => client.UpdateConfig(next =>
    {
        foreach (var game in games)
        {
            MonitorClient.IncludeRecommendation(next, game.Path);
            if (!next.Games.Any(g => string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase))) next.Games.Add(game);
        }
    });
}
