namespace AstralStation;

internal sealed class SteamLaunchViewModel(SteamLaunch service)
{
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
