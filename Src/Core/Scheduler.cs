using AstralStation.Monitoring;
using System.Diagnostics;

namespace AstralStation.Launch;

public interface ILaunchState
{
    IReadOnlyList<LaunchTask> Tasks { get; }
    string? Error { get; }
    bool Done(LaunchTask task, DateTime now);
    void Mark(LaunchTask task, DateTime now);
    void Clear(string? id = null);
    void Log(string text);
    void Finish(string date, string id, DateTime ended);
}

public interface ILaunchProcesses
{
    void Launch(LaunchTask task);
}

// The caller serializes commands and ticks. Each run owns a snapshot of its task.
public sealed class Scheduler(ILaunchState store, ILaunchProcesses processes)
{
    private sealed class Run(LaunchTask task, double deadline)
    {
        public LaunchTask Task = task.Clone();
        public readonly HashSet<string> ProcessNames = task.ProcessNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        public double Deadline = deadline;
        public bool Running, Recorded, Ended;
        // Only launches issued by this instance may minimize or focus windows; never inherit this on handoff.
        public bool LaunchedHere;
        public DateTime? LaunchedAt;
        public string ClearedCycle = "", RecordId = "", RecordDate = "";
        public long Serial;
    }
    public sealed record RunEvent(long Serial, LaunchTask Task, bool Started, bool LaunchedHere);
    private readonly Dictionary<string, string> attempted = [];
    private readonly Dictionary<string, Run> manual = [];
    private readonly List<Run> detached = [];
    private readonly List<RunEvent> events = [];
    private Run? active;
    private bool delay, paused;
    private double pausedAt;
    private long serial;
    public sealed record TransferRun(LaunchTask Task, double Remaining, bool Running, bool Recorded, DateTime? LaunchedAt, string ClearedCycle, string RecordId, string RecordDate);
    public sealed record Transfer(int Schema, bool Paused, bool Delay, TransferRun? Active, List<TransferRun> Manual, List<TransferRun> Detached, Dictionary<string, string> Attempted);
    public Transfer Capture()
    {
        TransferRun Copy(Run run) => new(run.Task.Clone(), Math.Max(0, run.Deadline - (delay && ReferenceEquals(run, active) && paused ? pausedAt : Clock)), run.Running, run.Recorded, run.LaunchedAt, run.ClearedCycle, run.RecordId, run.RecordDate);
        return new Transfer(1, UserPaused, delay, active is null ? null : Copy(active), manual.Values.Select(Copy).ToList(), detached.Select(Copy).ToList(), new(attempted));
    }

    public void Restore(Transfer value)
    {
        if (value.Schema != 1) throw new InvalidDataException("不支持的交接记录版本。");
        Run Copy(TransferRun item)
        {
            item.Task.Validate();
            return new(item.Task, Clock + item.Remaining) { Running = item.Running, Recorded = item.Recorded, LaunchedAt = item.LaunchedAt, ClearedCycle = item.ClearedCycle, RecordId = item.RecordId, RecordDate = item.RecordDate, Serial = ++serial };
        }
        active = value.Active is null ? null : Copy(value.Active); delay = value.Delay;
        foreach (var item in value.Manual) manual.Add(item.Task.Id, Copy(item));
        foreach (var item in value.Detached) detached.Add(Copy(item));
        foreach (var item in value.Attempted) attempted.Add(item.Key, item.Value);
        SetPause(value.Paused, false);
    }

    public bool Launching { get; private set; }
    public bool UserPaused { get; private set; }
    public bool Managing { get; private set; }
    public static double Seconds => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
    private double? disconnectedAt;
    private double stalled;
    private double Clock => (disconnectedAt ?? Seconds) - stalled;
    public void SetConnected(bool connected)
    {
        if (!connected) disconnectedAt ??= Seconds;
        else if (disconnectedAt is double start)
        {
            stalled += Seconds - start;
            disconnectedAt = null;
        }
    }
    public WatchTarget[] Targets()
    {
        var runs = manual.Values.Concat(detached);
        if (active != null) runs = runs.Append(active);
        var recording = runs.Where(r => r.LaunchedAt.HasValue && !r.Recorded)
            .Select(r => WatchTarget.KeyOf(r.Task)).ToHashSet();
        return runs.Select(r => r.Task).Concat(store.Tasks).DistinctBy(WatchTarget.KeyOf)
            .SelectMany(WatchTarget.For).Select(t => t with { Record = recording.Contains(t.Key) }).ToArray();
    }

