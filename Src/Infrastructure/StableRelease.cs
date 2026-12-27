using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstralStation.Services;

public sealed record StableRelease(string Label, string Page)
{
    public const string Repository = "https://github.com/SnowCup1024/AstralStation";

    public static async Task<StableRelease?> LatestAsync(Version current)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AstralStation/" + current);
        using var response = await client.GetAsync("https://api.github.com/repos/SnowCup1024/AstralStation/releases/latest");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return Select(json.RootElement, current);
    }

    public static StableRelease? Select(JsonElement release, Version current)
    {
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        string label = release.GetProperty("name").GetString() ?? "";
        var match = Regex.Match(label, @"\Av([0-9]+\.[0-9]+) Release\z");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var series)
            || !ProductVersion.NewerFinal(current, series)) return null;
        string expected = $"AstralStation-v{series}-Release-Setup.exe";
        if (!release.GetProperty("assets").EnumerateArray().Any(a => a.GetProperty("name").GetString() == expected)) return null;
        string page = release.GetProperty("html_url").GetString() ?? "";
        return page.StartsWith(Repository + "/releases/", StringComparison.Ordinal) ? new(label, page) : null;
    }
}
