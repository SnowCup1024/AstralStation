using AstralStation.Monitoring;

namespace AstralStation.Tests;

public class SteamTests : TestDirectory
{
    private string Config => Path.Combine(Root, "config.json");

    [Fact]
    public void ReadsDistinctLibrariesAndQuotesChinesePaths()
    {
        var steam = Path.Combine(Root, "Steam");
        var library = Path.Combine(Root, "游戏 库");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steam.exe"), "");
        var vdf = new SteamLaunch.Kv("// folders\n").Set(["libraryfolders", "1", "path"], library);
        vdf = new SteamLaunch.Kv(vdf).Set(["libraryfolders", "2", "path"], library);
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), vdf);
        var settings = new SteamLaunch(Root, steam);
        Assert.Equal([steam, library], settings.Libraries);
        var exe = Path.Combine(library, "bridge.exe");
        Assert.Equal($"\"{exe}\" --steam-bridge --config \"{Config}\" %command%", SteamBridge.Options(exe, Config));
    }

    [Fact]
    public void EditingManifestPreservesUnknownKeysAndComments()
    {
        var original = "AppState { buildid 100\n// keep\nCustom \"untouched\" }";
        var edited = new SteamLaunch.Kv(original).Set(["AppState", "buildid"], "200");
        Assert.Equal(original.Replace("100", "\"200\""), edited);
        Assert.Equal("200", new SteamLaunch.Kv(edited).Find("appstate")!.Get("BuildID"));
    }

    [Theory]
    [InlineData("AppState {")]
    [InlineData("key \"unclosed")]
    [InlineData("key value }")]
    public void RejectsMalformedMetadata(string data) =>
        Assert.Throws<FormatException>(() => new SteamLaunch.Kv(data));

    [Fact]
    public void AttachRequestBelongsToOneGameAndCanOnlyBeConsumedOnce()
    {
        string game = Path.Combine(Root, "game.exe");
        var previous = SteamBridge.RequestAttach(Config, game);
        SteamBridge.RequestAttach(Config, game);
        SteamBridge.CancelAttach(Config, previous);
        Assert.Throws<InvalidDataException>(() => SteamBridge.TakeAttach(Config, game + ".other"));
        Assert.True(SteamBridge.TakeAttach(Config, game));
        Assert.False(SteamBridge.TakeAttach(Config, game));
    }

    [Fact]
    public void RefusesAccountFilesBeforeApplyingAnyChanges()
    {
        var file = Path.Combine(Root, "localconfig.vdf");
        File.WriteAllBytes(file, [1]);
        var plan = new SteamLaunch.Plan([new(file, [1], [2], "account")], "");
        Assert.Throws<InvalidOperationException>(() => SteamFileTransaction.Apply(plan, Config, () => { }));
        Assert.Equal([1], File.ReadAllBytes(file));
    }

    [Fact]
    public void DetectsExternalEditBeforeWriting()
    {
        string path = Path.Combine(Root, "game.acf");
        File.WriteAllBytes(path, [1]);
        var builder = new SteamFileTransaction.Builder(new());
        builder.Add(path, [2], "acf", "manifest");
        var plan = builder.Build(Path.Combine(Root, "receipt.json"));
        File.WriteAllBytes(path, [3]);
        Assert.Throws<InvalidOperationException>(() => SteamFileTransaction.Apply(plan, Config, () => { }));
        Assert.Equal([3], File.ReadAllBytes(path));
    }

    [Fact]
    public void RollsBackFirstFileWhenSecondWriteFails()
    {
        string first = Path.Combine(Root, "manifest.acf");
        string blocked = Path.Combine(Root, "blocked");
        File.WriteAllBytes(first, [1]);
        File.WriteAllText(blocked, "occupied");
        var plan = new SteamLaunch.Plan([new(first, [1], [2], "first"),
            new(Path.Combine(blocked, "next"), null, [3], "second")], "");
        bool checkedClosed = false;
        var error = Assert.Throws<InvalidOperationException>(() =>
            SteamFileTransaction.Apply(plan, Config, () => checkedClosed = true));
        Assert.True(checkedClosed);
        Assert.IsAssignableFrom<IOException>(error.InnerException);
        Assert.Equal([1], File.ReadAllBytes(first));
    }
}
