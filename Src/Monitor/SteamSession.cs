using AstralStation;
using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

internal sealed class SteamSession(string configPath)
{
    private SteamRuntime runtime = null!;
    private ProcessIdentity identity = null!;
    private readonly string session = Guid.NewGuid().ToString("N");
    private volatile bool seen;
    private string state = "等待游戏启动";
    private string? error;
    private BridgeStatus Status => new(1, identity.Id, identity.Created, identity.Path, runtime.GamePath, session, seen, state, error);
    public async Task Run()
    {
        // The initial thread owns the gate until this WinExe process exits. No release on another async thread.
        using var gate = new Mutex(true, SteamBridge.GateName, out bool first);
        if (!first)
        {
            bool acquired; try { acquired = gate.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) return;
        }
        using var cancellation = new CancellationTokenSource();
        Process? ownedLauncher = null; Task? server = null;
        bool completed = false;
        try
        {
            runtime = SteamRuntime.Read(configPath);
            bool attachOnly = SteamBridge.TakeAttach(configPath, runtime.GamePath);
            identity = SteamBridge.Identity(Environment.ProcessId) ?? throw new IOException("无法读取 Steam 等待进程身份。");
            server = Serve(cancellation);
            var initial = SteamBridge.Find(runtime.GamePath);
            seen = attachOnly || initial.Processes.Count > 0;
            bool requestedLauncher = false;
            var startedAt = Stopwatch.StartNew(); double? absentAt = null;
            void OpenLauncher()
            {
                requestedLauncher = true;
                var launchers = SteamBridge.Find(runtime.Launcher);
                if (launchers.Processes.Count > 0 || launchers.Uncertain)
                { state = "等待现有启动器进入游戏"; return; }
                var started = Process.Start(new ProcessStartInfo(runtime.Launcher) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(runtime.Launcher)!, Arguments = runtime.Arguments });
                ownedLauncher = started;
            }
            if (!seen && !initial.Uncertain) OpenLauncher();
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
            do
            {
                var game = SteamBridge.Find(runtime.GamePath);
                if (game.Processes.Count > 0) { seen = true; absentAt = null; state = "游戏运行中"; error = null; }
                else if (game.Uncertain) { absentAt = null; error = "无法读取游戏进程身份，保持等待，请检查游戏与 Steam 的权限。"; }
                else if (seen)
                {
                    absentAt ??= startedAt.Elapsed.TotalSeconds; state = "等待游戏退出确认"; error = null;
                    if (startedAt.Elapsed.TotalSeconds - absentAt >= runtime.ExitGraceSeconds) { completed = true; break; }
                }
                else
                {
                    // If an initially inaccessible process disappears, launch only after its absence is confirmed.
                    if (!attachOnly && !requestedLauncher) OpenLauncher();
                    error = null;
                }
                // Identity/permission uncertainty must not bypass the initial launch timeout.
                if (!seen && startedAt.Elapsed.TotalSeconds >= runtime.WaitForGameSeconds)
                { SteamBridge.ReportError(configPath, new TimeoutException("60 秒内未确认游戏启动，Steam 等待进程已退出。")); break; }
            } while (await timer.WaitForNextTickAsync(cancellation.Token));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { SteamBridge.ReportError(configPath, ex); }
        finally
        {
            cancellation.Cancel();
            if (server is not null) try { await server; } catch (OperationCanceledException) { }
            if (ownedLauncher is not null)
            {
                try
                {
                    var game = SteamBridge.Find(runtime.GamePath);
                    if (completed && runtime.CloseOwnedLauncher && game.Processes.Count == 0 && !game.Uncertain && !ownedLauncher.HasExited) ownedLauncher.CloseMainWindow();
                }
                catch { }
                ownedLauncher.Dispose();
            }
        }
    }
    private async Task Serve(CancellationTokenSource cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            using var pipe = new NamedPipeServerStream(SteamBridge.PipeName(configPath), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try
            {
                await pipe.WaitForConnectionAsync(cancellation.Token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token); timeout.CancelAfter(TimeSpan.FromSeconds(2));
                byte[] command = new byte[1]; if (await pipe.ReadAsync(command, timeout.Token) != 1 || command[0] != 1) continue;
                await pipe.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(Status), timeout.Token); await pipe.FlushAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
            catch (IOException) { }
        }
    }
}
