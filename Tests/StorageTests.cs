using AstralStation.Launch;
using AstralStation.Monitoring;

namespace AstralStation.Tests;

public class StorageTests : TestDirectory
{
    private string Legacy => Path.Combine(Root, "config.json");

    [Theory]
    [InlineData(null, InterfaceMode.Classic2)]
    [InlineData(false, InterfaceMode.Classic2)]
    [InlineData(true, InterfaceMode.Classic)]
    public void InterfacePreferenceSurvivesOtherSettingsAndIsReversible(bool? legacy, InterfaceMode expected)
    {
        var json = new Dictionary<string, object> { ["Theme"] = "Dark" };
        if (legacy.HasValue) json["ClassicInterface"] = legacy.Value;
        MonitorData.Atomic(Path.Combine(Root, "settings.json"), json);
        var store = new LaunchStore(Root);
        Assert.Equal(expected, store.Settings.Interface);
        foreach (var mode in new[] { InterfaceMode.Modern, InterfaceMode.Classic, InterfaceMode.Classic2 })
        {
            var next = store.Settings.Clone();
            next.Interface = mode;
            store.SaveSettings(next);
            store = new LaunchStore(Root);
            Assert.Equal(mode, store.Settings.Interface);
            Assert.Equal("Dark", store.Settings.Theme);
        }
    }

    [Fact]
    public void AlphaLayoutPreservesScriptsStateAndSubsequentEdits()
    {
        // Alpha 10.8 and Alpha Release use the same schema and filenames.
        string script = Path.Combine(Root, "custom.ps1");
        File.WriteAllText(script, "# custom");
        var task = new { Id = "game", Name = "体验", Path = script, ProcessNames = new[] { "game.exe" }, ResetSeconds = 0 };
        MonitorData.Atomic(Legacy, new { SchemaVersion = 1, Tasks = new[] { task } });
        MonitorData.Atomic(Path.Combine(Root, "settings.json"), new { Tray = true });
        MonitorData.Atomic(Path.Combine(Root, "state.json"), new { game = "2024-02-29" });
        MonitorData.Atomic(Path.Combine(Root, "Monitor", "config.json"), new { Enabled = true });
        var store = new LaunchStore(Root);
        Assert.Null(store.Error);
        var loaded = Assert.Single(store.Tasks);
        Assert.True(store.Settings.Tray);
        Assert.True(MonitorData.ReadConfig(Root).Enabled);
        Assert.True(store.Done(loaded, new DateTime(2024, 2, 29)));
        Assert.False(store.Done(loaded, new DateTime(2024, 3, 1)));
        Assert.Equal("game", Assert.Single(loaded.ProcessNames));
        Assert.Equal(script, loaded.Path);
        Assert.Equal("# custom", File.ReadAllText(script));
        loaded.Name = "修改后";
        store.SaveTasks([loaded]);
        Assert.Equal("修改后", Assert.Single(new LaunchStore(Root).Tasks).Name);
        Assert.Equal("体验", Assert.Single(LaunchStore.ReadTasks(Legacy)).Name);
    }

    [Fact]
    public void InterruptedImportCanResumeWithoutOverwritingMigratedTasks()
    {
        MonitorData.Atomic(Legacy, new { Tasks = Array.Empty<object>() });
        MonitorData.Atomic(Path.Combine(Root, "settings.json"), new { AutoClose = true });
        string blocker = Path.Combine(Root, "Settings");
        File.WriteAllText(blocker, "occupied");
        Assert.NotNull(new LaunchStore(Root).Error);
        File.Delete(blocker);
        File.WriteAllText(Legacy, "{");
        var resumed = new LaunchStore(Root);
        Assert.Null(resumed.Error);
        Assert.True(resumed.Settings.AutoClose);
        Assert.Empty(resumed.Tasks);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("""{"SchemaVersion":99,"Tasks":[]}""")]
    [InlineData("""{"Tasks":[{}]}""")]
    public void InvalidDataBlocksWritesAndPreservesOriginal(string invalid)
    {
        File.WriteAllText(Legacy, invalid);
        var store = new LaunchStore(Root);
        Assert.NotNull(store.Error);
        Assert.Throws<InvalidOperationException>(() => store.SaveTasks([]));
        Assert.Equal(invalid, File.ReadAllText(Path.Combine(Root, "Launch", "Tasks.json")));
    }

    [Fact]
    public void FailedReplacementKeepsBothGenerationsReadable()
    {
        var path = Path.Combine(Root, "data.json");
        MonitorData.Atomic(path, new[] { 1 });
        MonitorData.Atomic(path, new[] { 2 });
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<IOException>(() => MonitorData.Atomic(path, new[] { 3 }));
        Assert.Equal([2], MonitorData.Read<int[]>(path));
        Assert.Equal([1], MonitorData.Read<int[]>(path + ".bak"));
        Assert.Empty(Directory.GetFiles(Root, "*.tmp"));
    }

    [Fact]
    public void RejectingDuplicateTasksDoesNotChangeStoredQueue()
    {
        var store = new LaunchStore(Root);
        var task = new LaunchTask { Name = "Game", Path = Path.Combine(Root, "game.exe"), ProcessNames = ["game"] };
        store.SaveTasks([task]);
        Assert.Throws<InvalidDataException>(() => store.SaveTasks([task, task.Clone()]));
        Assert.Equal(task.Id, Assert.Single(new LaunchStore(Root).Tasks).Id);
    }

    [Fact]
    public void InvalidMonthIsReportedWithoutLosingOtherHistory()
    {
        var store = new LaunchStore(Root);
        MonitorData.Atomic(Path.Combine(Root, "History", "Monitor", "2024-02.json"),
            new Dictionary<string, object> { ["2024-03-01"] = Array.Empty<object>() });
        var record = new LaunchRecord { Name = "Game", Path = Legacy, Time = "2024-02-01 12:00:00" };
        MonitorData.Atomic(Path.Combine(Root, "History", "2024-02-01.json"), new { Entries = new[] { record } });
        var result = new HistoryQuery(store).Read(new DateTime(2024, 2, 1), true, 0, [])!;
        Assert.Single(result.Errors);
        Assert.Equal(record.Name, Assert.Single(result.Records).Name);
    }
}
