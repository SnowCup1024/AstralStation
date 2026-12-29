using System.Diagnostics;
using AstralStation.Monitoring;
using AstralStation.Services;

namespace AstralStation.Tests;

[Trait("Category", "Integration")]
public class MonitoringTests : TestDirectory
{
    // Use the sibling project outputs from Directory.Build.props, never an installed executable.
    private static string Output(string project)
    {
        var binary = new DirectoryInfo(AppContext.BaseDirectory);
        var configuration = binary.Parent!;
        return Path.Combine(configuration.Parent!.Parent!.FullName, project, configuration.Name, binary.Name);
    }

    private readonly string name = "Probe" + Guid.NewGuid().ToString("N")[..12];
    private readonly string monitor = Path.Combine(Output("AstralStation.Monitor"), "win-x64", "AstralStation.Monitor.exe");
    private readonly List<Process> owned = [];
    private string Game => Path.Combine(Root, "a", name + ".exe");
    private WatchTarget Target => new("task", name, Game, "queue", 0, "模拟游戏", true);

    private Process Start(string path, params string[] args)
    {
        var info = new ProcessStartInfo(path) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        var process = Process.Start(info)!;
        owned.Add(process);
        return process;
    }

    private Process Play(string folder = "a", params string[] args)
    {
        string dir = Directory.CreateDirectory(Path.Combine(Root, folder)).FullName;
        foreach (var file in Directory.GetFiles(Output("AstralStation.Probe"), "AstralStation.Probe.*"))
        {
            var dest = file.EndsWith(".exe") ? name + ".exe" : Path.GetFileName(file);
            File.Copy(file, Path.Combine(dir, dest));
        }
        return Start(Path.Combine(dir, name + ".exe"), args);
    }

    private void Enable() => MonitorData.SaveConfig(Root, new MonitorConfig
    {
        Enabled = true,
        Games = [new() { Path = Game, ProcessName = name, QueueTaskId = "queue", ResetSeconds = 0 }]
    });

    private async Task<Process> StartWorker()
    {
        var process = Start(monitor, "--data-dir", Root, "--on-demand");
        var worker = new MonitorWorker(Root, monitor);
        await Until(async () => (await worker.Status())?.ProcessId == process.Id, "worker readiness");
        return process;
    }

    private static async Task Until(Func<Task<bool>> check, string operation)
    {
        var time = Stopwatch.StartNew();
        while (!await check())
        {
            if (time.Elapsed > TimeSpan.FromSeconds(7)) throw new TimeoutException(operation);
            await Task.Delay(100);
        }
    }

    private Task<WatchReply> Send(WatchRequest request) => MonitorProtocol.Exchange(Root, request, default);
    private async Task<WatchSnapshot> Sample() => (await Send(new(WatchAction.Observe, [Target]))).Snapshot;
    private MonitorRecord[] Records() => Directory.GetFiles(Path.Combine(Root, "History", "Monitor"), "*.json")
        .SelectMany(file => MonitorData.Read<Dictionary<string, List<MonitorRecord>>>(file).Values)
        .SelectMany(day => day).ToArray();