    private static bool Present(LaunchTask task, WatchSnapshot snapshot) =>
        snapshot.Games.Any(g => g.Key == WatchTarget.KeyOf(task));
    private static bool Unknown(LaunchTask task, WatchSnapshot snapshot) =>
        snapshot.Uncertain.Contains(WatchTarget.KeyOf(task));
    private LaunchTask? Current(Run run) => store.Tasks.FirstOrDefault(t => t.Id == run.Task.Id && string.Equals(System.IO.Path.GetFullPath(t.Path), System.IO.Path.GetFullPath(run.Task.Path), StringComparison.OrdinalIgnoreCase) && run.ProcessNames.SetEquals(t.ProcessNames));
    public void SetPause(bool user, bool management)
    {
        UserPaused = user; Managing = management; bool next = user || management || store.Error is not null;
        if (next && !paused) pausedAt = Clock;
        if (!next && paused && active is not null && delay) active.Deadline += Clock - pausedAt;
        paused = next;
    }
    private void Detected(Run run, DateTime now, bool detachedRun = false)
    {
        var task = detachedRun ? null : Current(run);
        if (task is not null && run.ClearedCycle != task.Cycle(now) && (!run.Running || !store.Done(task, now))) { store.Mark(task, now); store.Log("检测到进程：" + task.Name); }
        if (!run.Running) { run.Serial = ++serial; events.Add(new(run.Serial, run.Task, true, run.LaunchedHere)); }
        run.Running = true;
    }
    private void Finished(Run run, DateTime now)
    {
        if (run.Ended) return;
        if (run.Recorded) store.Finish(run.RecordDate, run.RecordId, now);
        events.Add(new(run.Serial, run.Task, false, run.LaunchedHere)); run.Ended = true;
    }
    private void Completed(Run run, DateTime now) { if (Current(run) is { } task) attempted[task.Id] = task.Cycle(now); }
    private void Suppress(Run run) { if (Current(run) is { } task) { run.ClearedCycle = task.Cycle(DateTime.Now); attempted[task.Id] = run.ClearedCycle; } }
    private void Launch(Run run)
    {
        Launching = true;
        try { var started = DateTime.Now; processes.Launch(run.Task); run.LaunchedHere = true; run.LaunchedAt = started; run.Deadline = Clock + run.Task.TimeoutSeconds; }
        finally { Launching = false; }
    }
    public List<RunEvent> TakeEvents() { var result = events.ToList(); events.Clear(); return result; }
    public void Tick(WatchSnapshot snapshot)
    {
        if (Launching || disconnectedAt.HasValue || store.Error is not null) return;
        var now = DateTime.Now;
        foreach (var pair in manual.ToArray())
        {
            var run = pair.Value;
            if (Unknown(run.Task, snapshot)) continue;
            if (Present(run.Task, snapshot)) Detected(run, now);
            else if (run.Running || Clock >= run.Deadline) { if (run.Running) Finished(run, now); store.Log((run.Running ? "手动启动进程已退出：" : "手动启动检测超时：") + run.Task.Name); Completed(run, now); manual.Remove(pair.Key); }
        }
        foreach (var run in detached.ToArray())
        {
            if (Unknown(run.Task, snapshot)) continue;
            if (Present(run.Task, snapshot)) Detected(run, now, true);
            else if (run.Running || Clock >= run.Deadline) { if (run.Running) Finished(run, now); store.Log("原任务监测结束：" + run.Task.Name); detached.Remove(run); }
        }
        if (paused && (active is null || delay)) return;
        if (active is null)
        {
            foreach (var task in store.Tasks.Where(t => !manual.ContainsKey(t.Id)))
            {
                if (Unknown(task, snapshot)) return;
                if (Present(task, snapshot)) { active = new(task, Clock); delay = false; break; }
                if (!store.Done(task, now) && attempted.GetValueOrDefault(task.Id) != task.Cycle(now)) { active = new(task, Clock + task.DelaySeconds); delay = true; break; }
            }
        }
        if (active is not { } current || Unknown(current.Task, snapshot)) return;
        if (Present(current.Task, snapshot)) { Detected(current, now); delay = false; return; }
        if (current.Running) { Finished(current, now); store.Log("进程已退出：" + current.Task.Name); Completed(current, now); active = null; return; }
        if (Clock < current.Deadline) return;
        if (delay)
        {
            try { Launch(current); }
            catch (Exception ex) { store.Log("启动失败：" + current.Task.Name + " · " + ex.Message); Completed(current, now); active = null; return; }
            delay = false; store.Log("已发起启动，等待进程：" + current.Task.Name);
        }
        else { store.Log("检测超时，未记录完成：" + current.Task.Name); Completed(current, now); active = null; }
    }
    public void RunNow(LaunchTask task, WatchSnapshot snapshot)
    {
        if (Launching || store.Error is not null) throw new InvalidOperationException(store.Error ?? "正在启动程序。");
        if (disconnectedAt.HasValue || Unknown(task, snapshot) ||
            snapshot.Games.Any(g => g.Key == WatchTarget.KeyOf(task) && g.ConfirmingExit))
            throw new IOException("无法确认游戏进程，请稍后重试。");
        var existing = manual.GetValueOrDefault(task.Id) ?? (active?.Task.Id == task.Id && !delay ? active : null);
        if (existing is not null)
        {
            existing.ClearedCycle = "";
            if (!existing.Running || Present(existing.Task, snapshot)) return;
            Finished(existing, DateTime.Now); if (!manual.Remove(task.Id)) active = null;
        }
        var run = new Run(task, Clock + task.TimeoutSeconds);
        if (Present(task, snapshot)) Detected(run, DateTime.Now);
        else
        {
            try { Launch(run); } catch { attempted[task.Id] = task.Cycle(DateTime.Now); if (active?.Task.Id == task.Id) active = null; throw; }
            // Keep a completed cycle intact until a retry actually starts.
            if (store.Done(task, DateTime.Now)) store.Clear(task.Id);
            store.Log("手动启动，等待进程：" + task.Name);
        }
        if (active?.Task.Id == task.Id) active = null;
        attempted.Remove(task.Id); manual[task.Id] = run;
    }
    public void Reset()
    {
        store.Clear(); attempted.Clear(); foreach (var run in manual.Values) Suppress(run);
        if (active is not null) { if (delay) active = null; else Suppress(active); }
        SetPause(true, Managing); store.Log("全部重置，自动队列已暂停；已发起的任务继续监测。");
    }
    public void Changed()
    {
        if (active is not null) { if (delay) active = null; else if (Current(active) is null) { attempted.Remove(active.Task.Id); detached.Add(active); active = null; } }
        foreach (var pair in manual.ToArray()) if (Current(pair.Value) is null) { attempted.Remove(pair.Key); detached.Add(pair.Value); manual.Remove(pair.Key); }
        foreach (var id in attempted.Keys.Where(id => store.Tasks.All(t => t.Id != id)).ToArray()) attempted.Remove(id);
    }
    public void Skip(LaunchTask task) { attempted[task.Id] = task.Cycle(DateTime.Now); if (active?.Task.Id == task.Id && delay) active = null; store.Log("本周期跳过：" + task.Name); }
    public void Mark(LaunchTask task) { store.Mark(task, DateTime.Now); if (active?.Task.Id == task.Id && delay) active = null; store.Log("手动标记完成：" + task.Name); }
    public void Clear(LaunchTask task)
    {
        store.Clear(task.Id); attempted.Remove(task.Id); if (manual.TryGetValue(task.Id, out var run)) Suppress(run);
        if (active?.Task.Id == task.Id) { if (delay) active = null; else Suppress(active); }
        SetPause(true, Managing); store.Log("已清除完成并暂停队列：" + task.Name);
    }
    public bool AllDone => !Launching && active is null && manual.Count == 0 && detached.Count == 0 && store.Error is null && store.Tasks.Count > 0 && store.Tasks.All(t => store.Done(t, DateTime.Now));
    public (string Label, string Value, string Name) QueueDisplay
    {
        get
        {
            if (store.Error is not null) return ("队列已停止", "请检查", "");
            if (active is { } current)
            {
                if (delay) return (paused ? "已暂停" : "下一项", $"{Math.Max(0, Math.Ceiling(current.Deadline - (paused ? pausedAt : Clock)))} 秒", current.Task.Name);
                return (current.Running ? "运行中" : "等待进程", current.Running ? "监测中" : $"{Math.Max(0, Math.Ceiling(current.Deadline - Clock))} 秒", current.Task.Name);
            }
            var running = manual.Values.FirstOrDefault() ?? detached.FirstOrDefault();
            if (running is not null) return ("运行中", running.Running ? "监测中" : "等待进程", running.Task.Name);
            if (store.Tasks.Count == 0) return ("今日安排", "暂无任务", "");
            if (store.Tasks.All(t => store.Done(t, DateTime.Now))) return ("今日安排", "已完成", "");
            var upcoming = store.Tasks.FirstOrDefault(t => !store.Done(t, DateTime.Now) && attempted.GetValueOrDefault(t.Id) != t.Cycle(DateTime.Now));
            return (paused ? "已暂停" : "下一项", upcoming is null ? "暂无待办" : $"{upcoming.DelaySeconds} 秒", upcoming?.Name ?? "");
        }
    }
    public string Status(LaunchTask task, bool compact = false)
    {
        bool done = store.Done(task, DateTime.Now); var run = manual.GetValueOrDefault(task.Id) ?? (active?.Task.Id == task.Id && !delay ? active : null);
        if (run is not null) return run.Running ? "运行中" : "等待进程";
        if (done) return "";
        if (active?.Task.Id == task.Id && delay)
        {
            if (paused && compact) return "已暂停";
            return paused ? $"已暂停 · 剩余 {Math.Max(0, Math.Ceiling(active.Deadline - pausedAt))} 秒" : $"{Math.Max(0, Math.Ceiling(active.Deadline - Clock))} 秒后启动";
        }
        return attempted.GetValueOrDefault(task.Id) == task.Cycle(DateTime.Now) ? (compact ? "本周期已跳过，可重试" : "本周期已跳过 · 可重试") : "尚未启动";
    }
}
