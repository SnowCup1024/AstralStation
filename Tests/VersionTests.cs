using System.Text.Json;
using AstralStation.Services;

namespace AstralStation.Tests;

public class VersionTests
{
    [Theory]
    [InlineData("1.0.0-alpha.108", "1.0.0-alpha.109", -1)]
    [InlineData("1.0.0-alpha.109", "1.0.0.109", 0)]
    [InlineData("2.0.2.10", "2.0.2.9", 1)]
    [InlineData("2.0.3.0", "2.0.2.99", 1)]
    [InlineData("2.0.2.1+local", "2.0.2.1", 0)]
    public void ComparesNumericComponents(string left, string right, int order)
    {
        Assert.Equal(order, Math.Sign(ProductVersion.Compare(left, right)));
        Assert.Equal(-order, Math.Sign(ProductVersion.Compare(right, left)));
    }

    [Theory]
    [InlineData("2.0.3.16", "v2.0 Beta 3.16")]
    [InlineData("2.1.1.1", "v2.1 Beta 1.1")]
    [InlineData("2.0.4.0", "")]
    public void TitleBarIdentifiesOnlyBetaBuilds(string version, string expected)
    {
        Assert.Equal(expected, ProductVersion.TitleBarVersion(Version.Parse(version)));
    }

    [Theory]
    [InlineData("2.0.3.35", "v2.0-Beta-3.md")]
    [InlineData("2.1.4.0", "v2.1-Release.md")]
    public void ChangelogFileFollowsReleaseStage(string version, string file)
    {
        Assert.Equal(file, ProductVersion.ChangelogFile(Version.Parse(version)));
    }

    [Fact]
    public void ChangelogGroupsPushesUnderTheirVersionAndOmitsMetadata()
    {
        using var log = new StringReader("""
            # 更新记录
            - 阶段概述
            ## v2.0 Beta 3.2 · 窗口
            **本次更新**

            - 窗口布局
            2026-12-25 15:00:00（UTC） · 提交
            - 任务栏
            ## 未填写
            ## v2.0 Beta 3.1 · 界面
            - 切换界面
            """);
        var entries = ProductVersion.ReadChanges(log).ToArray();
        Assert.Equal(2, entries.Length);
        Assert.Equal(("v2.0 Beta 3.2 · 窗口", "窗口布局\n\n任务栏"), entries[0]);
        Assert.Equal(("v2.0 Beta 3.1 · 界面", "切换界面"), entries[1]);
    }

    [Fact]
    public void CurrentBuildUsesTheSharedVersionAndChannel()
    {
        var current = typeof(VersionTests).Assembly.GetName().Version!;
        Assert.Equal(current, typeof(ProductVersion).Assembly.GetName().Version);
        var series = current.ToString(2);
        var suffix = current.Revision == 0 ? "Release" : $"Beta {current.Build}.{current.Revision}";
        Assert.Equal($"v{series} {suffix}", ProductVersion.Display(current));
        Assert.Equal(current.Revision != 0, ProductVersion.NewerFinal(current, Version.Parse(series)));
    }

    [Theory]
    [InlineData("2.0.2.18", "2.0", true)]
    [InlineData("2.0.3.0", "2.0", false)]
    [InlineData("2.1.1.1", "2.0", false)]
    [InlineData("2.0.3.0", "2.1", true)]
    public void OffersOnlyNewerStableSeries(string current, string series, bool offered)
    {
        var result = StableRelease.Select(Response(series), Version.Parse(current));
        if (offered) Assert.Equal($"v{series} Release", result?.Label);
        else Assert.Null(result);
    }

    [Fact]
    public void RejectsDraftsPreviewsWrongAssetsAndExternalLinks()
    {
        var current = new Version(2, 0, 1, 1);
        foreach (var response in new[] { Response(draft: true), Response(preview: true),
            Response(asset: "other.exe"), Response(asset: ""), Response(page: "https://example.org/releases/latest"),
            Response(title: "v2.0 Beta 3.1") })
            Assert.Null(StableRelease.Select(response, current));
    }

    private static JsonElement Response(string series = "2.0", bool draft = false, bool preview = false,
        string? asset = null, string? page = null, string? title = null) =>
        JsonSerializer.SerializeToElement(new
        {
            draft, prerelease = preview, name = title ?? $"v{series} Release",
            assets = asset == "" ? [] : new[] { new { name = asset ?? $"AstralStation-v{series}-Release-Setup.exe" } },
            html_url = page ?? StableRelease.Repository + "/releases/latest"
        });
}
