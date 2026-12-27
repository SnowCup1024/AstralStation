using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AstralStation.Services;

public static class AppUpdates
{
    public const string Repository = "https://github.com/SnowCup1024/AstralStation";
    private static readonly Version Current = typeof(AppUpdates).Assembly.GetName().Version!;
    public static string DisplayVersion => Current.Revision == 0
        ? $"v{Current.ToString(2)} Release"
        : $"v{Current.ToString(2)} Beta {Current.Build}.{Current.Revision}";

    // Tags omit the round. Only a later stage or a stable release is distinguishable.
    private static Version? ReleaseOrder(string tag)
    {
        var match = Regex.Match(tag, @"^v([0-9]+\.[0-9]+)-(Release|Beta-([0-9]+))$");
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out var core)) return null;
        int stage = int.MaxValue;
        if (match.Groups[3].Success && !int.TryParse(match.Groups[3].Value, out stage)) return null;
        return new Version(core.Major, core.Minor, stage, 0);
    }
    public static string? InstalledExe
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\AstralStation");
            string? root = key?.GetValue("InstallDir") as string;
            if (root is null || !Path.IsPathFullyQualified(root)) return null;
            string exe = Path.Combine(root, "AstralStation.exe");
            return File.Exists(exe) && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase) ? exe : null;
        }
    }
    public static bool Installed => InstalledExe is not null;
    private static bool SetupName(string path) => Regex.IsMatch(Path.GetFileName(path), @"^AstralStation-v[0-9]+\.[0-9]+-(?:Release|Beta-[0-9]+)-Setup\.exe$", RegexOptions.CultureInvariant);
    private static void Open(string target) { using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
    public static Border Card(Dialogs dialogs)
    {
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "安装与更新", Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        var status = new TextBlock { Text = "安装和更新都使用同一个 Setup.exe。首次安装必须手动选择目录；更新可沿用已有安装位置，安装前会显示确认。卸载时可选择保留或删除本地数据。", TextWrapping = TextWrapping.Wrap };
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
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("AstralStation/" + Current);
                using var json = JsonDocument.Parse(await client.GetStringAsync("https://api.github.com/repos/SnowCup1024/AstralStation/releases?per_page=20"));
                var latest = Current.Revision == 0 ? new Version(Current.Major, Current.Minor, int.MaxValue, 0) : Current;
                releasePage = null;
                string label = "";
                foreach (var release in json.RootElement.EnumerateArray())
                {
                    string tag = release.GetProperty("tag_name").GetString() ?? "";
                    if (release.GetProperty("draft").GetBoolean() || ReleaseOrder(tag) is not Version version || version <= latest || !release.GetProperty("assets").EnumerateArray().Any(a => a.GetProperty("name").GetString() == $"AstralStation-{tag}-Setup.exe")) continue;
                    latest = version;
                    label = tag.Replace('-', ' ');
                    releasePage = release.GetProperty("html_url").GetString();
                }
                download.Visibility = releasePage is null ? Visibility.Collapsed : Visibility.Visible;
                status.Text = releasePage is null ? "没有可用的新版 Setup 安装包。" : "可更新至 " + label + "，请下载并运行同一个安装程序。";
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
