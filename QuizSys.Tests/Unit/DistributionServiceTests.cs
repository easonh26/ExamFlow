using System.Text;

namespace QuizSys.Tests.Unit;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class DistributionServiceTests
{
    private static readonly DateTimeOffset FixedLocalTime =
        new(2026, 11, 6, 11, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task PlanAndExecute_GroupByTaCopyOnlyCreateReportAndPreserveSources()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "姓名", "班級", "助教" };
        var roster = CreateRoster(
            header,
            ["112001", "王小明", "資工一", "王助教"],
            ["112002", "陳小華", "資工一", "李助教"],
            ["112003", "林小美", "資工二", "李助教"]);
        var mapping = MapTa(header, ("studentId", "學號"), ("name", "姓名"), ("className", "班級"));

        var sourceA = AddSubmission(temp, settings, "s1", Fields(("studentId", "112001"), ("name", "王小明"), ("className", "資工一")), ("a.pdf", "A"), ("b.docx", "B"));
        var sourceB = AddSubmission(temp, settings, "s2", Fields(("studentId", "112001"), ("name", "王小明"), ("className", "資工一")), ("a2.pdf", "A2"));
        var sourceC = AddSubmission(temp, settings, "s3", Fields(("studentId", "112002"), ("name", "陳小華"), ("className", "資工一")), ("c.pdf", "C"));
        var sourceUnknown = AddSubmission(temp, settings, "s4", Fields(("studentId", "009999"), ("name", "陌生人"), ("className", "外系")), ("unknown.pdf", "U"));

        var service = CreateService();
        var plan = service.BuildPlan(settings, roster, mapping, ["studentId"], output);

        Assert.True(plan.CanExecute, string.Join("\n", plan.Errors));
        Assert.Empty(plan.Errors);
        Assert.Equal(3, plan.MatchedSubmissions);
        Assert.Equal(1, plan.UnmatchedSubmissions);
        Assert.Equal(4, plan.MatchedFiles);
        Assert.Equal(1, plan.UnmatchedFiles);
        Assert.Equal(1, plan.MultipleSubmissionStudents);
        var missing = Assert.Single(plan.MissingStudents);
        Assert.Equal("112003", missing.Fields["studentId"]);
        Assert.Contains(plan.Warnings, warning => warning.Contains("提交多次"));
        Assert.Contains(plan.Warnings, warning => warning.Contains("1 位學生尚未上傳"));

        var result = await service.ExecuteAsync(plan);

        Assert.Equal(Path.Combine(output, "分發_20261106-110000"), result.RunDirectory);
        Assert.True(Directory.Exists(result.RunDirectory));
        Assert.Equal(5, result.FilesCopied);
        Assert.Equal(1, result.MissingStudents);
        Assert.True(File.Exists(result.ReportPath));
        var copiedFiles = Directory.GetFiles(result.RunDirectory, "*", SearchOption.AllDirectories).Where(path => !path.EndsWith(".csv")).ToArray();
        Assert.Equal(5, copiedFiles.Length);

        var wangDir = Path.Combine(result.RunDirectory, "王助教", "112001_王小明_資工一");
        var chenDir = Path.Combine(result.RunDirectory, "李助教", "112002_陳小華_資工一");
        Assert.Equal("A", await File.ReadAllTextAsync(Path.Combine(wangDir, "s1_0_a.pdf")));
        Assert.Equal("B", await File.ReadAllTextAsync(Path.Combine(wangDir, "s1_1_b.docx")));
        Assert.Equal("A2", await File.ReadAllTextAsync(Path.Combine(wangDir, "s2_0_a2.pdf")));
        Assert.Equal("C", await File.ReadAllTextAsync(Path.Combine(chenDir, "s3_0_c.pdf")));
        Assert.False(Directory.Exists(Path.Combine(result.RunDirectory, "李助教", "112003_林小美_資工二")));

        var unmatched = Path.Combine(result.RunDirectory, "_未匹配");
        Assert.True(Directory.Exists(unmatched));
        var unmatchedFile = Assert.Single(Directory.GetFiles(unmatched, "*", SearchOption.AllDirectories));
        Assert.Equal("s4_0_unknown.pdf", Path.GetFileName(unmatchedFile));
        Assert.Equal("U", await File.ReadAllTextAsync(unmatchedFile));

        Assert.Equal("A", await File.ReadAllTextAsync(sourceA.FullName));
        Assert.Equal("A2", await File.ReadAllTextAsync(sourceB.FullName));
        Assert.Equal("C", await File.ReadAllTextAsync(sourceC.FullName));
        Assert.Equal("U", await File.ReadAllTextAsync(sourceUnknown.FullName));

