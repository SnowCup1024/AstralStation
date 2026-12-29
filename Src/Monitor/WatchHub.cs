using AstralStation.Monitoring;

internal sealed class WatchHub
{
    private WatchSnapshot snapshot = WatchSnapshot.Empty;
    public WatchSnapshot Snapshot => Volatile.Read(ref snapshot);

    public void Publish(ObservedGame[] games, string[] uncertain)
    {
        var previous = Snapshot;
        if (previous.Games.SequenceEqual(games) && previous.Uncertain.SequenceEqual(uncertain)) return;
        Volatile.Write(ref snapshot, new(previous.Revision + 1, games, uncertain));
    }
}
