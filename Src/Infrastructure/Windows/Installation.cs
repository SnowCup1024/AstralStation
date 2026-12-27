using Microsoft.Win32;

namespace AstralStation.Services;

public static class Installation
{
    public static string? InstalledExe
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\AstralStation");
            string? root = key?.GetValue("InstallDir") as string;
            if (root is null || !Path.IsPathFullyQualified(root)) return null;
            string exe = Path.Combine(root, "AstralStation.exe");
            return File.Exists(exe) && string.Equals(Path.GetFullPath(exe), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ? exe : null;
        }
    }
    public static bool Installed => InstalledExe is not null;
}
