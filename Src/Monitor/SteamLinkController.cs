using AstralStation;
using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

internal sealed class SteamLinkController(Action<string>? request = null, Func<MonitorConfig>? readConfig = null)
{
    private DateTimeOffset? detected;
    private DateTimeOffset retryAfter;
    private int attempts;
    public string? State { get; private set; }
    public async Task Tick(MonitorConfig config, IReadOnlyCollection<MonitorGame> present, bool uncertain, DateTimeOffset now, CancellationToken cancellation = default)
    {
        if (!config.SteamLinkEnabled) { Reset(); return; }
        try
        {
            var runtime = SteamRuntime.Read(config.SteamLinkConfigPath);
            bool selected = config.Games.Any(g => string.Equals(g.Path, runtime.GamePath, StringComparison.OrdinalIgnoreCase) && g.ProcessName.Equals("Endfield", StringComparison.OrdinalIgnoreCase));
            if (!selected) { Reset(); State = "Steam 联动暂停：实际游戏路径已改变，请重新开启联动以同步监测。"; return; }
            bool running = present.Any(g => string.Equals(g.Path, runtime.GamePath, StringComparison.OrdinalIgnoreCase));
            if (!running) { if (!uncertain) Reset(); State = "Steam 联动已就绪，等待终末地运行。"; return; }
            var bridge = await SteamBridge.Query(config.SteamLinkConfigPath);
            if (bridge is not null) { State = bridge.Error ?? "Steam 等待进程持续运行中 · " + bridge.State; return; }
            if (SteamBridge.Running) { State = "已有 Steam 等待进程，正在等待登记；旧版脚本运行期间不重复启动。"; return; }
            if (detected is null)
            {
                detected = now;
                // Preserve the short Steam registration grace without another full process scan.
                await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
                if (SteamBridge.Running) return;
                var confirmed = SteamBridge.Find(runtime.GamePath);
                if (confirmed.Uncertain || confirmed.Processes.Count == 0) return;
                var current = readConfig?.Invoke() ?? config;
                if (!current.Enabled || !current.SteamLinkEnabled || current.SteamLinkConfigPath != config.SteamLinkConfigPath
                    || !current.Games.Any(g => string.Equals(g.Path, runtime.GamePath, StringComparison.OrdinalIgnoreCase))) return;
                now = DateTimeOffset.Now;
            }
            if (attempts >= 2) { State = "Steam 等待进程未出现，本次运行已停止重试。请检查 Steam 启动选项。"; return; }
            if (now < retryAfter) { State = "已请求 Steam 启动，正在等待进程登记…"; return; }
            var currentGame = SteamBridge.Find(runtime.GamePath);
            if (currentGame.Uncertain || currentGame.Processes.Count == 0) { State = "游戏已退出或身份无法确认，本轮不请求 Steam。"; return; }
            var setup = new SteamLaunch(Path.GetDirectoryName(config.SteamLinkConfigPath));
            if (!setup.Configured()) { State = "Steam 联动未生效：请在 Steam 游戏属性粘贴新版启动选项，确认 ACF 与空 EXE 已配置。"; return; }
            attempts++; retryAfter = now.AddSeconds(30);
            string uri = "steam://rungameid/" + SteamBridge.AppId;
            string ticket = SteamBridge.RequestAttach(config.SteamLinkConfigPath, runtime.GamePath);
            try
            {
                if (request is not null) request(uri);
                else using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })) { }
            }
            catch { SteamBridge.CancelAttach(config.SteamLinkConfigPath, ticket); throw; }
            State = "已请求 Steam 启动，等待进程将自动跟随游戏退出。";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) { State = "Steam 联动暂停：" + ex.Message; }
    }
    private void Reset() { detected = null; retryAfter = default; attempts = 0; State = null; }
}
