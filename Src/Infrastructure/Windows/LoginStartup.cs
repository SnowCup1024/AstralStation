using AstralStation.Launch;
using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace AstralStation.Services;

using static AstralStation.Services.DesktopHost;

public sealed class LoginStartup(string root)
{
    private readonly string identity = Identity(root);
    private static string LoginTarget(string dataRoot)
    {
        return Installation.InstalledExe ?? throw new InvalidOperationException("请先使用安装器安装星间驿站，再开启 Windows 登录启动。");
    }
    private static string StartupCommand(string dataRoot) => Quote(LoginTarget(dataRoot)) + " --data-dir " + Quote(dataRoot) + " --login-startup";
    private static string? RegisteredLoginTarget(string? command)
    {
        if (string.IsNullOrWhiteSpace(command) || command[0] != '"') return null;
        int end = command.IndexOf('"', 1);
        return end > 1 && Path.IsPathFullyQualified(command[1..end]) ? command[1..end] : null;
    }
    private static bool HasNewerLoginTarget(string command)
    {
        string? target = RegisteredLoginTarget(command);
        return target is not null && File.Exists(target) && ProductVersion.Compare(FileVersionInfo.GetVersionInfo(target).ProductVersion,
            typeof(DesktopHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion) > 0;
    }
    public bool LoginEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            string? command = key?.GetValue(identity) as string, target = RegisteredLoginTarget(command);
            if (target is null || !File.Exists(target) || !Installation.Installed) return false;
            string expected = Quote(target) + " --data-dir " + Quote(root) + " --login-startup";
            return string.Equals(command, expected, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(target, LoginTarget(root), StringComparison.OrdinalIgnoreCase) || HasNewerLoginTarget(command!));
        }
    }
    // Repair enabled entries only; installed updates keep the user-selected executable path.
    public static void RefreshLoginTarget(string dataRoot)
    {
        if (!Installation.Installed) return;
        string entry = Identity(dataRoot);
        using (var existing = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            if (existing?.GetValue(entry) is not string command || string.IsNullOrWhiteSpace(command) || HasNewerLoginTarget(command)) return;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        if (key?.GetValue(entry) is not string current || string.IsNullOrWhiteSpace(current) || HasNewerLoginTarget(current)) return;
        string next = StartupCommand(dataRoot);
        if (!string.Equals(current, next, StringComparison.OrdinalIgnoreCase)) key.SetValue(entry, next);
        if (!File.Exists(LoginTarget(dataRoot)) || !string.Equals(key.GetValue(entry) as string, next, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("登录启动登记更新后核验失败，请重新开启登录启动。");
    }
    public void SetLogin(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled) key.SetValue(identity, StartupCommand(root));
        else key.DeleteValue(identity, false);
    }
    public static void RemoveDefaultLogin()
    {
        if (Installation.InstalledExe is not string installed) return;
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
        foreach (var name in key?.GetValueNames() ?? [])
            if (name.StartsWith("AstralStation-", StringComparison.Ordinal) &&
                string.Equals(RegisteredLoginTarget(key!.GetValue(name) as string), installed, StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(name, false);
    }
}

public static class Installation
{
    public static string? InstalledExe
    {
        get
        {
            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                using var key = hive.OpenSubKey(@"Software\AstralStation");
                if (key?.GetValue("InstallDir") is not string root || !Path.IsPathFullyQualified(root)) continue;
                string exe = Path.GetFullPath(Path.Combine(root, "AstralStation.exe"));
                if (string.Equals(exe, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) && File.Exists(exe))
                    return exe;
            }
            return null;
        }
    }

    public static bool Installed => InstalledExe is not null;
}
