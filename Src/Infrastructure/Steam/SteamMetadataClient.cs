using System.Text.Json;
using Microsoft.Win32;
using static AstralStation.SteamLaunch;

namespace AstralStation;

internal static class SteamMetadataClient
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
    public static Task<string> DownloadAsync() => Client.GetStringAsync($"https://api.steamcmd.net/v1/info/{AppId}");

    public static Metadata ParseMetadata(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var game = doc.RootElement.GetProperty("data").GetProperty(AppId);
        string Text(JsonElement node, string key) => node.GetProperty(key).ToString();
        static bool Windows(JsonElement node) => !node.TryGetProperty("config", out var c) || !c.TryGetProperty("oslist", out var os) || os.GetString()!.Split(',').Contains("windows");
        var config = game.GetProperty("config");
        var launch = config.GetProperty("launch").EnumerateObject().First(p => Windows(p.Value) && p.Value.TryGetProperty("executable", out _)).Value;
        var depots = game.GetProperty("depots");
        string build = Text(depots.GetProperty("branches").GetProperty("public"), "buildid");
        var manifests = new List<Depot>();
        foreach (var depot in depots.EnumerateObject().Where(p => ulong.TryParse(p.Name, out _) && Windows(p.Value)))
            if (depot.Value.TryGetProperty("manifests", out var m) && m.TryGetProperty("public", out var pub))
                manifests.Add(new(depot.Name, pub.ValueKind == JsonValueKind.Object ? Text(pub, "gid") : pub.ToString()));
        var result = new Metadata(Text(game.GetProperty("common"), "name"), Text(config, "installdir"), Text(launch, "executable"), build, manifests);
        _ = Under(Path.GetTempPath(), result.InstallDir, result.Executable);
        if (result.InstallDir.Contains('\\') || result.InstallDir.Contains('/') || !result.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !ulong.TryParse(build, out ulong b) || b == 0 || manifests.Count == 0 || manifests.Any(d => !ulong.TryParse(d.Manifest, out ulong id) || id == 0)) throw new InvalidOperationException("Steam 返回的构建数据不完整，未生成 ACF。");
        return result;
    }

    internal static string RenderManifest(Kv acf, Metadata metadata)
    {
        // Public universe; fully installed placeholder. No payload has been downloaded.
        var fields = new Dictionary<string, string> { ["appid"] = AppId, ["Universe"] = "1", ["name"] = metadata.Name,
            ["StateFlags"] = "4", ["installdir"] = metadata.InstallDir, ["SizeOnDisk"] = "0", ["buildid"] = metadata.Build,
            ["LastUpdated"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ["AutoUpdateBehavior"] = "1" };
        // 1 = only update on launch; it is not a fictitious "never update" flag.
        foreach (var pair in fields) acf = new Kv(acf.Set(["AppState", pair.Key], pair.Value));
        string depotText = "{\n" + string.Join("\n", metadata.Depots.Select(d => $"\t\t\"{d.Id}\"\n\t\t{{\n\t\t\t\"manifest\" \"{d.Manifest}\"\n\t\t\t\"size\" \"0\"\n\t\t}}")) + "\n\t}";
        return acf.SetRaw(["AppState", "InstalledDepots"], depotText);
    }
}
