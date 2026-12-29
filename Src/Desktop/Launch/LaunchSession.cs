using AstralStation.Monitoring;
using AstralStation.Services;
using Microsoft.UI.Dispatching;

namespace AstralStation.Launch;

// All access is serialized by LaunchSession on the UI dispatcher. Running tasks keep immutable snapshots.
public sealed class LaunchSession : IDisposable
{
    public MonitorClient Monitor { get; }
    public WatchSnapshot Snapshot { get; private set; } = WatchSnapshot.Empty;
    public string? MonitorError { get; private set; }
    public LaunchStore Store { get; }
    public WindowsProcessHost Processes { get; } = new();
    public Scheduler Scheduler { get; }
    private readonly DispatcherQueueTimer timer;
    private bool ticking, disposed;
    private int interactions;
    private int generation;
    public bool Managing { get; private set; }
    public bool Interacting => interactions > 0;
    public CancellationTokenSource? DiscoveryCancellation { get; set; }
    public event Action? Changed;
    public event Action? TasksChanged;
    public event Action<IReadOnlyList<Scheduler.RunEvent>>? RunsChanged;
    public LaunchSession(string root, bool paused, DispatcherQueue queue, MonitorClient monitor)
    {
        Monitor = monitor;
        Store = new(root); Scheduler = new(Store, Processes); Store.RestoreHandoff(Scheduler); Scheduler.SetPause(paused || Scheduler.UserPaused, false);
        timer = queue.CreateTimer(); timer.Interval = TimeSpan.FromMilliseconds(500); timer.Tick += Tick;
    }
    public void Start() { timer.Start(); Notify(); }
    public void SetManaging(bool value) { Managing = value; PauseChanged(); }
    public IDisposable Interaction()
    {
        interactions++; PauseChanged(); return new Scope(() => { interactions--; PauseChanged(); });
    }
    private sealed class Scope(Action end) : IDisposable { private Action? end = end; public void Dispose() { var action = end; end = null; action?.Invoke(); } }
    private void PauseChanged() { Scheduler.SetPause(Scheduler.UserPaused, Managing || Interacting); Notify(); }
    public void TogglePause() { Scheduler.SetPause(!Scheduler.UserPaused, Managing || Interacting); Notify(); }
    public void SaveTasks(IEnumerable<LaunchTask> next)
    {
        if (Scheduler.Launching) throw new InvalidOperationException("正在发起启动，请稍后操作。");
        Store.SaveTasks(next); Scheduler.Changed(); generation++; TasksChanged?.Invoke(); Notify();
    }
    public void Execute(Action action) { if (Scheduler.Launching) throw new InvalidOperationException("正在启动程序。"); try { action(); } finally { generation++; Notify(); } }
    private async Task<WatchSnapshot> ReadSnapshot()
    {
        var targets = Scheduler.Targets();
        if (targets.Length == 0 && DiscoveryCancellation != null) return WatchSnapshot.Empty;
        if (targets.Length == 0) { await Monitor.ReleaseQueue(); return WatchSnapshot.Empty; }
        await Monitor.ConnectForQueue();
        return await Monitor.Observe(new(WatchAction.Observe, targets));
    }

    public async Task RunNow(LaunchTask task)
    {
        using var scope = Interaction();
        int before = ++generation;
        var snapshot = await ReadSnapshot();
        if (disposed || before != generation) return;
        Scheduler.SetConnected(true);
        Snapshot = snapshot;
        Execute(() =>
        {
            if (Store.Done(task, DateTime.Now)) Scheduler.Retry(task);
            Scheduler.RunNow(task, snapshot);
        });
    }

    public void Notify() => Changed?.Invoke();
    private async void Tick(DispatcherQueueTimer sender, object args)
    {
        if (ticking || disposed || Scheduler.Launching) return;
        ticking = true;
        try
        {
            if (Store.Error is null)
            {
                int before = generation;
                WatchSnapshot snapshot;
                try { snapshot = await ReadSnapshot(); }
                catch (Exception ex)
                {
                    Scheduler.SetConnected(false);
                    MonitorError = "后台监测不可用，队列已暂停：" + ex.Message;
                    return;
                }
                if (disposed) return;
                if (before == generation)
                {
                    MonitorError = snapshot.Uncertain.Length == 0 ? null : "部分游戏进程无法确认，请检查监测目标。";
                    Snapshot = snapshot;
                    Scheduler.SetConnected(true);
                    Scheduler.Tick(snapshot);
                }
            }
            RunsChanged?.Invoke(Scheduler.TakeEvents());
        }
        catch (Exception ex) { Store.Fail("调度已停止：" + ex.Message); Scheduler.SetPause(true, Managing || Interacting); }
        finally { ticking = false; if (!disposed) Notify(); }
    }
    public void Dispose()
    {
        disposed = true;
        _ = Monitor.ReleaseQueue();
        timer.Stop();
        timer.Tick -= Tick;
        // Pending writes use only the thread pool and must finish before releasing the instance mutex.
        Store.PendingHistory.GetAwaiter().GetResult();
    }
}
