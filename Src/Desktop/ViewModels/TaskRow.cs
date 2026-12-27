using CommunityToolkit.Mvvm.ComponentModel;

namespace AstralStation.Launch;

public sealed class TaskRow(LaunchTask task, int order) : ObservableObject
{
    public LaunchTask Task => task;
    public string Name => task.Name;
    public string Id => task.Id;
    public string Path => task.Path;
    public int Order => order;
    public double SeparatorOpacity => Order > 1 ? 1 : 0;
    public string ResetLabel => $"{TimeSpan.FromSeconds(task.ResetSeconds):hh\\:mm}";
    public string Detail => $"{ResetLabel}重置  启动前等待 {task.DelaySeconds} 秒";
    private string status = "", completion = "";
    public string Status { get => status; set => SetProperty(ref status, value); }
    public string Completion { get => completion; set => SetProperty(ref completion, value); }
}
