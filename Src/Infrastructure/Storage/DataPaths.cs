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

    public void Import()
    {
        Directory.CreateDirectory(root);
        string marker = Path.Combine(root, ".layout-v2");
        if (File.Exists(marker)) return;
        using var gate = new Mutex(false, @"Local\" + AstralStation.Monitoring.MonitorData.Identity(root) + ".Import");
        try { if (!gate.WaitOne(TimeSpan.FromSeconds(30))) throw new IOException("等待数据导入超时。"); }
        catch (AbandonedMutexException) { }
        try
        {
            if (File.Exists(marker)) return;
            Copy("config.json", Tasks);
            Copy("state.json", State);
            Copy("settings.json", Settings);
            Copy("Monitor/config.json", Monitoring);
            Copy("Monitor/active.json", Active);
            Copy("handoff.json", Handoff);
            foreach (string name in new[] { "runtime.log", "runtime.previous.log" })
            {
                try { Copy(name, Path.Combine(Logs, name)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { System.Diagnostics.Trace.WriteLine(ex); }
            }
            using var completed = File.Create(marker);
        }
        finally { gate.ReleaseMutex(); }
    }

    private void Copy(string name, string destination)
    {
        string source = Path.Combine(root, name);
        if (!File.Exists(source) || File.Exists(destination)) return;
        if (name.EndsWith(".json", StringComparison.Ordinal)) Copy(name + ".bak", destination + ".bak");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, temporary);
            File.Move(temporary, destination);
        }
        finally { File.Delete(temporary); }
    }
}
