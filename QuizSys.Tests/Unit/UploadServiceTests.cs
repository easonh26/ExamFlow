using System.Text;

namespace QuizSys.Tests.Unit;

using Microsoft.AspNetCore.Http;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class UploadServiceTests
{
    private static readonly DateTimeOffset FixedLocalTime =
        new(2026, 11, 6, 10, 41, 58, TimeSpan.Zero);

    [Fact]
    public async Task SaveSubmissionAsync_SavesPdfFieldsAndManifest()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 test content");

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("答案.pdf", bytes)],
            new Dictionary<string, string?> { ["name"] = " 王小明 " });

        Assert.True(result.Success);
        Assert.Equal("20261106-104158_王小明_答案.pdf", result.SavedFileName);
        Assert.NotNull(result.SavedPath);
        Assert.True(File.Exists(result.SavedPath));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(result.SavedPath!));
        Assert.StartsWith(settings.UploadFolder, result.SavedPath, StringComparison.Ordinal);

        var manifest = new SubmissionStore(settings.UploadFolder).Load();
        var record = Assert.Single(manifest.Submissions);
        Assert.Equal(result.SubmissionId, record.Id);
        Assert.Equal("王小明", record.Fields["name"]);
        Assert.Single(record.Files);
        Assert.Equal("答案.pdf", record.Files[0].OriginalName);
        Assert.Equal(result.SavedFileName, record.Files[0].SavedName);
        Assert.Equal(bytes.Length, record.Files[0].SizeBytes);
    }

    [Fact]
    public async Task SaveSubmissionAsync_SeparateFields_RequiredErrorNamesField()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = true;

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("答案.pdf", [1, 2, 3])],
            new Dictionary<string, string?> { ["name"] = "王小明", ["studentId"] = "  " });

        Assert.False(result.Success);
        Assert.Equal(UploadErrorKind.Validation, result.ErrorKind);
        Assert.Equal("err.fieldRequired", result.ErrorKey);
        Assert.Equal(StudentFieldKeys.StudentId, result.ErrorArgs["field"]);
        Assert.Contains("學號", result.Message);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
    }

    [Fact]
    public async Task SaveSubmissionAsync_StoresOnlyEnabledFields_AndAllowsOptionalBlank()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Field(StudentFieldKeys.Name)!.Required = false;
        settings.ExamSetup.Field(StudentFieldKeys.StudentId)!.Enabled = true;
        settings.ExamSetup.Field(StudentFieldKeys.StudentId)!.Required = false;

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("答案.pdf", [1, 2, 3])],
            new Dictionary<string, string?>
            {
                ["name"] = "",
                ["studentId"] = "112001",
                ["className"] = "ignored because disabled"
            });

        Assert.True(result.Success);
        Assert.Contains("112001", result.SavedFileName);
        var record = Assert.Single(new SubmissionStore(settings.UploadFolder).Load().Submissions);
        Assert.Equal(string.Empty, record.Fields["name"]);
        Assert.Equal("112001", record.Fields["studentId"]);
        Assert.False(record.Fields.ContainsKey("className"));
    }

    [Fact]
    public async Task SaveSubmissionAsync_RejectsManyFieldsAndInvalidCharacters()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var tooLong = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("答案.pdf", [1])],
            new Dictionary<string, string?> { ["name"] = new string('a', 41) });
        Assert.Equal("err.fieldTooLong", tooLong.ErrorKey);
        Assert.Equal("name", tooLong.ErrorArgs["field"]);

        var control = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("答案.pdf", [1])],
            new Dictionary<string, string?> { ["name"] = "王\n小明" });
        Assert.Equal("err.fieldInvalid", control.ErrorKey);
        Assert.Empty(new SubmissionStore(settings.UploadFolder).Load().Submissions);
    }

    [Fact]
    public async Task SaveSubmissionAsync_SingleModeRejectsMultipleFiles()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("a.pdf", [1]), CreateFormFile("b.pdf", [2])],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.False(result.Success);
        Assert.Equal("err.tooManyFiles", result.ErrorKey);
        Assert.Equal("1", result.ErrorArgs["max"]);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
    }

    [Fact]
    public async Task SaveSubmissionAsync_MultipleFilesBelongToOneAtomicSubmission()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Upload.AllowMultipleFiles = true;
        settings.ExamSetup.Upload.MaxFilesPerSubmission = 3;

        var result = await service.SaveSubmissionAsync(
            settings,
            [
                CreateFormFile("答案.pdf", [1, 2]),
                CreateFormFile("答案.pdf", [3, 4, 5]),
                CreateFormFile("程式.zip", [6])
            ],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.True(result.Success);
        Assert.Equal(3, result.SavedFileNames.Count);
        Assert.Equal(3, result.SavedFileNames.Distinct().Count());
        Assert.EndsWith("_王小明_答案.pdf", result.SavedFileNames[0]);
        Assert.EndsWith("_王小明_答案_2.pdf", result.SavedFileNames[1]);
        Assert.EndsWith("_王小明_程式.zip", result.SavedFileNames[2]);

        var record = Assert.Single(new SubmissionStore(settings.UploadFolder).Load().Submissions);
        Assert.Equal(3, record.Files.Count);
        Assert.Equal(3, Directory.GetFiles(settings.UploadFolder).Length);
    }

    [Fact]
    public async Task SaveSubmissionAsync_MultipleModeHonorsMaximum()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Upload.AllowMultipleFiles = true;
        settings.ExamSetup.Upload.MaxFilesPerSubmission = 2;

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("a.pdf", [1]), CreateFormFile("b.pdf", [2]), CreateFormFile("c.pdf", [3])],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.Equal("err.tooManyFiles", result.ErrorKey);
        Assert.Equal("2", result.ErrorArgs["max"]);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
    }

    [Fact]
    public async Task SaveSubmissionAsync_NoFilesAndEmptyAndUnsupportedAndOversized()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.MaxUploadMB = 1;
        var fields = new Dictionary<string, string?> { ["name"] = "王小明" };

        Assert.Equal("err.noFiles", (await service.SaveSubmissionAsync(settings, [], fields)).ErrorKey);
        Assert.Equal("err.fileEmpty", (await service.SaveSubmissionAsync(settings, [CreateFormFile("a.pdf", [])], fields)).ErrorKey);

        var exe = await service.SaveSubmissionAsync(settings, [CreateFormFile("virus.exe", [1, 2, 3])], fields);
        Assert.Equal("err.unsupportedExtension", exe.ErrorKey);
        Assert.Equal("virus.exe", exe.ErrorArgs["file"]);

        var oversized = await service.SaveSubmissionAsync(settings, [CreateFormFile("big.pdf", new byte[2 * 1024 * 1024])], fields);
        Assert.Equal(UploadErrorKind.TooLarge, oversized.ErrorKind);
        Assert.Equal("err.fileTooLarge", oversized.ErrorKey);
        Assert.Equal("1", oversized.ErrorArgs["max"]);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
    }

    [Fact]
    public async Task SaveSubmissionAsync_FileNameRule_AcceptsAndRejectsWholeBatch()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Upload.AllowMultipleFiles = true;
        var className = settings.ExamSetup.Field(StudentFieldKeys.ClassName)!;
        className.Enabled = true;
        className.Required = true;
        settings.ExamSetup.FileNameRule.Enabled = true;
        settings.ExamSetup.FileNameRule.Template = "{className}_{name}";

        var fields = new Dictionary<string, string?>
        {
            ["name"] = "王小明",
            ["className"] = "資工一"
        };

        var accepted = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("資工一_王小明.pdf", [1])],
            fields);
        Assert.True(accepted.Success);

        var rejected = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("資工一_王小明_補充.pdf", [2]), CreateFormFile("資工一_王小明.pdf", [3])],
            fields);

        Assert.False(rejected.Success);
        Assert.Equal("err.fileNameRuleMismatch", rejected.ErrorKey);
        Assert.Equal("資工一_王小明_補充.pdf", rejected.ErrorArgs["file"]);
        Assert.Equal("{className}_{name}", rejected.ErrorArgs["pattern"]);
        Assert.Equal("資工一_王小明.pdf", rejected.ErrorArgs["example"]);
        Assert.Contains("班級_姓名", rejected.Message);
        Assert.Single(Directory.GetFiles(settings.UploadFolder));
        Assert.Single(new SubmissionStore(settings.UploadFolder).Load().Submissions);
    }

    [Fact]
    public async Task SaveSubmissionAsync_FileNameRuleWildcard_AcceptsSuffix()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.FileNameRule.Enabled = true;
        settings.ExamSetup.FileNameRule.Template = "{name}*";
        var fields = new Dictionary<string, string?> { ["name"] = "王小明" };

        var accepted = await service.SaveSubmissionAsync(settings, [CreateFormFile("王小明-作答.pdf", [1])], fields);
        var rejected = await service.SaveSubmissionAsync(settings, [CreateFormFile("作答-王小明.pdf", [1])], fields);

        Assert.True(accepted.Success);
        Assert.Equal("err.fileNameRuleMismatch", rejected.ErrorKey);
    }

    [Fact]
    public async Task SaveSubmissionAsync_RejectsClosedDisabledAndOverlap()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var fields = new Dictionary<string, string?> { ["name"] = "王小明" };
        settings.ExamSetup.Upload.OpenOnStart = false;

        var closed = await service.SaveSubmissionAsync(settings, [CreateFormFile("a.pdf", [1])], fields);
        Assert.Equal(UploadErrorKind.Disabled, closed.ErrorKind);
        Assert.Equal("err.uploadClosed", closed.ErrorKey);

        settings.ExamSetup.Upload.OpenOnStart = true;
        settings.UploadFolder = System.IO.Path.Combine(settings.SharedFolder, "uploads");
        var overlap = await service.SaveSubmissionAsync(settings, [CreateFormFile("a.pdf", [1])], fields);
        Assert.Equal("err.uploadFolderOverlap", overlap.ErrorKey);
    }

    [Fact]
    public async Task SaveSubmissionAsync_CleansPartAndFinalFilesWhenCopyFails()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        settings.ExamSetup.Upload.AllowMultipleFiles = true;

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("ok.pdf", [1, 2]), new ThrowingFormFile("bad.pdf")],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.False(result.Success);
        Assert.Equal("err.saveFailed", result.ErrorKey);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
        Assert.Empty(Directory.GetFiles(settings.UploadFolder, "*.part", SearchOption.AllDirectories));
        Assert.Empty(new SubmissionStore(settings.UploadFolder).Load().Submissions);
    }

    [Fact]
    public async Task SaveSubmissionAsync_CleansFilesWhenManifestIsCorrupt()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var store = new SubmissionStore(settings.UploadFolder);
        Directory.CreateDirectory(store.MetadataDirectory);
        await File.WriteAllTextAsync(store.ManifestPath, "{ broken manifest");

        var result = await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("a.pdf", [1])],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.False(result.Success);
        Assert.Equal("err.saveFailed", result.ErrorKey);
        Assert.Empty(Directory.GetFiles(settings.UploadFolder));
        Assert.Equal("{ broken manifest", await File.ReadAllTextAsync(store.ManifestPath));
    }

    [Fact]
    public async Task SaveSubmissionAsync_AddsCollisionSuffixAcrossCalls()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var fields = new Dictionary<string, string?> { ["name"] = "王小明" };

        var first = await service.SaveSubmissionAsync(settings, [CreateFormFile("答案.pdf", [1])], fields);
        var second = await service.SaveSubmissionAsync(settings, [CreateFormFile("答案.pdf", [2])], fields);

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.EndsWith("_王小明_答案.pdf", first.SavedFileName);
        Assert.EndsWith("_王小明_答案_2.pdf", second.SavedFileName);
        Assert.Equal(2, new SubmissionStore(settings.UploadFolder).Load().Submissions.Count);
    }

    [Fact]
    public async Task SaveSubmissionAsync_ConcurrentRequestsStayUniqueAndRecorded()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var fields = new Dictionary<string, string?> { ["name"] = "王小明" };

        var tasks = Enumerable.Range(0, 6)
            .Select(index => service.SaveSubmissionAsync(
                settings,
                [CreateFormFile("答案.pdf", [(byte)index])],
                fields))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        Assert.All(results, result => Assert.True(result.Success));
        Assert.Equal(6, results.Select(result => result.SavedFileName).Distinct().Count());
        Assert.Equal(6, Directory.GetFiles(settings.UploadFolder).Length);
        Assert.Equal(6, new SubmissionStore(settings.UploadFolder).Load().Submissions.Count);
    }

    [Fact]
    public async Task SaveSubmissionAsync_RaisesUploadSavedEvent()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        UploadResult? raised = null;
        service.UploadSaved += (_, result) => raised = result;

        await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("a.pdf", [1])],
            new Dictionary<string, string?> { ["name"] = "王小明" });

        Assert.NotNull(raised);
        Assert.True(raised!.Success);
    }

    [Fact]
    public async Task ListUploadedFiles_ExcludesPartFilesAndMetadataAndSortsNewestFirst()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var older = System.IO.Path.Combine(settings.UploadFolder, "older.pdf");
        var newer = System.IO.Path.Combine(settings.UploadFolder, "newer.pdf");
        var part = System.IO.Path.Combine(settings.UploadFolder, "newer.pdf.part");
        await File.WriteAllBytesAsync(older, [1]);
        await File.WriteAllBytesAsync(newer, [2]);
        await File.WriteAllBytesAsync(part, [3]);
        await service.SaveSubmissionAsync(
            settings,
            [CreateFormFile("saved.pdf", [4])],
            new Dictionary<string, string?> { ["name"] = "王小明" });
        File.SetLastWriteTimeUtc(older, DateTime.UtcNow.AddMinutes(-5));
        File.SetLastWriteTimeUtc(newer, DateTime.UtcNow);

        var items = service.ListUploadedFiles(settings);

        Assert.Equal(3, items.Count);
        Assert.DoesNotContain(items, item => item.FileName.EndsWith(".part"));
        Assert.DoesNotContain(items, item => item.FileName.Contains("submissions"));
    }

    [Fact]
    public void ListUploadedFiles_MissingFolder_ReturnsEmpty()
    {
        var settings = new AppSettings
        {
            SharedFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            UploadFolder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"))
        };
        var service = new UploadService(new StaticSettingsProvider(settings));

        Assert.Empty(service.ListUploadedFiles());
    }

    [Fact]
    public void DeleteStaleParts_RemovesOnlyOldPartsAndIgnoresMetadata()
    {
        using var temp = new Support.TempDirectory();
        var (service, settings) = CreateService(temp);
        var oldPart = System.IO.Path.Combine(settings.UploadFolder, "old.pdf.part");
        var newPart = System.IO.Path.Combine(settings.UploadFolder, "new.pdf.part");
        File.WriteAllBytes(oldPart, [1]);
        File.WriteAllBytes(newPart, [2]);
        File.SetLastWriteTimeUtc(oldPart, DateTime.UtcNow.AddDays(-2));

        service.DeleteStaleParts(TimeSpan.FromHours(24));

        Assert.False(File.Exists(oldPart));
        Assert.True(File.Exists(newPart));
    }

    private static (UploadService Service, AppSettings Settings) CreateService(Support.TempDirectory temp)
    {
        var shared = temp.CreateFolder("shared");
        var uploads = temp.CreateFolder("uploads");
        var settings = new AppSettings
        {
            SharedFolder = shared,
            UploadFolder = uploads,
            MaxUploadMB = 100
        };
        var provider = new StaticSettingsProvider(settings);
        var service = new UploadService(provider, new Support.FixedTimeProvider(FixedLocalTime));
        return (service, settings);
    }

    private static IFormFile CreateFormFile(string fileName, byte[] bytes)
    {
        var stream = new MemoryStream(bytes, writable: false);
        return new FormFile(stream, 0, bytes.Length, "files", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/octet-stream"
        };
    }

    private sealed class ThrowingFormFile : IFormFile
    {
        public ThrowingFormFile(string fileName)
        {
            FileName = fileName;
        }

        public string ContentType => "application/pdf";
        public string ContentDisposition => $"form-data; name=\"files\"; filename=\"{FileName}\"";
        public IHeaderDictionary Headers { get; } = new HeaderDictionary();
        public long Length => 10;
        public string Name => "files";
        public string FileName { get; }

        public Stream OpenReadStream() => throw new IOException("Simulated read failure.");

        public void CopyTo(Stream target) => throw new IOException("Simulated write failure.");

        public Task CopyToAsync(Stream target, CancellationToken cancellationToken = default)
            => throw new IOException("Simulated write failure.");
    }
}
