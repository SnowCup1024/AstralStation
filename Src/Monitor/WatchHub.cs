using AstralStation.Monitoring;

internal sealed class WatchHub
{
    private Guid discovery;
    private long discoveryEnd;
    private HashSet<int> baseline = [];
    private readonly Dictionary<int, ProcessIdentity> family = [];

    // Diagnostic launch only. Never terminate processes found during discovery.
    public WatchSnapshot Discover(DiscoveryProbe? probe)
    {
        if (probe == null || probe.Session == Guid.Empty || !Path.IsPathFullyQualified(probe.Entry))
            throw new InvalidDataException("识别请求无效。");
        Interlocked.Exchange(ref expires, Environment.TickCount64 + 10000);
        var list = new AstralStation.Launch.WindowsProcessHost().Snapshot();
        if (probe.Session != discovery)
        {
            discovery = probe.Session;
            family.Clear();
            baseline = list.Select(p => p.Id).ToHashSet();
            discoveryEnd = Environment.TickCount64 + 20000;
            return WatchSnapshot.Empty;
        }
        if (Environment.TickCount64 > discoveryEnd) throw new TimeoutException("识别已结束。");
        if (probe.Launcher is { } launcher && !baseline.Contains(launcher.Id)) family.TryAdd(launcher.Id, launcher);
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var candidates = new Dictionary<int, ProcessIdentity>();
        foreach (var p in list.Where(p => !baseline.Contains(p.Id)))
        {
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(p.Id);
                if (process.SessionId == self.SessionId && SteamBridge.Identity(p.Id) is { } identity)
                    candidates[p.Id] = identity;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
        bool changed;
        do
        {
            changed = false;
            foreach (var p in list)
            {
                if (family.ContainsKey(p.Id) || !candidates.TryGetValue(p.Id, out var identity)) continue;
                bool child = family.TryGetValue(p.ParentId, out var parent) && parent.Created <= identity.Created &&
                    (!candidates.TryGetValue(parent.Id, out var current) || current.Created == parent.Created);
                if (child || identity.Path.Equals(probe.Entry, StringComparison.OrdinalIgnoreCase))
                { family[p.Id] = identity; changed = true; }
            }
        } while (changed);
        return new(0, family.Values.Where(p => candidates.GetValueOrDefault(p.Id) == p)
            .Select(p => new ObservedGame(Path.GetFileNameWithoutExtension(p.Path), p)).ToArray(), []);
    }

    private readonly SemaphoreSlim wake = new(0, 1);
    private long expires;
    private WatchTarget[] targets = [];
    public WatchTarget[] Targets => Leased ? Volatile.Read(ref targets) : [];
    public bool Leased => Environment.TickCount64 < Interlocked.Read(ref expires);
    private TaskCompletionSource<string?>? pending;
    public Task<string?> Observe(WatchRequest request, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetTargets(request);
        Volatile.Write(ref pending, completion);
        if (wake.CurrentCount == 0) wake.Release();
        return completion.Task.WaitAsync(token);
    }
    public TaskCompletionSource<string?>? BeginSample() => Interlocked.Exchange(ref pending, null);

    public void Change(WatchRequest request)
    {
        SetTargets(request);
        if (wake.CurrentCount == 0) wake.Release();
    }

    private void SetTargets(WatchRequest request)
    {
        if (request.Action is WatchAction.Observe or WatchAction.Release)
        {
            Volatile.Write(ref targets, request.Targets);
            Interlocked.Exchange(ref expires, request.Action == WatchAction.Release ? 0 : Environment.TickCount64 + 10000);
        }
    }

    public Task Wait(bool monitoring, CancellationToken token) =>
        wake.WaitAsync(monitoring || Leased ? 1000 : 30000, token);

    private WatchSnapshot snapshot = WatchSnapshot.Empty;
    public WatchSnapshot Snapshot => Volatile.Read(ref snapshot);

    private readonly Dictionary<string, long> missing = [];
    public void Publish(ObservedGame[] games, string[] uncertain)
    {
        var now = Environment.TickCount64;
        var keys = Targets.Select(t => t.Key).ToHashSet();
        var live = games.Select(g => g.Key).ToHashSet();
        var next = games.ToList();
        foreach (var previous in Snapshot.Games)
        {
            if (!keys.Contains(previous.Key) || live.Contains(previous.Key)) continue;
            if (uncertain.Contains(previous.Key)) { next.Add(previous with { ConfirmingExit = true }); continue; }
            missing.TryAdd(previous.Key, now);
            if (now - missing[previous.Key] < 2000) next.Add(previous with { ConfirmingExit = true });
        }
        foreach (var key in missing.Keys.ToArray())
            if (live.Contains(key) || !keys.Contains(key) || now - missing[key] >= 2000) missing.Remove(key);
        Update(next.ToArray(), uncertain);
    }

    private void Update(ObservedGame[] games, string[] uncertain)
    {
        var previous = Snapshot;
        if (previous.Games.SequenceEqual(games) && previous.Uncertain.SequenceEqual(uncertain)) return;
        Volatile.Write(ref snapshot, new(previous.Revision + 1, games, uncertain));
    }
}
