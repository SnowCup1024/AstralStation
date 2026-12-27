namespace AstralStation.Launch;

internal sealed class HistoryViewModel(LaunchStore store)
{
    private readonly HistoryQuery query = new(store);
    private bool loading;
    private bool pending;
    public async Task<HistorySnapshot?> RefreshAsync(DateTime month, bool force)
    {
        pending |= force;
        if (loading) return null;
        loading = true;
        try
        {
            var refresh = pending;
            pending = false;
            var revision = store.Revision;
            var tasks = store.Tasks.ToArray();
            return await Task.Run(() => query.Read(month, refresh, revision, tasks));
        }
        finally { loading = false; }
    }
}
