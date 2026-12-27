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

    private static bool SetupName(string path) => Regex.IsMatch(Path.GetFileName(path), @"^AstralStation-v[0-9]+\.[0-9]+-(?:Release|Beta-[0-9]+)-Setup\.exe$", RegexOptions.CultureInvariant);
    private static void Open(string target) { using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
    public static Border Card(Dialogs dialogs)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "安装与更新", Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        var status = new TextBlock { Text = "安装和更新都使用同一个 Setup.exe。首次安装可更改目录，更新沿用原位置，安装前会显示确认。卸载时可选择保留或删除本地数据。", TextWrapping = TextWrapping.Wrap };
        var check = new Button { Content = "检查更新" };
        var local = new Button { Content = "打开本地安装包" };
        var download = new Button { Content = "打开下载页", Visibility = Visibility.Collapsed };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(check); buttons.Children.Add(local); buttons.Children.Add(download);
        panel.Children.Add(status); panel.Children.Add(buttons);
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
        return new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = panel };
    }
}
