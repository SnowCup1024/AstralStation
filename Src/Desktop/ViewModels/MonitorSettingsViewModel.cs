using AstralStation.Monitoring;

namespace AstralStation.Services;

internal sealed class MonitorSettingsViewModel(MonitorClient client)
{
    public DateTime LastWrite => client.ConfigLastWrite;

    public static string Describe(MonitorConfig config, MonitorStatus? state)
    {
        if (state is null) return config.Enabled ? "未连接到后台，请重新扫描并检查后台。" : "持续监测已关闭，清单已保留。";
        if (!string.IsNullOrWhiteSpace(state.Error)) return state.Error;
        if (state.UpdatedAt == default) return "后台正在启动…";
        string mode = config.Enabled ? "持续监测" : "按需监测";
        return $"{mode} · 记录中 {state.ActiveCount} 项 · {state.UpdatedAt:HH:mm:ss} 更新";
    }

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
