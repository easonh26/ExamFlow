using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace QuizSys.Tests.Integration;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class EndToEndUploadDistributionTests
{
    private static readonly DateTimeOffset UploadTime =
        new(2026, 11, 6, 10, 41, 58, TimeSpan.Zero);

    [Fact]
    public async Task HttpUpload_ThenRosterImportAndDistribution_CopiesByTaAndReportsMissing()
    {
        await using var host = await Support.TestServerHost.StartAsync(
            settings =>
            {
                settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
                settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = true;
                var className = settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.ClassName);
                className.Enabled = true;
                className.Required = true;
            },
            new Support.FixedTimeProvider(UploadTime));

        var token = await host.GetUploadTokenAsync();
        var first = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?>
            {
                ["name"] = "王小明",
                ["studentId"] = "112001",
                ["className"] = "資工一"
            },
            "answer.pdf",
            "%PDF-1.4 first answer");
        var second = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?>
            {
                ["name"] = "陳小華",
                ["studentId"] = "112002",
                ["className"] = "資工一"
            },
            "answer.pdf",
            "%PDF-1.4 second answer");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        await host.Server.StopAsync();

        var rosterPath = host.Root.CreateFile(
            "roster.csv",
            "學號,姓名,班級,助教\n112001,王小明,資工一,王助教\n112002,陳小華,資工一,李助教\n112003,林小美,資工一,李助教\n");
        var importer = new RosterImportService();
        var table = importer.CreateTable(importer.ReadFile(rosterPath));
        var suggestions = RosterImportService.SuggestColumns(table.Headers);
        var mapping = new RosterMapping
        {
            TaColumn = suggestions["ta"],
            FieldColumns = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [StudentFieldKeys.StudentId] = suggestions[StudentFieldKeys.StudentId],
                [StudentFieldKeys.Name] = suggestions[StudentFieldKeys.Name],
                [StudentFieldKeys.ClassName] = suggestions[StudentFieldKeys.ClassName]
            }
        };
        var outputRoot = host.Root.CreateFolder("output");
        var distribution = new DistributionService(
            new Support.FixedTimeProvider(new DateTimeOffset(2026, 11, 6, 11, 0, 0, TimeSpan.Zero)));

        var plan = distribution.BuildPlan(host.Settings.Current.Clone(), table, mapping, ["studentId"], outputRoot);

        Assert.True(plan.CanExecute, string.Join("\n", plan.Errors));
        var result = await distribution.ExecuteAsync(plan);

        var wangDir = Path.Combine(result.RunDirectory, "王助教", "112001_王小明_資工一");
        var chenDir = Path.Combine(result.RunDirectory, "李助教", "112002_陳小華_資工一");
        var wangFile = Assert.Single(Directory.GetFiles(wangDir));
        var chenFile = Assert.Single(Directory.GetFiles(chenDir));
        Assert.EndsWith("_answer.pdf", wangFile);
        Assert.Equal("%PDF-1.4 first answer", await File.ReadAllTextAsync(wangFile));
        Assert.Equal("%PDF-1.4 second answer", await File.ReadAllTextAsync(chenFile));
        Assert.False(Directory.Exists(Path.Combine(result.RunDirectory, "李助教", "112003_林小美_資工一")));

        var report = await File.ReadAllTextAsync(result.ReportPath);
        Assert.Contains("缺交,李助教,林小美,112003", report);
        Assert.Equal(1, result.MissingStudents);
        Assert.Equal(2, result.FilesCopied);
        Assert.Equal(2, Directory.GetFiles(host.UploadFolder).Length);
        Assert.True(File.Exists(Path.Combine(host.UploadFolder, ".quizsys", "submissions.json")));
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string token,
        IReadOnlyDictionary<string, string?> fields,
        string fileName,
        string content)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(token, Encoding.UTF8), "token");
        foreach (var (key, value) in fields)
        {
            if (value is not null)
            {
                form.Add(new StringContent(value, Encoding.UTF8), key);
            }
        }

        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "files", fileName);
        return await client.PostAsync("api/upload", form);
    }
}
