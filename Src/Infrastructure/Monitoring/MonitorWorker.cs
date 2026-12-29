using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using System.Text.Json;

namespace AstralStation.Services;

// Only the client coordinates settings and login registration. This type owns transport and process control.
internal sealed class MonitorWorker(string root, string executable)
{
    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int pid);
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    // UAC can change the token owner. Match the actual user SID and the installed
    // process (session, image and creation time) before sending the stop command.
    public static async Task<int> StopInstalled(string dataRoot, HashSet<ProcessIdentity> workers)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var pipe = new NamedPipeClientStream(".", MonitorData.Identity(dataRoot),
                PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(1500);
                if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out int pid)) return 12;
                using var worker = Process.GetProcessById(pid);
                if (!OpenProcessToken(worker.SafeHandle, 8, out var token)) return 12;
                using (token)
                using (var server = new WindowsIdentity(token.DangerousGetHandle()))
                using (var self = WindowsIdentity.GetCurrent())
                    if (self.User is null || self.User != server.User) return 12;
                var identity = SteamBridge.Identity(pid);
                if (identity is null || !workers.Contains(identity)) return 0;
                // Bind rollback to the image of the verified running process.
                string digest;
                using (var image = File.OpenRead(identity.Path))
                    digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(image));
                using var send = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await pipe.WriteAsync(new byte[] { 2 }, send.Token);
                var reply = await JsonSerializer.DeserializeAsync<MonitorStatus>(pipe, cancellationToken: send.Token);
                if (reply?.ProcessId != pid) return 13;
                using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                try { await worker.WaitForExitAsync(wait.Token); }
                catch (OperationCanceledException) { return 14; }
                if (worker.ExitCode != 0) return 15;
                Console.WriteLine($"{digest}|{dataRoot}");
                workers.Remove(identity);
                return 0;
            }
            catch (UnauthorizedAccessException) { return 12; }
            catch (System.ComponentModel.Win32Exception) { return 12; }
            catch (TimeoutException) { if (attempt == 1) return 0; } // A different data root may be active.
            catch (Exception ex) when (ex is IOException or JsonException or OperationCanceledException)
            {
                if (attempt == 1) return 13;
            }
        }
        return 13;
    }

    public async Task<MonitorStatus?> Status()
    {
        try { return await Send(1); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or TimeoutException) { return null; }
    }
    private async Task<MonitorStatus?> Send(byte command)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var pipe = new NamedPipeClientStream(".", MonitorData.Identity(root), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(timeout.Token);
        await pipe.WriteAsync(new byte[] { command }, timeout.Token); await pipe.FlushAsync(timeout.Token);
        return await JsonSerializer.DeserializeAsync<MonitorStatus>(pipe, cancellationToken: timeout.Token);
    }
    public async Task Stop()
    {
        var status = await Status();
        if (status is null)
        {
            if (!Mutex.TryOpenExisting(@"Local\" + MonitorData.Identity(root), out var running)) return;
            running.Dispose();
            throw new IOException("后台监测未响应，请稍后重试。");
        }
        try
        {
            using var worker = Process.GetProcessById(status.ProcessId);
            if (worker.HasExited) return;
            _ = worker.SafeHandle; // Keep the exit code available even if shutdown is immediate.
            if ((await Send(2))?.ProcessId != status.ProcessId) throw new IOException("后台进程已更改，请重试。");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await worker.WaitForExitAsync(timeout.Token);
            if (worker.ExitCode != 0) throw new IOException("后台退出时记录保存失败，请检查监测数据后重试。");
        }
        catch (ArgumentException) { }
    }
    public async Task Start(bool demand = false)
    {
        if (!demand && !MonitorData.ReadConfig(root).Enabled) return;
        if (!File.Exists(executable)) throw new FileNotFoundException("后台监测程序缺失，请重新安装。", executable);
        var status = await Status();
        string version = FileVersionInfo.GetVersionInfo(executable).ProductVersion ?? "";
        if (status is not null)
        {
            if (ProductVersion.Compare(status.Version, version) >= 0) return;
            await Stop();
        }
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, ArgumentList = { "--data-dir", root } };
        if (demand) start.ArgumentList.Add("--on-demand");
        using var process = Process.Start(start);
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (await Status() is not null) return;
            if (process?.HasExited == true) break;
            await Task.Delay(150);
        }
        throw new IOException("后台监测未启动，请检查监测配置与安装目录。");
    }
}
