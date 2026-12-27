using AstralStation.Services;

namespace AstralStation;

internal sealed class SteamLaunchViewModel(SteamLaunch service, MonitorClient monitor)
{
    private int operationRevision;
    private readonly Dictionary<string, Task<bool>> versionChecks = new(StringComparer.OrdinalIgnoreCase);
    private bool checkingLink;

    public void BeginOperation() => operationRevision++;

    public string UpdateSelection(string? account, string? library, string launcher, string directory)
    {
        var config = service.Config;
        config.Account = account ?? "";
        config.Library = library ?? config.Library;
        config.Launcher = launcher.Trim().Trim('"');
        config.GameDirectory = directory.Trim().Trim('"');
        return string.IsNullOrWhiteSpace(config.GameDirectory) ? "" : Path.Combine(config.GameDirectory, "Endfield.exe");
    }

    public async Task<bool> CheckAutomaticLink()
    {
        if (checkingLink) return false;
        checkingLink = true;
        try
        {
            var snapshot = service.Snapshot();
            int revision = operationRevision;
            if (!await Task.Run(snapshot.Configured) || operationRevision != revision) return false;
            return await monitor.SetSteamLink(true, automatic: true);
        }
        finally { checkingLink = false; }
    }

    public async Task<bool> CheckVersion()
    {
        string library = service.Config.Library;
        if (!Path.IsPathFullyQualified(library)) return false;
        if (!versionChecks.TryGetValue(library, out var work))
            versionChecks[library] = work = ReadVersion(service.Snapshot(), library, operationRevision);
        try { return await work; }
        finally
        {
            if ((!work.IsCompletedSuccessfully || !work.Result) && versionChecks.GetValueOrDefault(library) == work)
                versionChecks.Remove(library);
        }
    }

    private async Task<bool> ReadVersion(SteamLaunch snapshot, string library, int revision)
    {
        await Task.Run(async () => { if (File.Exists(snapshot.AcfPath)) await snapshot.Fetch(false); });
        if (revision != operationRevision || !string.Equals(service.Config.Library, library, StringComparison.OrdinalIgnoreCase)) return false;
        service.UseVersion(snapshot);
        return true;
    }

    internal sealed record Status(string?[] Reasons, string?[] StepReasons, string Exe, string Acf,
        (string Text, string? BlockReason, bool NonEmpty) Placeholder, string AcfState,
        bool Exists, (bool Ready, string Message) Configuration);

    public Task<Status> ReadStatus(string[] actions, string[] prerequisites)
    {
        var snapshot = service.Snapshot();
        return Task.Run(() =>
        {
            var checks = actions.Concat(prerequisites).Distinct().ToDictionary(action => action, snapshot.BlockReason);
            var reasons = actions.Select(action => checks[action]).ToArray();
            var stepReasons = prerequisites.Select(action => checks[action]).ToArray();
            string target = "", manifest = "", manifestState = "请先完成账号与路径配置。";
            if (Path.IsPathFullyQualified(snapshot.Config.Library))
            {
                manifest = snapshot.AcfPath;
                try { target = snapshot.ExePath; manifestState = snapshot.AcfStatus(snapshot.Latest is not null); }
                catch (Exception ex) { manifestState = ex.GetBaseException().Message; }
            }
            var placeholder = target.Length == 0 ? (Text: "当前不存在", BlockReason: (string?)null, NonEmpty: false) : snapshot.PlaceholderStatus();
            return new Status(reasons, stepReasons, target, manifest, placeholder,
                manifestState, File.Exists(manifest), snapshot.ConfigurationStatus());

        });
    }

    public async Task<SteamLaunch.Plan> Prepare(string action)
    {
        service.Require(action);
        if (action == "exe" && service.Latest is null) await service.Fetch(false);
        return await Task.Run(() => service.Prepare(action));
    }

    public Task Apply(SteamLaunch.Plan plan) => Task.Run(() => service.Apply(plan));
}

internal static class SteamChangePreview
{
    internal sealed record ComparedLine(string? Before, string? After, bool Changed);
    internal static IEnumerable<ComparedLine> CompareLines(string before, string after)
    {
        string[] Split(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var left = Split(before); var right = Split(after); int i = 0, j = 0;
        while (i < left.Length || j < right.Length)
        {
            if (i < left.Length && j < right.Length && left[i] == right[j]) { yield return new(left[i++], right[j++], false); continue; }
            int skipLeft = i < left.Length && j < right.Length ? Array.IndexOf(left, right[j], i, Math.Min(64, left.Length - i)) : -1;
            int skipRight = i < left.Length && j < right.Length ? Array.IndexOf(right, left[i], j, Math.Min(64, right.Length - j)) : -1;
            if (skipLeft >= 0 && (skipRight < 0 || skipLeft - i <= skipRight - j))
                while (i < skipLeft) yield return new(left[i++], null, true);
            else if (skipRight >= 0)
                while (j < skipRight) yield return new(null, right[j++], true);
            else yield return new(i < left.Length ? left[i++] : null, j < right.Length ? right[j++] : null, true);
        }
    }
}
