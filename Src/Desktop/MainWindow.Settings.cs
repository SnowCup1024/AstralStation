using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using AstralStation.Services;
using AstralStation.Launch;

namespace AstralStation;

public sealed partial class MainWindow
{
    private FrameworkElement Settings()
    {
        var panel = Intro("设置", "外观", "");
        var theme = new ComboBox { Header = "应用主题", ItemsSource = new[] { "跟随系统", "浅色", "深色" }, SelectedIndex = (int)Root.RequestedTheme, MinWidth = 240 };
        theme.SelectionChanged += async (_, _) => { try { var next = session.Store.Settings.Clone(); next.Theme = theme.SelectedIndex switch { 1 => "Light", 2 => "Dark", _ => "Default" }; session.Store.SaveSettings(next); Root.RequestedTheme = (ElementTheme)theme.SelectedIndex; } catch (Exception ex) { await dialogs.Error(ex.Message); } };
        ((StackPanel)((Border)panel.Children[1]).Child).Children.Add(theme);
        panel.Children.Add(AppUpdates.Card(dialogs));
        var launch = new StackPanel { Spacing = 12 };
        launch.Children.Add(new TextBlock { Text = "启动管理", Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        var autoClose = new ComboBox { ItemsSource = new[] { "保持打开", "倒计时 15 秒后退出" }, Width = 220 };
        var tray = new ComboBox { ItemsSource = new[] { "关闭", "最小化时收入托盘" }, Width = 220 };
        var closeToTray = new ComboBox { ItemsSource = new[] { "直接退出", "最小化" }, Width = 220 };
        var login = new ComboBox { ItemsSource = new[] { "关闭", "开启" }, Width = 220 };
        bool ready = false;
        void Sync()
        {
            ready = false;
            autoClose.SelectedIndex = session.Store.Settings.AutoClose ? 1 : 0;
            tray.SelectedIndex = session.Store.Settings.Tray ? 1 : 0;
            closeToTray.SelectedIndex = session.Store.Settings.CloseToTray ? 1 : 0;
            closeToTray.IsEnabled = session.Store.Settings.Tray;
            try { login.SelectedIndex = desktop.Startup.LoginEnabled ? 1 : 0; }
            catch (Exception ex) { loginError = ex.Message; login.SelectedIndex = 0; }
            ready = true;
        }
        void Row(string label, FrameworkElement control)
        {
            var row = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
            Grid.SetColumn(control, 1); row.Children.Add(control); launch.Children.Add(row);
        }
        Row("全部任务完成并退出后", autoClose);
        launch.Children.Add(new TextBlock { Text = "全部任务完成并退出后，自动倒计时 15 秒。只有手动打开时发现今日任务已全部完成，才默认保持打开。任务运行中、记录保存失败或正在操作弹窗时不会退出。", FontSize = 13, TextWrapping = TextWrapping.Wrap });
        Row("允许托盘后台运行", tray); Row("关闭窗口时", closeToTray); Row("Windows 登录时启动", login);
        var loginNotice = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Error };
        launch.Children.Add(loginNotice);
        void ShowLoginError() { loginNotice.Message = "登录启动未生效：" + loginError; loginNotice.IsOpen = loginError is not null; }
        async void Save(object sender, SelectionChangedEventArgs args)
        {
            if (!ready) return;
            var old = session.Store.Settings; var next = old.Clone();
            next.AutoClose = autoClose.SelectedIndex == 1; next.Tray = tray.SelectedIndex == 1; next.CloseToTray = next.Tray && closeToTray.SelectedIndex == 1;
            try { desktop.SetTray(next.Tray); session.Store.SaveSettings(next); }
            catch (Exception ex) { desktop.SetTray(old.Tray); await dialogs.Error(ex.Message); }
            finally { Sync(); session.Notify(); }
        }
        autoClose.SelectionChanged += Save; tray.SelectionChanged += Save; closeToTray.SelectionChanged += Save;
        login.SelectionChanged += async (_, _) =>
        {
            if (!ready) return;
            try { desktop.Startup.SetLogin(login.SelectedIndex == 1); loginError = null; }
            catch (Exception ex) { loginError = ex.Message; await dialogs.Error(ex.Message); }
            finally { Sync(); ShowLoginError(); }
        };
        Sync(); ShowLoginError();
        panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = launch });
        panel.Children.Add(new MonitorSettings(session.Store.Root, dialogs, monitor));
        var data = new StackPanel { Spacing = 12 };
        data.Children.Add(new TextBlock { Text = "本地数据", Style = (Style)Application.Current.Resources["SectionTitleStyle"] });
        data.Children.Add(new TextBlock { Text = session.Store.Root, IsTextSelectionEnabled = true });
        var openData = new Button { Content = "打开数据目录" };
        openData.Click += async (_, _) => { try { DesktopHost.OpenFolder(session.Store.Root); } catch (Exception ex) { await dialogs.Error(ex.Message); } };
        data.Children.Add(openData);
        data.Children.Add(new TextBlock { Text = "任务、状态和历史以 JSON 保存，并保留 .bak 备份。退出应用不会关闭游戏。", FontSize = 13 });
        panel.Children.Add(new Border { Style = (Style)Application.Current.Resources["SectionCard"], Child = data });
        return new ScrollViewer { Content = panel, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }
}
