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

    public void Publish(ObservedGame[] games, string[] uncertain)
    {
        var previous = Snapshot;
        if (previous.Games.SequenceEqual(games) && previous.Uncertain.SequenceEqual(uncertain)) return;
        Volatile.Write(ref snapshot, new(previous.Revision + 1, games, uncertain));
    }
}
