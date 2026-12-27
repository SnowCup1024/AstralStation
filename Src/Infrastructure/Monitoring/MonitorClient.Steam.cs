using AstralStation.Monitoring;
using AstralStation.Launch;
using Microsoft.Win32;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace AstralStation.Services;

public sealed partial class MonitorClient
{
    internal static bool ShouldEnableSteamLink(MonitorConfig config) => !config.SteamLinkEnabled && string.IsNullOrWhiteSpace(config.SteamLinkConfigPath);
    public async Task<bool> SetSteamLink(bool enabled, bool automatic = false)
    {
        await lifecycle.WaitAsync();
        try
        {
            var previous = ReadConfig();
            if (automatic && (!Installation.Installed || !ShouldEnableSteamLink(previous))) return false;
            if (enabled && !Installation.Installed) throw new InvalidOperationException("请先安装星间驿站，再启用时长联动。");
            var next = JsonSerializer.Deserialize<MonitorConfig>(JsonSerializer.Serialize(previous))!;
            if (enabled)
            {
                bool ready = await Task.Run(() => new SteamLaunch(Path.GetDirectoryName(SteamConfigPath)).Configured());
                if (!ready)
                {
                    if (automatic) return false;
                    throw new InvalidOperationException("请先完成国服配置，并在 Steam 游戏属性中保存启动选项。");
                }
                previous = ReadConfig();
                if (automatic && !ShouldEnableSteamLink(previous)) return false;
                next = JsonSerializer.Deserialize<MonitorConfig>(JsonSerializer.Serialize(previous))!;
                var runtime = SteamRuntime.Read(SteamConfigPath);
                next.Games.RemoveAll(g => g.FromQueue && g.Path.Length == 0 && g.ProcessName.Equals("Endfield", StringComparison.OrdinalIgnoreCase));
                var game = next.Games.FirstOrDefault(g => string.Equals(g.Path, runtime.GamePath, StringComparison.OrdinalIgnoreCase));
                if (game is null)
                {
                    game = new MonitorGame { Path = runtime.GamePath, ProcessName = "Endfield", DisplayName = SteamLaunch.GameName };
                    game.ResetSeconds = RecommendedReset(new LaunchTask { Name = SteamLaunch.GameName, Path = runtime.GamePath, ProcessNames = ["Endfield"] });
                    next.Games.Add(game);
                }
                else game.ProcessName = "Endfield";
                next.Enabled = true;
            }
            next.SteamLinkEnabled = enabled;
            next.SteamLinkConfigPath = SteamConfigPath;
            using var registry = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
            string? command = registry.GetValue(Identity) as string;
            MonitorData.SaveConfig(root, next);
            try { RegisterLogin(); await StartCore(); }
            catch
            {
                MonitorData.SaveConfig(root, previous);
                if (command is null) registry.DeleteValue(Identity, false); else registry.SetValue(Identity, command);
                throw;
            }
            return true;
        }
        finally { lifecycle.Release(); }
    }
}
