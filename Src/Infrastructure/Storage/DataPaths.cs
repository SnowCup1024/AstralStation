namespace AstralStation.Storage;

internal sealed class DataPaths(string root)
{
    public string Tasks => Path.Combine(root, "Launch", "Tasks.json");
    public string State => Path.Combine(root, "Launch", "State.json");
    public string Settings => Path.Combine(root, "Settings", "Application.json");
    public string Monitoring => Path.Combine(root, "Settings", "Monitoring.json");
    public string Active => Path.Combine(root, "Runtime", "Active.json");
    public string Handoff => Path.Combine(root, "Runtime", "Handoff.json");
    public string Logs => Path.Combine(root, "Logs");
    public string LaunchHistory => Path.Combine(root, "History", "Launch");
    public string MonitorHistory => Path.Combine(root, "History", "Monitor");
}
