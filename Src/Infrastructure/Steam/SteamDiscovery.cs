using System.Text.Json;
using Microsoft.Win32;
using static AstralStation.SteamLaunch;

namespace AstralStation;

internal static class SteamDiscovery
{
    public static List<string> DetectSteam()
    {
        var candidates = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && File.Exists(Path.Combine(path, "steam.exe")))
            {
                string full = CanonicalPath(path);
                if (!candidates.Contains(full, StringComparer.OrdinalIgnoreCase)) candidates.Add(full);
            }
        }
        Add(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string);
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            using var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using var key = hive.OpenSubKey(@"SOFTWARE\Valve\Steam");
            Add(key?.GetValue("InstallPath") as string);
        }
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
            foreach (string folder in new[] { "Steam", @"Games\Steam", @"Program Files (x86)\Steam", @"Program Files\Steam" }) Add(Path.Combine(drive.RootDirectory.FullName, folder));
        return candidates;
    }
    public static List<string> Detect(bool launcher, string hint)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        void Add(string? path) { if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path)) roots.Add(path); }
        if (File.Exists(hint)) Add(Path.GetDirectoryName(hint)); else Add(hint);
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
        {
            try
            {
            using var key = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = key.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            foreach (string child in uninstall?.GetSubKeyNames() ?? [])
            {
                try
                {
                using var entry = uninstall!.OpenSubKey(child);
                string name = entry?.GetValue("DisplayName") as string ?? "";
                if (!new[] { "Hypergryph", "鹰角", "终末地", "Endfield" }.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase)) || child.StartsWith("Steam App ")) continue;
                Add(entry?.GetValue("InstallLocation") as string);
                if (entry?.GetValue("DisplayIcon") is string icon) Add(Path.GetDirectoryName(icon.Trim('"').Split(",")[0].Trim('"')));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { errors.Add($"注册表 {child}：{ex.Message}"); }
            }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { errors.Add($"注册表 {hive}/{view}：{ex.Message}"); }
        }
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        foreach (string folder in new[] { "Hypergryph", "Hypergryph Launcher", @"Hypergryph\Hypergryph Launcher", @"Games\Hypergryph Launcher", @"Program Files\Hypergryph Launcher", @"Program Files (x86)\Hypergryph Launcher" }) Add(Path.Combine(drive.RootDirectory.FullName, folder));
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        foreach (string suffix in launcher ? new[] { "", "Hypergryph Launcher" } : new[] { "", @"games\Endfield Game", @"games\Arknights Endfield", @"games\EndField", "Endfield Game" })
        {
            string candidate = Path.Combine(root, suffix, launcher ? "Launcher.exe" : "Endfield.exe");
            if (!candidate.Split('\\', '/').Contains("steamapps", StringComparer.OrdinalIgnoreCase) && File.Exists(candidate) && new FileInfo(candidate).Length > 0) found.Add(CanonicalPath(launcher ? candidate : Path.GetDirectoryName(candidate)!));
        }
        if (found.Count == 0 && errors.Count > 0) throw new InvalidOperationException("未识别到安装路径，部分位置读取失败：\n" + string.Join("\n", errors.Distinct().Take(5)));
        return found.Order().ToList();
    }

}
