using AstralStation.Launch;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;

namespace AstralStation.Services;

public sealed class Dialogs(Window window, FrameworkElement root, LaunchSession session)
{
    internal bool Classic { get; set; }
    public bool Busy { get; private set; }
    public IDisposable Interaction() => session.Interaction();
    public async Task<ContentDialogResult> Show(ContentDialog dialog, bool expand = false, double? preferredWidth = null)
    {
        if (Busy) return ContentDialogResult.None;
        Busy = true; using var scope = session.Interaction();
        dialog.XamlRoot = root.XamlRoot; dialog.RequestedTheme = root.ActualTheme;
        if (!Classic) dialog.CornerRadius = (CornerRadius)Application.Current.Resources["ModernRadius"];
        void Fit()
        {
            dialog.MaxWidth = root.ActualWidth * .9;
            dialog.MaxHeight = root.ActualHeight * .9;
            if (expand || preferredWidth.HasValue)
            {
                double width = Math.Min(preferredWidth ?? double.PositiveInfinity, root.ActualWidth * .9);
                double height = root.ActualHeight * .9;
                if (preferredWidth.HasValue) dialog.Resources["ContentDialogMinWidth"] = width;
                dialog.Resources["ContentDialogMaxWidth"] = width;
                dialog.Resources["ContentDialogMaxHeight"] = height;
                if (FindPart(dialog, "BackgroundElement") is { } panel)
                {
                    if (preferredWidth.HasValue) panel.MinWidth = width;
                    panel.MaxWidth = panel.Width = width;
                    panel.MaxHeight = height;
                    if (expand) panel.Height = height;
                }
                // Keep the popup host full-size so its centered surface has equal margins.
                dialog.MaxWidth = dialog.Width = root.ActualWidth;
                dialog.MaxHeight = dialog.Height = root.ActualHeight;
                if (expand && dialog.Content is ScrollViewer viewer) { viewer.Width = Math.Max(200, width - 64); viewer.Height = Math.Max(100, height - 170); }
            }
            if (dialog.Content is ScrollViewer form) form.MaxHeight = Math.Max(120, root.ActualHeight - 200);
        }
        void Resized(object sender, SizeChangedEventArgs args) => Fit();
        void Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
        {
            Fit();
            StyleCommands(sender);
        }
        void Loaded(object sender, RoutedEventArgs args) => StyleCommands(dialog);
        void StyleCommands(ContentDialog sender)
        {
            if (Classic) return;
            // WinUI shares the body padding with the command bar. Compact only the latter.
            if (FindPart(sender, "CommandSpace") is not Grid bar) return;
            bar.Padding = new Thickness(24, 12, 24, 12);
            bool single = string.IsNullOrEmpty(sender.PrimaryButtonText) && string.IsNullOrEmpty(sender.SecondaryButtonText);
            foreach (var button in bar.Children.OfType<Button>())
            {
                button.MinHeight = 40;
                button.CornerRadius = (CornerRadius)Application.Current.Resources["ModernRadius"];
                if (single && button.Name == "CloseButton")
                {
                    button.HorizontalAlignment = HorizontalAlignment.Right;
                    button.MinWidth = 104;
                }
            }
        }
        dialog.Loaded += Loaded;
        dialog.Opened += Opened;
        root.SizeChanged += Resized;
        Fit();
        try { return await dialog.ShowAsync(); }
        finally { dialog.Loaded -= Loaded; dialog.Opened -= Opened; root.SizeChanged -= Resized; Busy = false; }
    }
    private static FrameworkElement? FindPart(DependencyObject parent, string name)
    {
        if (parent is FrameworkElement element && element.Name == name) return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindPart(VisualTreeHelper.GetChild(parent, i), name) is { } found) return found;
        return null;
    }

    private FrameworkElement Message(string message)
    {
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 520 };
        if (Classic) return text;
        text.IsTextSelectionEnabled = true;
        return new ScrollViewer { Content = text, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    public Task Error(string message) => Show(new()
    {
        Title = "操作未完成",
        Content = Message(message),
        CloseButtonText = Classic ? "知道了" : "关闭"
    });

    public async Task<bool> Confirm(string title, string message) => await Show(new()
    {
        Title = title,
        Content = Message(message),
        PrimaryButtonText = Classic ? "确认" : title.StartsWith("重置", StringComparison.Ordinal) ? "重置" : title,
        CloseButtonText = "取消",
        DefaultButton = ContentDialogButton.Close
    }) == ContentDialogResult.Primary;
    public async Task<string?> Pick(params string[] extensions)
    {
        using var scope = session.Interaction(); var picker = new FileOpenPicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        foreach (var extension in extensions) picker.FileTypeFilter.Add(extension);
        return (await picker.PickSingleFileAsync())?.Path;
    }
    public async Task<string?> PickFolder()
    {
        using var scope = session.Interaction(); var picker = new FolderPicker(); picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        return (await picker.PickSingleFolderAsync())?.Path;
    }
    public static void Copy(string text) { var package = new DataPackage(); package.SetText(text); Clipboard.SetContent(package); Clipboard.Flush(); }
}
