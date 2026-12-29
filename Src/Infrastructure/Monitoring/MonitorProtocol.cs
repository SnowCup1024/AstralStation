using AstralStation.Monitoring;
using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;

namespace AstralStation.Services;

internal static class MonitorProtocol
{
    public const byte Command = 3;
    public const int Version = 1;
    private const int Limit = 1024 * 1024;

    public static async Task Write<T>(Stream pipe, T value, CancellationToken token)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (data.Length > Limit) throw new InvalidDataException("监测消息过大。");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        await pipe.WriteAsync(header, token);
        await pipe.WriteAsync(data, token);
    }

    public static async Task<T> Read<T>(Stream pipe, CancellationToken token)
    {
        var header = new byte[4];
        await pipe.ReadExactlyAsync(header, token);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is < 1 or > Limit) throw new InvalidDataException("监测消息长度无效。");
        var data = new byte[size];
        await pipe.ReadExactlyAsync(data, token);
        return JsonSerializer.Deserialize<T>(data) ?? throw new InvalidDataException("监测消息为空。");
    }

    public static async Task<WatchReply> Exchange(string root, WatchRequest request, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var pipe = new NamedPipeClientStream(".", MonitorData.Identity(root), PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(1000, timeout.Token);
        await pipe.WriteAsync(new byte[] { Command }, timeout.Token);
        await Write(pipe, request, timeout.Token);
        var reply = await Read<WatchReply>(pipe, timeout.Token);
        if (reply.Protocol != Version || reply.Failure != null)
            throw new IOException(reply.Failure ?? "后台版本不匹配，请重新启动。");
        return reply;
    }
}