        var reportBytes = await File.ReadAllBytesAsync(result.ReportPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, reportBytes.Take(3).ToArray());
        var report = Encoding.UTF8.GetString(reportBytes, 3, reportBytes.Length - 3);
        Assert.Contains("狀態,助教,姓名,學號,座號,系級,班級,提交時間,原始檔名,來源檔名,輸出相對路徑,備註", report);
        Assert.Contains("已分發,王助教,王小明,112001,,,資工一,2026-11-06 10:00:00,a.pdf,s1_0_a.pdf,王助教/112001_王小明_資工一/s1_0_a.pdf,同一學生第 1 筆提交", report);
        Assert.Contains("已分發,王助教,王小明,112001,,,資工一,2026-11-06 10:00:00,a2.pdf,s2_0_a2.pdf,王助教/112001_王小明_資工一/s2_0_a2.pdf,同一學生第 2 筆提交", report);
        Assert.Contains("缺交,李助教,林小美,112003,,,資工二", report);
        Assert.Contains("未匹配,,陌生人,009999,,,外系,2026-11-06 10:00:00,unknown.pdf,s4_0_unknown.pdf,", report);
        Assert.Contains("_未匹配/", report);
        Assert.DoesNotContain(
            Directory.GetFileSystemEntries(output),
            path => Path.GetFileName(path).StartsWith(".staging", StringComparison.Ordinal));

