using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace AstralStation.Services;

public static class AppUpdates
{
    public const string Repository = StableRelease.Repository;
    private static readonly Version Current = typeof(AppUpdates).Assembly.GetName().Version!;
    public static string DisplayVersion => ProductVersion.Display(Current);

    internal static void BindTitleBarVersion(TextBlock label)
    {
        label.Text = ProductVersion.TitleBarVersion(Current);
        label.Visibility = label.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool SetupName(string path) => Regex.IsMatch(Path.GetFileName(path), @"^AstralStation-v[0-9]+\.[0-9]+-(?:Release|Beta-[0-9]+)-Setup\.exe$", RegexOptions.CultureInvariant);
    private static void Open(string target) { using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
    public static void Bind(Dialogs dialogs, TextBlock status, Button check, Button local, Button download)
    {
        string? releasePage = null;
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false; download.Visibility = Visibility.Collapsed;
            using var scope = dialogs.Interaction();
            try
            {
                var latest = await StableRelease.LatestAsync(Current);
                releasePage = latest?.Page;
                download.Visibility = releasePage is null ? Visibility.Collapsed : Visibility.Visible;
                status.Text = releasePage is null ? "没有可用的新版 Setup 安装包。" : "可更新至 " + latest!.Label + "，请下载并运行同一个安装程序。";
            }
            catch (Exception ex) { status.Text = "检查失败，可重试：" + ex.Message; }
            finally { check.IsEnabled = true; }
        };
        download.Click += async (_, _) => { try { if (releasePage is not null && releasePage.StartsWith(Repository + "/releases/", StringComparison.Ordinal)) Open(releasePage); } catch (Exception ex) { await dialogs.Error(ex.Message); } };
        local.Click += async (_, _) =>
        {
            try
            {
                string? file = await dialogs.Pick(".exe"); if (file is null) return;
                if (!SetupName(file)) throw new InvalidOperationException("请选择 AstralStation-版本-Setup.exe 安装包。");
                Open(file);
            }
            catch (Exception ex) { await dialogs.Error(ex.Message); }
        };
    }
}
