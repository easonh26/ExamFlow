namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;

public sealed class AppDataPathsTests
{
    [Fact]
    public void SettingsAndLogs_LiveUnderExamFlowFolder()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "examflow-appdata-test");

        var appData = AppDataPaths.GetAppDataDirectory(root);
        var settingsPath = AppDataPaths.GetSettingsPath(root);
        var logDirectory = AppDataPaths.GetLogDirectory(root);

        Assert.Equal(System.IO.Path.Combine(System.IO.Path.GetFullPath(root), "ExamFlow"), appData);
        Assert.Equal(System.IO.Path.Combine(appData, "settings.json"), settingsPath);
        Assert.Equal(System.IO.Path.Combine(appData, "logs"), logDirectory);
        Assert.Equal("ExamFlow", System.IO.Path.GetFileName(appData));
        Assert.DoesNotContain("QuizSys", appData, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void GetAppDataDirectory_RejectsBlankRoot()
    {
        Assert.Throws<ArgumentException>(() => AppDataPaths.GetAppDataDirectory("  "));
    }
}
