using AstralStation.Launch;
using System.Diagnostics;

namespace AstralStation.Monitoring;

internal sealed class ProcessCatalog
{
    private static readonly int Session = CurrentSession();
    private static int CurrentSession() { using var self = Process.GetCurrentProcess(); return self.SessionId; }
    public Dictionary<string, List<ProcessIdentity>> Candidates { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Uncertain { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static ProcessCatalog Capture(IEnumerable<string> names)
    {
        var result = new ProcessCatalog();
        foreach (var name in names) result.Candidates.TryAdd(name, []);
        if (result.Candidates.Count == 0) return result;
        foreach (var entry in new WindowsProcessHost().Snapshot())
        {
            if (!result.Candidates.TryGetValue(entry.Name, out var matches)) continue;
            try
            {
                using var process = Process.GetProcessById(entry.Id);
                if (process.SessionId != Session) continue;
                var identity = SteamBridge.Identity(entry.Id);
                if (identity == null) { if (!process.HasExited) result.Uncertain.Add(entry.Name); continue; }
                if (string.Equals(Path.GetFileNameWithoutExtension(identity.Path), entry.Name, StringComparison.OrdinalIgnoreCase))
                    matches.Add(identity);
            }
            catch (ArgumentException) { } // Already exited.
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            { result.Uncertain.Add(entry.Name); }
        }
        return result;
    }
}
