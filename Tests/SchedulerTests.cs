using AstralStation.Launch;
using AstralStation.Monitoring;

namespace AstralStation.Tests;

public class SchedulerTests : TestDirectory, ILaunchProcesses
{
    private readonly LaunchStore store;
    private readonly Scheduler queue;
    private readonly List<string> launches = [];
    private readonly LaunchTask first, second;
    private static readonly WatchSnapshot Empty = WatchSnapshot.Empty;
    private bool fail;

    public SchedulerTests()
    {
        LaunchTask Game(string name) => new() { Name = name, Path = Path.Combine(Root, name + ".exe"),
            ProcessNames = [name], DelaySeconds = 0 };
        first = Game("one");
        second = Game("two");
        store = new(Root);
        store.SaveTasks([first, second]);
        queue = new(store, this);
    }

    void ILaunchProcesses.Launch(LaunchTask task)
    {
        launches.Add(task.Name);
        if (fail) throw new IOException();
    }

    private WatchSnapshot Running(bool confirming = false) =>
        new(1, [new(WatchTarget.KeyOf(first), new(123, 1, first.Path), confirming)], []);

    [Fact]
    public void WaitsForConfirmedExitBeforeAdvancing()
    {
        queue.Tick(Empty);
        Assert.True(queue.Targets().Single(t => t.QueueId == first.Id).Record);
        queue.Tick(Running());
        queue.Tick(Running(true));
        Assert.Equal(["one"], launches);
        Assert.True(store.Done(first, DateTime.Now));
        queue.Tick(Empty);
        queue.Tick(Empty);
        Assert.Equal(["one", "two"], launches);
        Assert.Equal([true, false], queue.TakeEvents().Select(e => e.Started));
    }

    [Fact]
    public void AdoptsExternalGameWithoutLaunchingOrFocusingIt()
    {
        queue.Tick(Running());
        queue.RunNow(first, Running());
        Assert.Empty(launches);
        Assert.False(Assert.Single(queue.TakeEvents()).LaunchedHere);
        Assert.DoesNotContain(queue.Targets(), t => t.Record);
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("unknown")]
    [InlineData("exiting")]
    [InlineData("failure")]
    public void RefusedOrFailedRetryKeepsCompletion(string reason)
    {
        queue.Mark(first);
        queue.SetConnected(reason != "offline");
        fail = reason == "failure";
        var snapshot = reason switch
        {
            "unknown" => new WatchSnapshot(2, [], [WatchTarget.KeyOf(first)]),
            "exiting" => Running(true),
            _ => Empty
        };
        Assert.Throws<IOException>(() => queue.RunNow(first, snapshot));
        Assert.True(store.Done(first, DateTime.Now));
        Assert.Equal(fail ? 1 : 0, launches.Count);
    }

    [Fact]
    public void SuccessfulRetryClearsCompletionUntilObservedAndCannotLaunchTwice()
    {
        queue.SetPause(true, false);
        queue.Mark(first);
        queue.RunNow(first, Empty);
        queue.RunNow(first, Empty);
        Assert.False(store.Done(first, DateTime.Now));
        queue.Tick(Running());
        Assert.True(store.Done(first, DateTime.Now));
        Assert.Equal(["one"], launches);
    }

    [Fact]
    public void SkippingAndResettingDoNotStartSkippedTasks()
    {
        queue.Skip(first);
        queue.Tick(Empty);
        queue.Reset();
        queue.Tick(Empty);
        Assert.True(queue.UserPaused);
        Assert.Equal(["two"], launches);
    }

    [Fact]
    public void RestoredTimeoutAdvancesWithoutMarkingOrRepeating()
    {
        queue.Tick(Empty);
        var transfer = queue.Capture();
        var restored = new Scheduler(store, this);
        restored.Restore(transfer with { Active = transfer.Active! with { Remaining = 0 } });
        restored.Tick(Empty);
        restored.Tick(Empty);
        Assert.False(store.Done(first, DateTime.Now));
        Assert.Equal(["one", "two"], launches);
    }

    [Fact]
    public void RemovingRunningTaskKeepsItsWatchUntilExit()
    {
        queue.RunNow(first, Empty);
        queue.Tick(Running());
        store.SaveTasks([second]);
        queue.Changed();
        Assert.Contains(queue.Targets(), t => t.QueueId == first.Id && t.Record);
        queue.Tick(Empty);
        Assert.DoesNotContain(queue.Targets(), t => t.QueueId == first.Id);
    }

    [Fact]
    public void PauseAndDisconnectFreezeRemainingDelay()
    {
        first.DelaySeconds = 60;
        store.SaveTasks([first]);
        queue.Tick(Empty);
        queue.SetPause(true, false);
        Assert.StartsWith("已暂停 · 剩余 ", queue.Status(first));
        Assert.Equal("已暂停", queue.Status(first, compact: true));
        Assert.EndsWith("秒", queue.QueueDisplay.Value);
        double left = queue.Capture().Active!.Remaining;
        queue.Tick(Empty);
        Assert.Equal(left, queue.Capture().Active!.Remaining);
        queue.SetConnected(false);
        queue.SetPause(false, false);
        queue.Tick(Empty);
        Assert.Equal(left, queue.Capture().Active!.Remaining, 5);
        queue.SetConnected(true);
        Assert.InRange(queue.Capture().Active!.Remaining, 0.01, 60);
        Assert.Empty(launches);
    }
}
