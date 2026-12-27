using AstralStation.Monitoring;

namespace AstralStation.Services;

internal sealed class MonitorSettingsViewModel(string root, MonitorClient client)
{
    public DateTime LastWrite => File.GetLastWriteTimeUtc(MonitorData.ConfigPath(root));

    public void Remove(MonitorGame game)
    {
        var next = client.ReadConfig(); next.Games.RemoveAll(g => g.Id == game.Id);
        MonitorClient.ExcludeRecommendation(next, game.Path); MonitorData.SaveConfig(root, next);
    }

    public void Save(MonitorGame? old, MonitorGame accepted)
    {
        var next = MonitorData.ReadConfig(root);
        if (old is not null && next.Games.RemoveAll(g => g.Id == old.Id) == 0) throw new InvalidDataException("监测清单已改变，请重新打开编辑。");
        if (old is not null && !string.Equals(old.Path, accepted.Path, StringComparison.OrdinalIgnoreCase)) MonitorClient.ExcludeRecommendation(next, old.Path);
        MonitorClient.IncludeRecommendation(next, accepted.Path);
        next.Games.Add(accepted); MonitorData.SaveConfig(root, next);
    }

    public void Add(IEnumerable<MonitorGame> games)
    {
        var next = MonitorData.ReadConfig(root);
        foreach (var game in games)
        {
            MonitorClient.IncludeRecommendation(next, game.Path);
            if (!next.Games.Any(g => string.Equals(g.Path, game.Path, StringComparison.OrdinalIgnoreCase))) next.Games.Add(game);
        }
        MonitorData.SaveConfig(root, next);
    }
}