        var second = await service.ExecuteAsync(plan);
        Assert.Equal(Path.Combine(output, "分發_20261106-110000_2"), second.RunDirectory);
        Assert.True(File.Exists(Path.Combine(result.RunDirectory, "王助教", "112001_王小明_資工一", "s1_0_a.pdf")));
        Assert.True(File.Exists(Path.Combine(second.RunDirectory, "王助教", "112001_王小明_資工一", "s1_0_a.pdf")));
    }

    [Fact]
    public void BuildPlan_CompositeKeysAndNormalizationMatch()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "姓名", "班級", "座號", "助教" };
        var roster = CreateRoster(
            header,
            ["王小明", "CSIE 一甲", "02", "王助教"],
            ["陳小華", "資工一", "07", "李助教"]);
        var mapping = new RosterMapping { TaColumn = 3 };
        mapping.FieldColumns["name"] = 0;
        mapping.FieldColumns["className"] = 1;
        mapping.FieldColumns["seatNo"] = 2;
        AddSubmission(
            temp,
            settings,
            "s1",
            Fields(("name", "王小明"), ("className", "ｃｓｉｅ　一甲"), ("seatNo", "2")),
            ("answer.pdf", "A"));

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["name", "className", "seatNo"], output);

        Assert.True(plan.CanExecute, string.Join("\n", plan.Errors));
        Assert.Equal(1, plan.MatchedSubmissions);
        Assert.Equal(1, plan.MatchedFiles);
        Assert.Equal("陳小華", Assert.Single(plan.MissingStudents).Fields["name"]);
    }

    [Fact]
    public void BuildPlan_WarnsWhenOnlyWeakKeysAreUsed()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "姓名", "助教" };
        var roster = CreateRoster(header, ["王小明", "王助教"]);
        var mapping = new RosterMapping { TaColumn = 1 };
        mapping.FieldColumns["name"] = 0;

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["name"], output);

        Assert.True(plan.CanExecute);
        Assert.Contains(plan.Warnings, warning => warning.Contains("歧義"));
    }

    [Fact]
    public void BuildPlan_DuplicateSameTaDedupesButDifferentTaBlocks()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "姓名", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"), ("name", "姓名"));
        var service = CreateService();

        var same = CreateRoster(
            header,
            ["112001", "王小明", "王助教"],
            ["112001", "王小明", "王助教"]);
        var samePlan = service.BuildPlan(settings, same, mapping, ["studentId"], output);
        Assert.True(samePlan.CanExecute);
        Assert.Single(samePlan.Students);
        Assert.Contains(samePlan.Warnings, warning => warning.Contains("重複學生"));

        var conflict = CreateRoster(
            header,
            ["112001", "王小明", "王助教"],
            ["112001", "王小明", "李助教"]);
        var conflictPlan = service.BuildPlan(settings, conflict, mapping, ["studentId"], output);
        Assert.False(conflictPlan.CanExecute);
        Assert.Contains(conflictPlan.Errors, error => error.Contains("第 3 列") && error.Contains("助教不同"));
    }

    [Fact]
    public void BuildPlan_RosterRowsWithBlankRequiredValuesBlock()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "姓名", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"), ("name", "姓名"));
        var roster = CreateRoster(
            header,
            ["", "王小明", "王助教"],
            ["112002", "陳小華", ""]);

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["studentId"], output);

        Assert.False(plan.CanExecute);
        Assert.Contains(plan.Errors, error => error.Contains("第 2 列") && error.Contains("學號"));
        Assert.Contains(plan.Errors, error => error.Contains("第 3 列") && error.Contains("助教"));
    }

    [Fact]
    public void BuildPlan_ValidationErrorsForMappingAndKeys()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        settings.ExamSetup.Field(StudentFieldKeys.ClassName)!.Enabled = false;
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "班級", "助教" };
        var roster = CreateRoster(header, ["112001", "資工一", "王助教"]);
        var mapping = new RosterMapping { TaColumn = 2 };
        mapping.FieldColumns["studentId"] = 0;
        mapping.FieldColumns["className"] = 1;
        var service = CreateService();

        var noKeys = service.BuildPlan(settings, roster, mapping, [], output);
        Assert.False(noKeys.CanExecute);
        Assert.Contains(noKeys.Errors, error => error.Contains("至少一個比對欄位"));

        var disabledKey = service.BuildPlan(settings, roster, mapping, ["className"], output);
        Assert.False(disabledKey.CanExecute);
        Assert.Contains(disabledKey.Errors, error => error.Contains("班級") && error.Contains("沒有啟用"));

        var unmapped = new RosterMapping { TaColumn = 2 };
        var unmappedPlan = service.BuildPlan(settings, roster, unmapped, ["studentId"], output);
        Assert.Contains(unmappedPlan.Errors, error => error.Contains("尚未對應"));

        var noTa = new RosterMapping { TaColumn = -1 };
        noTa.FieldColumns["studentId"] = 0;
        var noTaPlan = service.BuildPlan(settings, roster, noTa, ["studentId"], output);
        Assert.Contains(noTaPlan.Errors, error => error.Contains("助教"));

        var badColumn = new RosterMapping { TaColumn = 2 };
        badColumn.FieldColumns["studentId"] = 99;
        var badColumnPlan = service.BuildPlan(settings, roster, badColumn, ["studentId"], output);
        Assert.False(badColumnPlan.CanExecute);
    }

    [Fact]
    public async Task BuildPlan_IntegrityProblemsBlockExecution()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"));
        var roster = CreateRoster(header, ["112001", "王助教"]);
        var service = CreateService();

        var missingSource = AddSubmission(temp, settings, "missing", Fields(("studentId", "112001")), ("a.pdf", "A"));
        File.Delete(missingSource.FullName);
        var missingPlan = service.BuildPlan(settings, roster, mapping, ["studentId"], output);
        Assert.False(missingPlan.CanExecute);
        Assert.Contains(missingPlan.Errors, error => error.Contains("找不到上傳檔案"));
        await Assert.ThrowsAsync<DistributionException>(() => service.ExecuteAsync(missingPlan));

        var duplicateStore = new SubmissionStore(settings.UploadFolder);
        var originalRecord = duplicateStore.Load().Submissions.Single();
        duplicateStore.Append(new SubmissionRecord
        {
            Id = "dup-id",
            SubmittedAt = FixedLocalTime,
            Fields = new Dictionary<string, string> { ["studentId"] = "112001" },
            Files = [new SubmissionFileRecord { OriginalName = "x.pdf", SavedName = originalRecord.Files[0].SavedName, SizeBytes = 1 }]
        });
        var dupPlan = service.BuildPlan(settings, roster, mapping, ["studentId"], output);
        Assert.Contains(dupPlan.Errors, error => error.Contains("重複出現"));

        File.WriteAllText(duplicateStore.ManifestPath, "{ bad manifest");
        var corruptPlan = service.BuildPlan(settings, roster, mapping, ["studentId"], output);
        Assert.False(corruptPlan.CanExecute);
        Assert.Contains(corruptPlan.Errors, error => error.Contains("無法讀取上傳紀錄"));
    }

    [Fact]
    public void BuildPlan_RejectsTraversalSavedNames()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"));
        var roster = CreateRoster(header, ["112001", "王助教"]);
        var store = new SubmissionStore(settings.UploadFolder);
        Directory.CreateDirectory(store.MetadataDirectory);
        File.WriteAllText(store.ManifestPath, """
            {
              "version": 1,
              "submissions": [
                {
                  "id": "bad",
                  "submittedAt": "2026-11-06T10:00:00+00:00",
                  "fields": { "studentId": "112001" },
                  "files": [ { "originalName": "x.pdf", "savedName": "../escape.pdf", "sizeBytes": 1 } ]
                }
              ]
            }
            """);

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["studentId"], output);

        Assert.False(plan.CanExecute);
        Assert.Contains(plan.Errors, error => error.Contains("不合法的檔名"));
    }

    [Fact]
    public async Task BuildPlan_UntrackedLegacyFilesAreReportedButNotCopied()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"));
        var roster = CreateRoster(header, ["112001", "王助教"]);
        AddSubmission(temp, settings, "s1", Fields(("studentId", "112001")), ("a.pdf", "A"));
        File.WriteAllText(Path.Combine(settings.UploadFolder, "old.pdf"), "OLD");

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["studentId"], output);
        var result = await CreateService().ExecuteAsync(plan);

        Assert.True(plan.CanExecute);
        Assert.Equal(new[] { "old.pdf" }, plan.UntrackedFiles.ToArray());
        Assert.Contains(plan.Warnings, warning => warning.Contains("1 個舊上傳檔案"));
        Assert.False(Directory.EnumerateFiles(result.RunDirectory, "old.pdf", SearchOption.AllDirectories).Any());
        var report = await File.ReadAllTextAsync(result.ReportPath);
        Assert.Contains("未追蹤", report);
        Assert.Contains("old.pdf", report);
        Assert.Equal("OLD", await File.ReadAllTextAsync(Path.Combine(settings.UploadFolder, "old.pdf")));
    }

    [Fact]
    public void BuildPlan_RejectsOverlappingOrInvalidOutput()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var header = new[] { "學號", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"));
        var roster = CreateRoster(header, ["112001", "王助教"]);
        var service = CreateService();

        var inShared = service.BuildPlan(settings, roster, mapping, ["studentId"], Path.Combine(settings.SharedFolder, "dist"));
        Assert.Contains(inShared.Errors, error => error.Contains("分享資料夾"));

        var inUpload = service.BuildPlan(settings, roster, mapping, ["studentId"], Path.Combine(settings.UploadFolder, "dist"));
        Assert.Contains(inUpload.Errors, error => error.Contains("上傳資料夾"));

        var blank = service.BuildPlan(settings, roster, mapping, ["studentId"], "  ");
        Assert.Contains(blank.Errors, error => error.Contains("請選擇輸出資料夾"));

        var file = temp.CreateFile("output-file", "x");
        var filePlan = service.BuildPlan(settings, roster, mapping, ["studentId"], file);
        Assert.Contains(filePlan.Errors, error => error.Contains("一般檔案"));
    }

    [Fact]
    public async Task Execute_SanitizesTaAndStudentFoldersAndAvoidsCollisions()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "姓名", "班級", "助教" };
        var roster = CreateRoster(
            header,
            ["1", "../../王小明", "../一班", "A/B"],
            ["2", "..\\..\\陳小華", "二班", "A_B"]);
        var mapping = MapTa(header, ("studentId", "學號"), ("name", "姓名"), ("className", "班級"));
        AddSubmission(
            temp,
            settings,
            "s1",
            Fields(("studentId", "1"), ("name", "../../王小明"), ("className", "../一班")),
            ("a.pdf", "A"));
        AddSubmission(
            temp,
            settings,
            "s2",
            Fields(("studentId", "2"), ("name", "..\\..\\陳小華"), ("className", "二班")),
            ("b.pdf", "B"));

        var plan = CreateService().BuildPlan(settings, roster, mapping, ["studentId"], output);
        Assert.True(plan.CanExecute, string.Join("\n", plan.Errors));
        var result = await CreateService().ExecuteAsync(plan);

        var files = Directory.GetFiles(result.RunDirectory, "*", SearchOption.AllDirectories);
        Assert.Equal(2, files.Count(path => !path.EndsWith(".csv")));
        Assert.All(files, path => Assert.StartsWith(Path.GetFullPath(result.RunDirectory) + Path.DirectorySeparatorChar, path, StringComparison.Ordinal));

        var topLevel = Directory.GetDirectories(result.RunDirectory).Select(Path.GetFileName).ToHashSet();
        Assert.Contains("A_B", topLevel);
        Assert.Contains("A_B_2", topLevel);

        foreach (var assignment in plan.Assignments.Where(item => item.Matched))
        {
            Assert.False(string.IsNullOrWhiteSpace(assignment.TaFolder));
            Assert.False(string.IsNullOrWhiteSpace(assignment.StudentFolder));
            Assert.DoesNotContain("/", assignment.TaFolder);
            Assert.DoesNotContain("\\", assignment.TaFolder);
            Assert.DoesNotContain("/", assignment.StudentFolder);
            Assert.DoesNotContain("\\", assignment.StudentFolder);
            Assert.NotEqual("..", assignment.TaFolder);
            Assert.NotEqual("..", assignment.StudentFolder);
        }
    }

    [Fact]
    public async Task Execute_EscapesCsvCellsAndPreventsFormulaInjection()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "姓名", "助教" };
        var roster = CreateRoster(header, ["112001", "=SUM(A1,A2)", "+TA"]);
        var mapping = MapTa(header, ("studentId", "學號"), ("name", "姓名"));
        AddSubmission(
            temp,
            settings,
            "s1",
            Fields(("studentId", "112001"), ("name", "=SUM(A1,A2)")),
            ("a.pdf", "A"));
        var plan = CreateService().BuildPlan(settings, roster, mapping, ["studentId"], output);

        var result = await CreateService().ExecuteAsync(plan);
        var report = await File.ReadAllTextAsync(result.ReportPath);

        Assert.Contains("已分發,'+TA,\"'=SUM(A1,A2)\",112001", report);
        Assert.DoesNotContain(",=SUM(", report);
        Assert.Contains("\"'=SUM(A1,A2)\"", report);
    }

    [Fact]
    public async Task Execute_CancellationAndRemovedSourceLeaveNoPublishedRun()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSettings(temp);
        var output = temp.CreateFolder("output");
        var header = new[] { "學號", "助教" };
        var mapping = MapTa(header, ("studentId", "學號"));
        var roster = CreateRoster(header, ["112001", "王助教"]);
        var source = AddSubmission(temp, settings, "s1", Fields(("studentId", "112001")), ("a.pdf", "A"));
        var service = CreateService();
        var plan = service.BuildPlan(settings, roster, mapping, ["studentId"], output);

        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ExecuteAsync(plan, cancellation.Token));
        }

        Assert.Empty(Directory.GetFileSystemEntries(output));

        File.Delete(source.FullName);
        await Assert.ThrowsAsync<DistributionException>(() => service.ExecuteAsync(plan));
        Assert.Empty(Directory.GetFileSystemEntries(output));
    }

    private static DistributionService CreateService() =>
        new(new Support.FixedTimeProvider(FixedLocalTime));

    private static AppSettings CreateSettings(Support.TempDirectory temp)
    {
        var settings = new AppSettings
        {
            SharedFolder = temp.CreateFolder("shared"),
            UploadFolder = temp.CreateFolder("uploads"),
            MaxUploadMB = 100
        };
        foreach (var field in settings.ExamSetup.Fields)
        {
            field.Enabled = true;
            field.Required = true;
        }

        return settings;
    }

    private static RosterTable CreateRoster(string[] headers, params string[][] rows) => new()
    {
        SourcePath = "roster.csv",
        Headers = headers,
        Rows = rows.Select((cells, index) => new RosterRow
        {
            RowNumber = index + 2,
            Cells = cells
        }).ToArray()
    };

    private static RosterMapping MapTa(string[] headers, params (string Key, string Header)[] fields)
    {
        var mapping = new RosterMapping
        {
            TaColumn = Array.FindIndex(headers, header => header == "助教")
        };
        foreach (var (key, header) in fields)
        {
            mapping.FieldColumns[key] = Array.FindIndex(headers, value => value == header);
        }

        return mapping;
    }

    private static Dictionary<string, string> Fields(params (string Key, string Value)[] fields) =>
        fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    private static FileInfo AddSubmission(
        Support.TempDirectory temp,
        AppSettings settings,
        string id,
        Dictionary<string, string> fields,
        params (string Name, string Content)[] files)
    {
        var fileRecords = new List<SubmissionFileRecord>();
        FileInfo? first = null;
        for (var index = 0; index < files.Length; index++)
        {
            var (name, content) = files[index];
            var savedName = $"{id}_{index}_{name}";
            var path = Path.Combine(settings.UploadFolder, savedName);
            File.WriteAllText(path, content);
            fileRecords.Add(new SubmissionFileRecord
            {
                OriginalName = name,
                SavedName = savedName,
                SizeBytes = Encoding.UTF8.GetByteCount(content)
            });
            first ??= new FileInfo(path);
        }

        new SubmissionStore(settings.UploadFolder).Append(new SubmissionRecord
        {
            Id = id,
            SubmittedAt = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.Zero),
            Fields = fields,
            Files = fileRecords
        });
        return first!;
    }
}
