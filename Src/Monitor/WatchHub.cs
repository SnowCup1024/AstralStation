using AstralStation.Monitoring;

internal sealed class WatchHub
{
    private readonly SemaphoreSlim wake = new(0, 1);
    private long expires;
    private WatchTarget[] targets = [];
    public WatchTarget[] Targets => Leased ? Volatile.Read(ref targets) : [];
    public bool Leased => Environment.TickCount64 < Interlocked.Read(ref expires);
    private TaskCompletionSource<string?>? pending;
    public Task<string?> Observe(WatchRequest request, CancellationToken token)
    {
        var completion = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Change(request with { Targets = request.Targets.ToArray() });
        Volatile.Write(ref pending, completion);
        if (wake.CurrentCount == 0) wake.Release();
        return completion.Task.WaitAsync(token);
    }
    public TaskCompletionSource<string?>? BeginSample() => Interlocked.Exchange(ref pending, null);

    public void Change(WatchRequest request)
    {
        if (request.Action is WatchAction.Observe or WatchAction.Release)
        {
            Volatile.Write(ref targets, request.Targets);
            Interlocked.Exchange(ref expires, request.Action == WatchAction.Release ? 0 : Environment.TickCount64 + 10000);
        }
        if (wake.CurrentCount == 0) wake.Release();
    }
    public Task Wait(CancellationToken token) => wake.WaitAsync(Leased ? 1000 : 30000, token);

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
