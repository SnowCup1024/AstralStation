using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;

namespace AstralStation.Services;

// Only the client coordinates settings and login registration. This type owns transport and process control.
internal sealed class MonitorWorker(string root, string executable)
{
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
        var status = await Status(); if (status is null) return;
        await Send(2);
        try
        {
            using var worker = Process.GetProcessById(status.ProcessId);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await worker.WaitForExitAsync(timeout.Token);
            if (worker.ExitCode != 0) throw new IOException("后台退出时记录保存失败，请检查监测数据后重试。");
        }
        catch (ArgumentException) { }
    }
    public async Task Start()
    {
        if (!MonitorData.ReadConfig(root).Enabled) return;
        if (!File.Exists(executable)) throw new FileNotFoundException("后台监测程序缺失，请重新安装。", executable);
        var status = await Status();
        string version = FileVersionInfo.GetVersionInfo(executable).ProductVersion ?? "";
        if (status is not null)
        {
            if (ProductVersion.Compare(status.Version, version) >= 0) return;
            await Stop();
        }
        using var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, ArgumentList = { "--data-dir", root } });
        for (int attempt = 0; attempt < 12; attempt++)
        {
            if (await Status() is not null) return;
            if (process?.HasExited == true) break;
            await Task.Delay(150);
        }
        throw new IOException("后台监测未启动，请检查监测配置与安装目录。");
    }
}
