using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AstralStation.Monitoring;

public sealed class MonitorConfig
{
    public int Schema { get; set; } = 1;
    public bool Enabled { get; set; }
    public bool SteamLinkEnabled { get; set; }
    public string SteamLinkConfigPath { get; set; } = "";
    public List<MonitorGame> Games { get; set; } = [];
    public List<string> ExcludedRecommendationPaths { get; set; } = [];
    public void Validate()
    {
        if (Schema != 1 || Games is null || Games.Count > 256) throw new InvalidDataException("不支持的监测清单格式或条目过多。");
        if (ExcludedRecommendationPaths is null || ExcludedRecommendationPaths.Any(path => path is null || !System.IO.Path.IsPathFullyQualified(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("排除的推荐路径无效。");
        if (SteamLinkEnabled && (string.IsNullOrWhiteSpace(SteamLinkConfigPath) || !System.IO.Path.IsPathFullyQualified(SteamLinkConfigPath))) throw new InvalidDataException("Steam 联动配置路径无效。");
        foreach (var game in Games) { if (game is null) throw new InvalidDataException("监测条目为空。"); game.Validate(); }
        if (Games.Select(g => g.Id).Distinct().Count() != Games.Count || Games.Select(g => g.Path.Length > 0 ? "path:" + g.Path : "name:" + g.ProcessName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Games.Count)
            throw new InvalidDataException("监测条目重复。");
    }
}