    private static async Task Exit(Process game)
    {
        game.StandardInput.Close();
        await game.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, game.ExitCode);
    }

    [Fact]
    public async Task RejectsInvalidFramesAndProtocolWithoutBreakingNextRequest()
    {
        using var oversized = new MemoryStream(BitConverter.GetBytes(1024 * 1024 + 1));
        await Assert.ThrowsAsync<InvalidDataException>(() => MonitorProtocol.Read<WatchReply>(oversized, default));
        using var truncated = new MemoryStream([4, 0, 0, 0, 1]);
        await Assert.ThrowsAsync<EndOfStreamException>(() => MonitorProtocol.Read<WatchReply>(truncated, default));
        await Assert.ThrowsAsync<TimeoutException>(() => Send(new(WatchAction.Query, [])));
        var worker = await StartWorker();
        await Assert.ThrowsAsync<IOException>(() => Send(new(WatchAction.Query, [], Protocol: 999)));
        Assert.Equal(worker.Id, (await Send(new(WatchAction.Query, []))).Status.ProcessId);
    }

    [Fact]
    public async Task SeparatesSameNameBinariesAndRejectsAmbiguousAlias()
    {
        await StartWorker();
        var other = Play("b");
        Assert.Empty((await Sample()).Games);
        var game = Play();
        var exact = await Sample();
        Assert.Contains(exact.Games, g => g.Key == Target.Key && g.Process.Id == game.Id);
        Assert.DoesNotContain(exact.Games, g => g.Process.Id == other.Id);
        var alias = Target with { Path = "", Record = false };
        Assert.Contains(Target.Key, (await Send(new(WatchAction.Observe, [alias]))).Snapshot.Uncertain);
        Assert.Equal(game.Id, Assert.Single(Records()).ProcessId);
    }

    [Fact]
    public async Task DiscoversLiveChildrenButExcludesPreexistingProcess()
    {
        await StartWorker();
        var previous = Play("b");
        var probe = new DiscoveryProbe(Guid.NewGuid(), Game);
        Task<WatchReply> Discover() => Send(new(WatchAction.Discover, [], Probe: probe));
        await Discover();
        var launcher = Play("a", "launcher");
        probe = probe with { Launcher = SteamBridge.Identity(launcher.Id) };
        await Until(async () =>
        {
            var found = (await Discover()).Snapshot.Games;
            Assert.DoesNotContain(found, g => g.Process.Id == previous.Id);
            return found.Any(g => g.Process.Id != launcher.Id && g.Process.Path == Game);
        }, "launcher child");
        await Exit(launcher);
        Assert.False(previous.HasExited);
    }

    [Fact]
    public async Task ShortSessionIsRecordedWithoutAnyDesktopRequests()
    {
        Enable();
        await StartWorker();
        await Send(new(WatchAction.Release, []));
        await Task.Delay(250);
        var game = Play();
        await Task.Delay(2400);
        await Exit(game);
        // Only inspect the journal. A new Observe request could conceal a missing offline scan.
        MonitorRecord[] snapshot = [];
        await Until(() =>
        {
            if (!Directory.Exists(Path.Combine(Root, "History", "Monitor"))) return Task.FromResult(false);
            try { snapshot = Records(); }
            catch (IOException ex) when (ex.HResult == unchecked((int)0x80070020))
            {
                // The worker can be replacing the journal during this poll (ERROR_SHARING_VIOLATION).
                return Task.FromResult(false);
            }
            return Task.FromResult(snapshot.Any(r => r.EndedAt.HasValue));
        }, "offline session completion");
        var record = Assert.Single(snapshot);
        Assert.Equal(game.StartTime.ToFileTimeUtc(), record.StartedAt.ToFileTime());
        Assert.Equal(game.ExitTime.ToFileTimeUtc(), record.EndedAt!.Value.ToFileTime());
    }

    [Fact]
    public async Task SwitchingToPersistentMonitoringAndRestartingKeepsOneSession()
    {
        var worker = await StartWorker();
        await Sample();
        var game = Play();
        await Sample();
        var initial = Assert.Single(Records());
        Assert.Empty(MonitorData.ReadConfig(Root).Games);
        Enable();
        await Sample();
        Assert.Equal(initial.Id, Assert.Single(Records()).Id);
        worker.Kill();
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await StartWorker();
        Assert.Contains((await Sample()).Games, g => g.Process.Id == game.Id);
        await Exit(game);
        Assert.Contains((await Sample()).Games, g => g.ConfirmingExit);
        await Until(async () => (await Sample()).Games.Length == 0, "exit confirmation");
        var finished = Assert.Single(Records());
        Assert.Equal(initial.Id, finished.Id);
        Assert.Equal(initial.StartedAt, finished.StartedAt);
        Assert.Equal(game.ExitTime.ToFileTimeUtc(), finished.EndedAt!.Value.ToFileTime());
    }

    [Fact]
    public async Task TemporaryWorkerExitsAfterReleaseWithoutEnablingPersistentMonitoring()
    {
        var worker = await StartWorker();
        await Sample();
        try { await Send(new(WatchAction.Release, [])); }
        catch (IOException) { /* The worker can finish closing its pipe before the reply. */ }
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, worker.ExitCode);
        Assert.False(MonitorData.ReadConfig(Root).Enabled);
    }

    [Fact]
    public async Task RecoveryClosesMissingProcessAtLastCheckpointWithoutInventingPlaytime()
    {
        Enable();
        var worker = await StartWorker();
        var game = Play();
        await Sample();
        var saved = Assert.Single(Records());
        worker.Kill();
        await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Exit(game);
        await StartWorker();
        await Sample();
        var recovered = Assert.Single(Records());
        Assert.Equal(saved.Id, recovered.Id);
        Assert.Equal(saved.LastSeenAt, recovered.EndedAt);
    }

    public override void Dispose()
    {
        foreach (var process in owned.AsEnumerable().Reverse())
        {
            using (process)
            {
                if (process.HasExited) continue;
                process.StandardInput.Close();
                if (!process.WaitForExit(500))
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }
            }
        }
        base.Dispose();
    }
}
