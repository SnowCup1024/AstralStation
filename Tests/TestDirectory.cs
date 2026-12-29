namespace AstralStation.Tests;

public abstract class TestDirectory : IDisposable
{
    protected string Root { get; } = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"))).FullName;

    public virtual void Dispose()
    {
        var path = new DirectoryInfo(Root);
        if (path.Exists && path.LinkTarget is null && path.Parent?.FullName == Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))
            path.Delete(true);
    }
}
