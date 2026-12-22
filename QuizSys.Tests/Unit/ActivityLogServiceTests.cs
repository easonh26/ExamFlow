namespace QuizSys.Tests.Unit;

using QuizSys.Core.Services;

public sealed class ActivityLogServiceTests
{
    [Fact]
    public void Add_KeepsOnlyMostRecentEntries()
    {
        var service = new ActivityLogService();
        for (var i = 0; i < 1005; i++)
        {
            service.Add("測試", $"訊息 {i}");
        }

        var recent = service.Recent;

        Assert.Equal(1000, recent.Count);
        Assert.Equal("訊息 1004", recent[^1].Message);
    }

    [Fact]
    public void Add_RaisesEvent()
    {
        var service = new ActivityLogService();
        QuizSys.Core.Models.ActivityLogEntry? captured = null;
        service.EntryAdded += (_, entry) => captured = entry;

        service.Add("下載", "期中考試題.pdf", true, "192.168.1.5");

        Assert.NotNull(captured);
        Assert.Equal("下載", captured!.Category);
        Assert.Equal("192.168.1.5", captured.ClientIp);
        Assert.True(captured.Success);
    }

    [Fact]
    public void Add_WritesDailyLogFile()
    {
        using var temp = new Support.TempDirectory();
        var service = new ActivityLogService(logDirectory: temp.Path);

        service.Add("服務", "已啟動");

        var files = Directory.GetFiles(temp.Path, "app-*.log");
        Assert.Single(files);
        Assert.Contains("已啟動", File.ReadAllText(files[0]));
    }
}
