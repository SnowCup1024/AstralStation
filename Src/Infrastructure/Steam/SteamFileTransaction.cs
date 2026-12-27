using AstralStation.Monitoring;
using System.Text.Json;
using static AstralStation.SteamLaunch;

namespace AstralStation;

internal static class SteamFileTransaction
{
    internal sealed class Builder(Receipt receipt)
    {
        private readonly List<Change> changes = [];
        private readonly List<string> details = [];

        public void Add(string path, byte[] next, string kind, string label)
        {
            NoLinks(path);
            byte[]? before = ReadBytes(path);
            var owned = receipt.Files.SingleOrDefault(o => o.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (owned is not null && !Equal(before, Convert.FromBase64String(owned.Applied)) && kind != "acf") throw new InvalidOperationException("文件已被外部修改，已拒绝覆盖：" + path);
            if (owned is null) { owned = new() { Path = path, Kind = kind, Original = before is null ? null : Convert.ToBase64String(before) }; receipt.Files.Add(owned); }
            owned.Applied = Convert.ToBase64String(next);
            if (!Equal(before, next)) { changes.Add(new(path, before, next, label)); details.Add($"{label}\n{path}"); }
        }

        public Plan Build(string receiptPath)
        {
            changes.Add(new(receiptPath, ReadBytes(receiptPath), JsonSerializer.SerializeToUtf8Bytes(receipt, Json), "保存原始配置备份"));
            return new(changes, string.Join("\n\n", details));
        }
    }

    public static void Apply(Plan plan, string configPath, Action checkSteamClosed)
    {
        if (plan.Changes.Any(c => c.Path.Equals(configPath, StringComparison.OrdinalIgnoreCase))) SteamBridge.RequireIdle();
        if (plan.Changes.Any(c => c.Path.EndsWith(".vdf", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("禁止写入 Steam 账号配置；启动选项只能复制后手动填写。");
        if (plan.Changes.Any(c => c.Path.EndsWith(".acf", StringComparison.OrdinalIgnoreCase))) checkSteamClosed();
        using var mutex = new Mutex(false, @"Local\AstralStation.SteamLaunch.Configure");
        bool acquired; try { acquired = mutex.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new InvalidOperationException("另一个配置操作正在进行。");
        var written = new List<Change>();
        try
        {
            foreach (var c in plan.Changes) { NoLinks(c.Path); if (!Equal(ReadBytes(c.Path), c.Before)) throw new InvalidOperationException("确认期间文件发生变化，请重新检查：" + c.Path); }
            foreach (var c in plan.Changes)
            {
                if (!Equal(ReadBytes(c.Path), c.Before)) throw new InvalidOperationException("写入前文件发生变化：" + c.Path);
                if (c.Before is null && c.After is { Length: 0 } && c.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(c.Path)!);
                    using var placeholder = new FileStream(c.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                }
                else Atomic(c.Path, c.After);
                written.Add(c);
            }
        }
        catch (Exception error)
        {
            var failures = new List<string>();
            foreach (var c in written.AsEnumerable().Reverse())
                try { if (!Equal(ReadBytes(c.Path), c.After)) throw new IOException("文件再次变化"); Atomic(c.Path, c.Before); } catch { failures.Add(c.Path); }
            throw new InvalidOperationException(error.Message + (failures.Count == 0 ? "\n未完成的变更已撤回。" : "\n以下文件需保留备份并手动恢复：\n" + string.Join("\n", failures)), error);
        }
        finally { mutex.ReleaseMutex(); }
    }
    private static void Atomic(string path, byte[]? bytes)
    {
        NoLinks(path);
        if (bytes is null) { if (File.Exists(path)) File.Delete(path); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
