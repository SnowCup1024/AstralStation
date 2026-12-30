using AstralStation.Launch;
using AstralStation.Monitoring;

namespace AstralStation.Tests;

public class HistoryTests : TestDirectory
{
    [Fact]
    public void CalendarShowsPlayTimeWithoutCollectionMetadata()
    {
        var record = Interval(0, 1320);
        record.Source = "启动队列、进程监测";
        record.Note = "已合并 2 段记录";
        var text = new HistoryText(record);
        Assert.Empty(text.DurationText);
        record.ObservedDuration = TimeSpan.Zero;
        Assert.Equal("0 秒", text.DurationText);
        record.ObservedDuration = TimeSpan.FromMinutes(22);
        Assert.Equal("22 分钟", text.DurationText);
        Assert.Equal("12:00:00 — 12:22:00", text.CalendarTime);
        record.EndTime = "";
        record.Note += " · 运行中";
        Assert.Equal("12:00:00 · 运行中", text.CalendarTime);
        record.Source = "进程监测 · 今日队列";
        record.Name = "A · B";
        var modern = new HistoryText(record, "，");
        Assert.Equal("12:00:00，运行中", modern.CalendarTime);
        Assert.Contains("已记录 22 分钟", modern.Summary);
        Assert.Contains("进程监测，今日队列", modern.CopyText);
        Assert.Contains("已合并 2 段记录，运行中", modern.CopyText);
        Assert.StartsWith("A · B", modern.CopyText);
        Assert.Contains(record.Source, text.CopyText);
        Assert.Equal("1 小时 25 分钟", HistoryText.Total(TimeSpan.FromMinutes(85), false));
        Assert.Equal("至少 22 分钟", HistoryText.Total(TimeSpan.FromMinutes(22), true));
        Assert.Equal("时长未知", HistoryText.Total(null, true));
    }

    private static readonly DateTime Noon = new(2024, 2, 29, 12, 0, 0, DateTimeKind.Local);

    private LaunchRecord Interval(int start, int end) => new()
    {
        Name = "Game", Path = Path.Combine(Root, "game.exe"), Date = "2024-02-29",
        Time = Noon.AddSeconds(start).ToString("yyyy-MM-dd HH:mm:ss"),
        EndTime = Noon.AddSeconds(end).ToString("yyyy-MM-dd HH:mm:ss")
    };

    [Theory]
    [InlineData(0, 600, 600)]
    [InlineData(300, 900, 900)]
    [InlineData(780, 1380, 1200)]
    [InlineData(200, 300, 600)]
    public void CountsOnlyTheUnionRegardlessOfInputOrder(int start, int end, int seconds)
    {
        var card = Assert.Single(CalendarMerger.Merge([Interval(start, end), Interval(0, 600)]));
        Assert.Equal(TimeSpan.FromSeconds(seconds), card.ObservedDuration);
    }

    [Fact]
    public void SeparatesDifferentGamesAndFiveMinuteGaps()
    {
        var other = Interval(0, 60);
        other.Path = Path.Combine(Root, "other.exe");
        Assert.Equal(3, CalendarMerger.Merge([other, Interval(0, 60), Interval(360, 420)]).Count);
    }

    [Theory]
    [InlineData(2024, 3, 1, 3, "2024-02-29")]
    [InlineData(2024, 3, 1, 4, "2024-03-01")]
    [InlineData(2025, 1, 1, 0, "2024-12-31")]
    public void UsesLocalResetAcrossDateBoundaries(int year, int month, int day, int hour, string expected) =>
        Assert.Equal(expected, LaunchTask.Cycle(new DateTime(year, month, day, hour, 0, 0), 14400));

    [Fact]
    public void DailyTotalsCountGamesOnceAndPreserveUnknownDurations()
    {
        var other = Interval(0, 60);
        other.Path = Path.Combine(Root, "second.exe");
        var day = CalendarMerger.Merge([Interval(0, 60), Interval(500, 560), other]);
        var total = CalendarMerger.Summarize(day);
        Assert.Equal(2, total.Games);
        Assert.Equal(TimeSpan.FromMinutes(3), total.Duration);
        Assert.False(total.Incomplete);
        day[0].ObservedDuration = null;
        Assert.True(CalendarMerger.Summarize(day).Incomplete);
        Assert.Null(CalendarMerger.Summarize([day[0]]).Duration);
    }

    [Fact]
    public void GameTotalsUseMergedTimeAndKeepUnknownSessionsSeparate()
    {
        var second = Interval(600, 660);
        second.GameKey = second.Path.ToUpperInvariant();
        second.Path = Path.Combine(Root, "shortcut.lnk");
        var unknown = Interval(0, 60);
        unknown.Path = Path.Combine(Root, "other.exe");
        unknown.EndTime = "";
        var day = CalendarMerger.Merge([Interval(0, 90), Interval(60, 120), second, unknown]);

        var totals = CalendarMerger.SummarizeGames(day).ToArray();
        Assert.Equal(2, totals.Length);
        Assert.Equal(TimeSpan.FromMinutes(3), totals[0].Duration);
        Assert.False(totals[0].Incomplete);
        Assert.Null(totals[1].Duration);
        Assert.True(totals[1].Incomplete);

        day.Single(r => r.Path == second.Path).ObservedDuration = null;
        var partial = CalendarMerger.SummarizeGames(day).First();
        Assert.Equal(TimeSpan.FromMinutes(2), partial.Duration);
        Assert.True(partial.Incomplete);
    }

    private MonitorRecord Session() => new()
    {
        Game = new() { Path = Path.Combine(Root, "game.exe"), ProcessName = "game", QueueTaskId = "task" },
        ProcessId = 42, CreatedUtcTicks = Noon.ToFileTimeUtc(), ResetSeconds = 0,
        StartedAt = Noon, LastSeenAt = Noon.AddMilliseconds(12500)
    };

    [Fact]
    public void CombinesLegacyShortcutWithMonitorAndPreservesFractionalSeconds()
    {
        var store = new LaunchStore(Root);
        var legacy = Interval(0, 10);
        legacy.Path = Path.Combine(Root, "shortcut.lnk");
        var task = new LaunchTask { Id = "task", Name = legacy.Name, Path = legacy.Path, ProcessNames = ["game"] };
        MonitorData.Atomic(Path.Combine(Root, "History", legacy.Date + ".json"), new { Entries = new[] { legacy } });
        var session = Session();
        session.EndedAt = session.LastSeenAt;
        MonitorData.SaveRecord(Root, session);
        var result = new HistoryQuery(store).Read(Noon, true, 0, [task])!;
        Assert.Empty(result.Errors);
        var record = Assert.Single(result.Records);
        Assert.Equal(TimeSpan.FromMilliseconds(12500), record.ObservedDuration);
        Assert.Contains("启动队列", record.Source);
        Assert.Contains("进程监测", record.Source);
    }

    [Fact]
    public void MissingCheckpointCannotExtendOrKeepAnInterruptedSessionRunning()
    {
        var store = new LaunchStore(Root);
        MonitorData.SaveRecord(Root, Session());
        var record = Assert.Single(new HistoryQuery(store).Read(Noon, true, 0, [])!.Records);
        Assert.DoesNotContain("运行中", record.Note);
        Assert.Equal(TimeSpan.FromMilliseconds(12500), record.ObservedDuration);
    }
}
