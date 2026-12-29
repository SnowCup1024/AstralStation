using AstralStation.Services;
using AstralStation.Monitoring;
using System.Diagnostics;
using System.IO.Pipes;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

string[] arguments = Environment.GetCommandLineArgs();
if (AstralStation.Services.MonitorClient.HandleInstaller(arguments)) return;
if (arguments.Contains("--steam-bridge"))
{
    int configAt = Array.IndexOf(arguments, "--config");
    if (configAt < 0 || configAt + 1 >= arguments.Length) { Environment.ExitCode = 1; return; }
    string config = Path.GetFullPath(arguments[configAt + 1]);
    try { await new SteamSession(config).Run(); }
    catch (Exception ex) { SteamBridge.ReportError(config, ex); Environment.ExitCode = 1; }
    return;
}
int at = Array.IndexOf(arguments, "--data-dir");
string root = at >= 0 && at + 1 < arguments.Length ? Path.GetFullPath(arguments[at + 1]) : MonitorData.DefaultRoot;
string identity = MonitorData.Identity(root);
// A named mutex stays owned by this thread until the process exits; async continuations never release it.
using var singleton = new Mutex(true, "Local\\" + identity, out bool first);
if (!first) return;
using var cancellation = new CancellationTokenSource();
try { new AstralStation.Storage.DataPaths(root).Import(); }
catch (Exception ex) { Console.Error.WriteLine(ex.Message); Environment.ExitCode = 1; return; }
var engine = new MonitorEngine(root);
if (arguments.Contains("--on-demand")) engine.Hub.Change(new(WatchAction.Observe, []));
var server = Serve();
try { await engine.Run(cancellation.Token); }
catch (Exception ex) { engine.Error = ex.Message; Environment.ExitCode = 1; }
finally { cancellation.Cancel(); try { await server; } catch (OperationCanceledException) { } }

async Task Serve()
{
    while (!cancellation.IsCancellationRequested)
    {
        using var pipe = new NamedPipeServerStream(identity, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.WaitForConnectionAsync(cancellation.Token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            // Commands 1 and 2 remain compatible with installed maintenance helpers.
            byte[] request = new byte[1];
            if (await pipe.ReadAsync(request, timeout.Token) != 1) continue;
            if (request[0] == MonitorProtocol.Command)
            {
                var message = await MonitorProtocol.Read<WatchRequest>(pipe, timeout.Token);
                var error = message.Protocol != MonitorProtocol.Version ? "后台协议不匹配。" :
                    message.Targets is not { Length: <= 512 } || !Enum.IsDefined(message.Action) ? "监测请求无效。" : null;
                if (error == null && message.Targets.Any(t => t == null || string.IsNullOrWhiteSpace(t.Name) ||
                    string.IsNullOrEmpty(t.Key) || t.Path == null || t.ResetSeconds is < 0 or > 86399)) error = "监测目标无效。";
                var snapshot = engine.Hub.Snapshot;
                if (error == null && message.Action == WatchAction.Discover)
                {
                    try { snapshot = engine.Hub.Discover(message.Probe); }
                    catch (Exception ex) { error = ex.Message; }
                }
                else if (error == null && message.Action == WatchAction.Observe)
                {
                    error = await engine.Hub.Observe(message, timeout.Token);
                    snapshot = engine.Hub.Snapshot;
                }
                else if (error == null && message.Action != WatchAction.Query) engine.Hub.Change(message);
                await MonitorProtocol.Write(pipe, new WatchReply(MonitorProtocol.Version, engine.Status, snapshot, error), timeout.Token);
                continue;
            }
            if (request[0] is not (1 or 2)) continue;
            byte[] reply = JsonSerializer.SerializeToUtf8Bytes(engine.Status);
            await pipe.WriteAsync(reply, timeout.Token); await pipe.FlushAsync(timeout.Token);
            if (request[0] == 2) cancellation.Cancel();
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException) { }
    }
}
