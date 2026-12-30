using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace AstralStation.Launch;

internal sealed class LaunchViewModel(LaunchSession session,
    Func<string, string, Task<bool>> confirm,
    Func<LaunchTask, bool, bool, Task<IReadOnlyList<LaunchTask>?>> editTask, bool compact = false)
{
    public ObservableCollection<TaskRow> Library { get; } = [];
    public List<TaskRow> Queue { get; private set; } = [];
    public IRelayCommand Pause { get; } = new RelayCommand(session.TogglePause);

    public void Reload()
    {
        Queue = session.Store.Tasks.Select((t, i) => new TaskRow(t, i + 1, compact)).ToList();
        Library.Clear();
        foreach (var row in Queue) Library.Add(row);
    }

    public (int Total, int Done) Progress => (Queue.Count, Queue.Count(row => IsDone(row)));
    public bool IsDone(TaskRow row) => session.Store.Done(row.Task, DateTime.Now);
    public string Message => session.Store.Error ?? session.Store.HistoryError ?? session.MonitorError ?? session.Store.Warning ?? "";
    public bool Blocked => session.Store.Error is not null;
    public void Reset() => session.Execute(session.Scheduler.Reset);

    public void UpdateRows()
    {
        var now = DateTime.Now;
        foreach (var row in Queue)
        {
            row.Status = session.Scheduler.Status(row.Task, compact);
            row.Completion = $"今日{(session.Store.Done(row.Task, now) ? "已" : "未")}完成（{row.ResetLabel}重置）";
        }
    }

    public void Reorder()
    {
        if (!Library.Select(t => t.Id).SequenceEqual(session.Store.Tasks.Select(t => t.Id)))
            session.SaveTasks(Library.Select(t => t.Task).ToArray());
    }

    private LaunchTask? Current(string id) => session.Store.Tasks.FirstOrDefault(t => t.Id == id);
    public async Task Edit(string? id, bool options = false, string? path = null, LaunchTask? preset = null)
    {
        var task = id is null ? preset ?? new LaunchTask { Path = path ?? "", Name = path is null ? "" : System.IO.Path.GetFileNameWithoutExtension(path), ProcessNames = path?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ? [System.IO.Path.GetFileNameWithoutExtension(path)] : [] } : Current(id);
        if (task is null) return;
        var edited = await editTask(task, options, id is null); if (edited is null) return;
        var tasks = new List<LaunchTask>(session.Store.Tasks); int index = tasks.FindIndex(t => t.Id == id);
        if (id is null) tasks.AddRange(edited); else if (index >= 0) tasks[index] = edited[0]; else return;
        session.SaveTasks(tasks);
    }
    public async Task Action(string id, string action)
    {
        var task = Current(id); if (task is null) return;
        if (action is "edit" or "options") { await Edit(id, action == "options"); return; }
        if (action == "run")
        {
            if (!await confirm(session.Store.Done(task, DateTime.Now) ? "重试任务" : "启动任务", task.Name + "\n" + task.Path)) return;
            task = Current(id); if (task is null) return;
            await session.RunNow(task); return;
        }
        if (action is "mark" or "clear" or "delete")
        {
            if (!await confirm(action == "delete" ? "删除任务" : action == "mark" ? "标记完成" : "重置此任务进度", task.Name + (action == "delete" ? "\n已有程序和历史记录会保留。" : action == "clear" ? "\n清除此任务的今日完成状态并暂停自动队列，已发起的运行继续监测。其他任务进度保留。" : "\n手动修改不会生成启动历史。"))) return;
            task = Current(id); if (task is null) return;
        }
        if (action == "skip") { session.Execute(() => session.Scheduler.Skip(task)); return; }
        if (action == "mark") { session.Execute(() => session.Scheduler.Mark(task)); return; }
        if (action == "clear") { session.Execute(() => session.Scheduler.Clear(task)); return; }
        var tasks = new List<LaunchTask>(session.Store.Tasks); int index = tasks.FindIndex(t => t.Id == id);
        if (action == "delete") tasks.RemoveAt(index);
        else if (action == "duplicate") { var copy = task.Clone(); copy.Id = Guid.NewGuid().ToString(); copy.Name += compact ? "（副本）" : " · 副本"; tasks.Insert(index + 1, copy); }
        else if (action is "up" or "down") { int target = index + (action == "up" ? -1 : 1); if (target < 0 || target >= tasks.Count) return; (tasks[index], tasks[target]) = (tasks[target], tasks[index]); }
        session.SaveTasks(tasks);
    }
}

public sealed class TaskRow(LaunchTask task, int order, bool compact = false) : ObservableObject
{
    public LaunchTask Task => task;
    public string Name => compact ? Recommendations.DisplayTitle(task.Name) : task.Name;
    public string Id => task.Id;
    public string Path => task.Path;
    public int Order => order;
    public double SeparatorOpacity => Order > 1 ? 1 : 0;
    public string ResetLabel => $"{TimeSpan.FromSeconds(task.ResetSeconds):hh\\:mm}";
    public string ResetText => $"每日 {ResetLabel} 重置";
    public string QueueState => Status.Length == 0 ? "已完成" : Status;
    public string Detail => $"{ResetLabel}重置  启动前等待 {task.DelaySeconds} 秒";
    private string status = "", completion = "";
    public string Status { get => status; set { if (SetProperty(ref status, value)) OnPropertyChanged(nameof(QueueState)); } }
    public string Completion { get => completion; set => SetProperty(ref completion, value); }
}
