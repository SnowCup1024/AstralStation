using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using AstralStation.Monitoring;

namespace AstralStation;

internal sealed partial class SteamLaunch
{
    public const string AppId = "4732690", GameName = "明日方舟：终末地";
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public sealed record Account(string Id, string Name) { public override string ToString() => Name + " · " + Id; }
    public sealed record Depot(string Id, string Manifest);
    public sealed record Metadata(string Name, string InstallDir, string Executable, string Build, List<Depot> Depots);
    public sealed class Settings
    {
        public string SteamPath { get; set; } = "";
        public string Account { get; set; } = "";
        public string Library { get; set; } = "";
        public string Launcher { get; set; } = "";
        public string GameDirectory { get; set; } = "";
        public string Arguments { get; set; } = "--game=endfield --reason=4";
        public int ExitGraceSeconds { get; set; } = 8;
        public int WaitForGameSeconds => SteamRuntime.StartupWaitSeconds;
        public string BridgeExecutable { get; set; } = "";
        public bool CloseOwnedLauncher { get; set; } = true;
        public Settings Clone() => (Settings)MemberwiseClone();
    }
    public sealed class Owned
    {
        public string Path { get; set; } = "";
        public string Kind { get; set; } = "";
        public string? Original { get; set; }
        public string Applied { get; set; } = "";
    }
    public sealed class Receipt { public List<Owned> Files { get; set; } = []; }
    public sealed record Change(string Path, byte[]? Before, byte[]? After, string Description);
    public sealed record Plan(List<Change> Changes, string Description);
    public string Root { get; }
    public string SteamRoot { get; private set; } = "";
    public Settings Config { get; set; }
    public Metadata? Latest { get; private set; }
    public string? Draft { get; private set; }
    private string? draftLibrary;
    private readonly Action checkSteamClosed;
    public List<Account> Accounts { get; private set; } = [];
    public List<string> Libraries { get; private set; } = [];
    public string ConfigPath => Path.Combine(Root, "config.json");
    private string ReceiptPath => Path.Combine(Root, "original.json");
    public string AcfPath => Under(Config.Library, "steamapps", $"appmanifest_{AppId}.acf");
    public string ExePath => Under(Config.Library, "steamapps", "common", Latest?.InstallDir ?? InstalledDirectory(), Latest?.Executable ?? "Endfield.exe");
    public string LocalConfigPath => Under(SteamRoot, "userdata", AccountId(Config.Account), "config", "localconfig.vdf");
    public string LaunchOptions => SteamBridge.Options(Config.BridgeExecutable, ConfigPath);
    private static readonly string[] OptionKeys = ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", AppId, "LaunchOptions"];
    public SteamLaunch(string? root = null, string? steamRoot = null, Action? checkSteamClosed = null)
    {
        this.checkSteamClosed = checkSteamClosed ?? SteamClosed;
        Root = CanonicalPath(root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AstralStation", "SteamLaunch", AppId));
        Config = File.Exists(ConfigPath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath), Json) ?? new() : new();
        Config.BridgeExecutable = SteamBridge.ExecutablePath;
        Config.Launcher = CanonicalPath(Config.Launcher); Config.GameDirectory = CanonicalPath(Config.GameDirectory);
        Config.Library = CanonicalPath(Config.Library);
        SetSteamRoot(steamRoot ?? (string.IsNullOrWhiteSpace(Config.SteamPath) ? SteamDiscovery.DetectSteam().FirstOrDefault() ?? "" : Config.SteamPath));
    }
    public void SetSteamRoot(string path)
    {
        SteamRoot = Config.SteamPath = CanonicalPath(path);
        string priorLibrary = Config.Library;
        RefreshLocations();
        if (!Accounts.Any(a => a.Id == Config.Account)) Config.Account = Accounts.FirstOrDefault()?.Id ?? "";
        var existing = Libraries.Where(l => File.Exists(Under(l, "steamapps", $"appmanifest_{AppId}.acf"))).ToList();
        if (existing.Count == 1) Config.Library = existing[0];
        else if (!Libraries.Contains(Config.Library, StringComparer.OrdinalIgnoreCase)) Config.Library = Libraries.FirstOrDefault() ?? "";
        if (!string.Equals(priorLibrary, Config.Library, StringComparison.OrdinalIgnoreCase)) { Latest = null; Draft = null; draftLibrary = null; }
    }
    public void RefreshLocations()
    {
        Accounts.Clear(); Libraries.Clear();
        if (!Path.IsPathFullyQualified(SteamRoot) || !File.Exists(Path.Combine(SteamRoot, "steam.exe"))) return;
        var login = Path.Combine(SteamRoot, "config", "loginusers.vdf");
        if (File.Exists(login))
        {
            var users = new Kv(File.ReadAllText(login)).Find("users");
            foreach (var user in (users?.Children ?? []).OrderByDescending(n => n.Get("MostRecent") == "1"))
            {
                if (!ulong.TryParse(user.Key, out ulong steamId) || steamId <= 76561197960265728UL) continue;
                string id = (steamId - 76561197960265728UL).ToString();
                if (File.Exists(Under(SteamRoot, "userdata", id, "config", "localconfig.vdf"))) Accounts.Add(new(id, user.Get("PersonaName") ?? user.Get("AccountName") ?? id));
            }
        }
        Libraries.Add(SteamRoot);
        string libraries = Path.Combine(SteamRoot, "steamapps", "libraryfolders.vdf");
        if (File.Exists(libraries))
            foreach (var item in new Kv(File.ReadAllText(libraries)).Find("libraryfolders")?.Children ?? [])
            {
                string? path = item.Get("path");
                if (path is not null && Path.IsPathFullyQualified(path) && Directory.Exists(Path.Combine(path, "steamapps")) && !Libraries.Contains(path, StringComparer.OrdinalIgnoreCase)) Libraries.Add(CanonicalPath(path));
            }
    }
    internal static string CanonicalPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string full = Path.GetFullPath(path), current = Path.GetPathRoot(full)!;
        if (current.Length >= 2 && current[1] == ':') current = char.ToUpperInvariant(current[0]) + current[1..];
        foreach (string part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            string? actual = Directory.Exists(current) ? Directory.EnumerateFileSystemEntries(current, part, new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 }).FirstOrDefault() : null;
            current = actual ?? Path.Combine(current, part);
        }
        return current;
    }
    public void Require(string action)
    {
        if (action == "options") throw new InvalidOperationException("启动选项只支持复制，请在 Steam 中手动填写。");
        if (!Path.IsPathFullyQualified(SteamRoot) || !File.Exists(Path.Combine(SteamRoot, "steam.exe"))) throw new InvalidOperationException("请先选择或检测 Steam 路径。");
        if (!Accounts.Any(a => a.Id == Config.Account)) throw new InvalidOperationException("请先选择 Steam 账号。");
        if (action == "exe" && PlaceholderStatus().BlockReason is string reason) throw new InvalidOperationException(reason);
        ValidatePaths(inspectOnly: action == "inspect-exe");
        if (action is "generate" or "acf" or "runtime")
            if (!File.Exists(ExePath)) throw new InvalidOperationException("请先生成游戏 EXE 占位文件。");
        if (action == "runtime")
            if (!File.Exists(AcfPath)) throw new InvalidOperationException("请先应用 ACF 安装清单。");
        if (action == "acf" && Draft is null) throw new InvalidOperationException("请先获取最新数据并生成 ACF。");
    }
    public string? BlockReason(string action)
    {
        try { Require(action); return null; }
        catch (Exception ex) { return ex.Message; }
    }
    public (string Text, string? BlockReason, bool NonEmpty) PlaceholderStatus()
    {
        string path = ExePath;
        if (!File.Exists(path)) return ("当前不存在", null, false);
        long size = new FileInfo(path).Length;
        string sizeText = size == 0 ? "0 B" : $"{size / 1024d:0.###} KB";
        return ($"当前已存在 {sizeText} 的 {Path.GetFileName(path)} 文件", size == 0 ? "已存在，不需要生成" : "已有非空EXE文件，请检查", size != 0);
    }
    private static string AccountId(string value) => Regex.IsMatch(value, "^[1-9][0-9]{0,9}$") ? value : throw new InvalidOperationException("请选择 Steam 账号。");
    internal static string Under(string root, params string[] parts)
    {
        if (!Path.IsPathFullyQualified(root)) throw new InvalidOperationException("请选择有效的完整路径。");
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        foreach (string part in parts)
        {
            if (string.IsNullOrWhiteSpace(part) || Path.IsPathRooted(part) || part.Split('\\', '/').Any(p => p is ".." or "." || p.Length == 0 || p.EndsWith(' ') || p.EndsWith('.') || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase)))
                throw new InvalidOperationException("路径包含无效目录或越界内容。");
        }
        string result = Path.GetFullPath(Path.Combine([fullRoot, .. parts]));
        if (!result.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("目标路径超出所选目录。");
        NoLinks(result);
        return CanonicalPath(result);
    }
    internal static void NoLinks(string path)
    {
        for (string? item = Path.GetFullPath(path); item is not null; item = Path.GetDirectoryName(item))
        {
            if ((File.Exists(item) || Directory.Exists(item)) && (File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("目标路径经过符号链接或目录联接，无法安全修改：" + item);
        }
    }
    private string InstalledDirectory()
    {
        if (!File.Exists(AcfPath)) return "Arknights Endfield";
        return ReadAcf().Get("installdir") ?? throw new InvalidOperationException("ACF 缺少 installdir，已停止修改。");
    }
    private Kv.Node ReadAcf()
    {
        var state = new Kv(File.ReadAllText(AcfPath)).Find("AppState") ?? throw new InvalidOperationException("ACF 缺少 AppState。");
        if (state.Get("appid") != AppId) throw new InvalidOperationException("ACF 的 appid 与终末地不符。");
        if (!ulong.TryParse(state.Get("SizeOnDisk"), out ulong size)) throw new InvalidOperationException("ACF 的 SizeOnDisk 缺失或无效，已停止修改。");
        return state;
    }
    public string AcfStatus(bool verified)
    {
        if (!File.Exists(AcfPath)) return "当前不存在，可获取、生成并应用。";
        var state = ReadAcf();
        if (ulong.Parse(state.Get("SizeOnDisk")!) != 0) return "当前已存在文件，SizeOnDisk 并非为 0，请卸载 Steam 版本。";
        if (!verified || Latest is null) return "当前已存在文件";
        return state.Get("buildid") == Latest.Build ? "当前已存在文件，已为最新游戏版本。" : "当前已存在文件，已非最新游戏版本，请及时更新。";
    }
    public async Task Fetch(bool generate = true)
    {
        if (generate) Require("generate");
        Latest = null; Draft = null;
        string json = await SteamMetadataClient.DownloadAsync();
        AcceptMetadata(json, generate);
    }
    internal void AcceptMetadata(string json, bool generate)
    {
        Latest = SteamMetadataClient.ParseMetadata(json);
        if (generate) { Draft = GenerateAcf(Latest); draftLibrary = Config.Library; }
    }
    internal string GenerateAcf(Metadata metadata)
    {
        GuardInstallation();
        var acf = new Kv(File.Exists(AcfPath) ? File.ReadAllText(AcfPath) : "\"AppState\"\n{\n}\n");
        // Public universe; fully installed placeholder. No payload has been downloaded.
        var fields = new Dictionary<string, string> { ["appid"] = AppId, ["Universe"] = "1", ["name"] = metadata.Name,
            ["StateFlags"] = "4", ["installdir"] = metadata.InstallDir, ["SizeOnDisk"] = "0", ["buildid"] = metadata.Build,
            ["LastUpdated"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ["AutoUpdateBehavior"] = "1" };
        // 1 = only update on launch; it is not a fictitious "never update" flag.
        foreach (var pair in fields) acf = new Kv(acf.Set(["AppState", pair.Key], pair.Value));
        string depotText = "{\n" + string.Join("\n", metadata.Depots.Select(d => $"\t\t\"{d.Id}\"\n\t\t{{\n\t\t\t\"manifest\" \"{d.Manifest}\"\n\t\t\t\"size\" \"0\"\n\t\t}}")) + "\n\t}";
        return acf.SetRaw(["AppState", "InstalledDepots"], depotText);
    }
    private void GuardInstallation()
    {
        if (!Libraries.Contains(Config.Library, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("所选位置不是 Steam 已登记的安装位置。");
        foreach (string library in Libraries)
            if (!string.Equals(library, Config.Library, StringComparison.OrdinalIgnoreCase) && File.Exists(Under(library, "steamapps", $"appmanifest_{AppId}.acf"))) throw new InvalidOperationException("另一个 Steam 安装位置已有终末地清单，请选择该位置。");
        if (File.Exists(AcfPath) && ulong.Parse(ReadAcf().Get("SizeOnDisk")!) != 0) throw new InvalidOperationException("SizeOnDisk 并非为 0，请卸载 Steam 版本。已拒绝应用。");
        if (File.Exists(ExePath) && new FileInfo(ExePath).Length != 0) throw new InvalidOperationException("危险：目标 EXE 是非空文件。已拒绝生成和应用，绝不会清空现有程序。\n" + ExePath);
        if (File.Exists(AcfPath))
        {
            string prior = Under(Config.Library, "steamapps", "common", InstalledDirectory(), "Endfield.exe");
            if (File.Exists(prior) && new FileInfo(prior).Length != 0) throw new InvalidOperationException("现有 Steam 安装目录包含非空 EXE，已拒绝修改。\n" + prior);
        }
    }
    public void ValidatePaths(bool inspectOnly = false)
    {
        if (inspectOnly)
        {
            if (!Libraries.Contains(Config.Library, StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("所选位置不是 Steam 已登记的安装位置。");
        }
        else GuardInstallation();
        foreach (string path in new[] { Config.Launcher, Path.Combine(Config.GameDirectory, "Endfield.exe") })
        {
            if (!Path.IsPathFullyQualified(path) || !File.Exists(path) || new FileInfo(path).Length == 0) throw new InvalidOperationException("未找到有效程序：" + path);
            NoLinks(path);
        }
        if (!Path.GetFileName(Config.Launcher).Equals("Launcher.exe", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请选择鹰角官方启动器 Launcher.exe。");
        if (Config.GameDirectory.Split('\\', '/').Contains("steamapps", StringComparer.OrdinalIgnoreCase)) throw new InvalidOperationException("请选择国服游戏目录，不能使用 Steam 游戏目录。");
        if (Config.Arguments.Any(c => c is '\r' or '\n' or '\0') || Config.ExitGraceSeconds is < 2 or > 60) throw new InvalidOperationException("启动参数无效；退出等待应为 2–60 秒，游戏启动最多等待 60 秒。");
        if (!File.Exists(Config.BridgeExecutable)) throw new FileNotFoundException("无窗口 Steam 等待程序缺失，请重新安装星间驿站。", Config.BridgeExecutable);
    }
    internal SteamLaunch Snapshot()
    {
        var copy = (SteamLaunch)MemberwiseClone();
        copy.Config = Config.Clone();
        copy.Accounts = [.. Accounts]; copy.Libraries = [.. Libraries];
        return copy;
    }
    internal void UseVersion(SteamLaunch snapshot)
    {
        if (snapshot.Latest is null) return;
        if (Latest is not null && Latest.Build != snapshot.Latest.Build) { Draft = null; draftLibrary = null; }
        Latest = snapshot.Latest;
    }
    public string? CurrentOptions() => new Kv(File.ReadAllText(LocalConfigPath)).Find(OptionKeys)?.Value;
    private Receipt ReadReceipt()
    {
        var receipt = File.Exists(ReceiptPath) ? JsonSerializer.Deserialize<Receipt>(File.ReadAllText(ReceiptPath), Json) ?? throw new InvalidOperationException("配置备份损坏。") : new();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in receipt.Files)
        {
            bool allowed = item.Kind switch
            {
                "script" => item.Path.Equals(Path.Combine(Root, "launch.ps1"), StringComparison.OrdinalIgnoreCase),
                "config" => item.Path.Equals(ConfigPath, StringComparison.OrdinalIgnoreCase),
                "acf" => Libraries.Any(l => item.Path.Equals(Under(l, "steamapps", $"appmanifest_{AppId}.acf"), StringComparison.OrdinalIgnoreCase)),
                "exe" => Libraries.Any(l => item.Path.StartsWith(Under(l, "steamapps", "common") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) && Path.GetFileName(item.Path).Equals("Endfield.exe", StringComparison.OrdinalIgnoreCase),
                "options" => Accounts.Any(a => item.Path.Equals(Under(SteamRoot, "userdata", a.Id, "config", "localconfig.vdf"), StringComparison.OrdinalIgnoreCase)),
                _ => false
            };
            if (!allowed || !seen.Add(Path.GetFullPath(item.Path))) throw new InvalidOperationException("原始配置记录中的路径无效或重复，已拒绝修改：" + item.Path);
            NoLinks(item.Path);
        }
        return receipt;
    }
    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);
    internal static byte[]? ReadBytes(string path) => File.Exists(path) ? File.ReadAllBytes(path) : null;
    internal static bool Equal(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
    private static void SteamClosed()
    {
        foreach (string name in new[] { "steam", "steamwebhelper" })
        {
            var processes = Process.GetProcessesByName(name);
            bool running = processes.Length > 0;
            foreach (var process in processes) process.Dispose();
            if (running) throw new InvalidOperationException("请完全退出 Steam 后再应用配置，避免 Steam 覆盖改动。");
        }
    }
    public Plan Prepare(string action)
    {
        Require(action);
        NoLinks(Root);
        var receipt = ReadReceipt(); var changes = new List<Change>(); var details = new List<string>();
        void FileChange(string path, byte[] next, string kind, string label)
        {
            NoLinks(path);
            byte[]? before = ReadBytes(path);
            var owned = receipt.Files.SingleOrDefault(o => o.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (owned is not null && !Equal(before, Convert.FromBase64String(owned.Applied)) && kind != "acf") throw new InvalidOperationException("文件已被外部修改，已拒绝覆盖：" + path);
            if (owned is null) { owned = new() { Path = path, Kind = kind, Original = before is null ? null : Convert.ToBase64String(before) }; receipt.Files.Add(owned); }
            owned.Applied = Convert.ToBase64String(next);
            if (!Equal(before, next)) { changes.Add(new(path, before, next, label)); details.Add($"{label}\n{path}"); }
        }
        if (action is not ("exe" or "acf" or "runtime")) throw new InvalidOperationException("不支持的配置操作。");
        GuardInstallation();
        if (action == "exe")
        {
            if (Latest is null) throw new InvalidOperationException("请先获取最新数据，确认 Steam 的 EXE 目标路径。");
            FileChange(ExePath, [], "exe", "生成零字节 EXE");
        }
        if (action == "acf")
        {
            if (Latest is null || Draft is null || draftLibrary != Config.Library) throw new InvalidOperationException("请先点击“获取最新数据并生成”。");
            FileChange(AcfPath, Utf8(GenerateAcf(Latest)), "acf", $"{(File.Exists(AcfPath) ? "更新" : "应用")} ACF，buildid → {Latest.Build}，SizeOnDisk → 0");
        }
        if (action is "acf" or "runtime")
        {
            SteamBridge.RequireIdle(); ValidatePaths();
            FileChange(ConfigPath, Utf8(JsonSerializer.Serialize(Config, Json)), "config", $"保存启动设置\n官方启动器：{Config.Launcher}\n国服目录：{Config.GameDirectory}\n启动参数：{Config.Arguments}\n退出等待：{Config.ExitGraceSeconds} 秒\n关闭本次新开的启动器：{(Config.CloseOwnedLauncher ? "开启" : "关闭")}");
        }
        changes.Add(new(ReceiptPath, ReadBytes(ReceiptPath), Utf8(JsonSerializer.Serialize(receipt, Json)), "保存原始配置备份"));
        return new(changes, string.Join("\n\n", details));
    }
    public void Apply(Plan plan) => SteamFileTransaction.Apply(plan, ConfigPath, checkSteamClosed);
    public bool Configured() => ConfigurationStatus().Ready;
    internal (bool Ready, string Message) ConfigurationStatus()
    {
        try
        {
            ValidatePaths(); _ = ReadReceipt();
            if (!File.Exists(ExePath) || !File.Exists(AcfPath) || !File.Exists(ConfigPath)) return (false, "请完成空 EXE、ACF 和启动配置。");
            var saved = JsonSerializer.Deserialize<Settings>(File.ReadAllText(ConfigPath), Json) ?? throw new InvalidDataException("启动配置为空。");
            static bool SamePath(string? left, string? right) => !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
                && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);
            if (saved.BridgeExecutable?.EndsWith(@"\Monitor\AstralStation.Monitor.exe", StringComparison.OrdinalIgnoreCase) == true
                && !SamePath(saved.BridgeExecutable, Config.BridgeExecutable))
                return (false, "后台已移到安装根目录，请在第 4 步重新复制启动选项并粘贴到 Steam。");
            if (!SamePath(saved.SteamPath, Config.SteamPath) || saved.Account != Config.Account || !SamePath(saved.Library, Config.Library)
                || !SamePath(saved.Launcher, Config.Launcher) || !SamePath(saved.GameDirectory, Config.GameDirectory) || !SamePath(saved.BridgeExecutable, Config.BridgeExecutable)
                || saved.Arguments != Config.Arguments || saved.ExitGraceSeconds != Config.ExitGraceSeconds || saved.WaitForGameSeconds != Config.WaitForGameSeconds || saved.CloseOwnedLauncher != Config.CloseOwnedLauncher)
                return (false, "启动配置有未应用的更改，请在第 4 步保存。");
            if (ReadAcf().Get("StateFlags") != "4") return (false, "Steam 安装清单尚未就绪。");
            if (CurrentOptions()?.Trim() != LaunchOptions) return (false, "尚未从 Steam 文件检测到当前启动命令，请在 Steam 中保存启动选项；文件保存后会自动重新检测。");
            return (true, "配置已就绪。");
        }
        catch (Exception ex) { return (false, ex.GetBaseException().Message); }
    }
}
