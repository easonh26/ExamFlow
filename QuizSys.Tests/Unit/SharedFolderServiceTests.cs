namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SharedFolderServiceTests
{
    [Fact]
    public void GetFiles_ReturnsNestedFilesWithIdsAndFolderNames()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        temp.CreateFile("shared/期中考試題.pdf", "a");
        temp.CreateFile("shared/說明/作答格式.docx", "b");
        temp.CreateFile("shared/說明/~$lock.docx", "lock");
        var service = CreateService(shared);

        var result = service.GetFiles();

        Assert.Null(result.Error);
        Assert.Equal(2, result.Files.Count);
        var pdf = Assert.Single(result.Files, file => file.Name == "期中考試題.pdf");
        Assert.Equal(string.Empty, pdf.Folder);
        Assert.True(FileIdCodec.TryDecode(pdf.Id, out var decoded));
        Assert.Equal("期中考試題.pdf", decoded);

        var docx = Assert.Single(result.Files, file => file.Name == "作答格式.docx");
        Assert.Contains("說明", docx.Folder);
        Assert.Equal(2, result.TotalBytes);
    }

    [Fact]
    public void GetFiles_SkipsSymlinksThatPointOutsideRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var outside = temp.CreateFile("outside/secret.txt", "secret");
        File.CreateSymbolicLink(System.IO.Path.Combine(shared, "link.txt"), outside);
        var service = CreateService(shared);

        var result = service.GetFiles();

        Assert.Null(result.Error);
        Assert.DoesNotContain(result.Files, file => file.Name == "link.txt");
    }

    [Fact]
    public void GetFiles_MissingFolder_ReturnsError()
    {
        var service = CreateService(System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N")));

        var result = service.GetFiles();

        Assert.NotNull(result.Error);
        Assert.Equal("files.errorSharedFolderMissing", result.ErrorCode);
        Assert.Empty(result.Files);
    }

    [Fact]
    public void Resolve_ValidId_ReturnsFile()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var path = temp.CreateFile("shared/子資料夾/答案.pdf", "abc");
        var service = CreateService(shared);
        var id = FileIdCodec.Encode(System.IO.Path.Combine("子資料夾", "答案.pdf"));

        var resolved = service.Resolve(id);

        Assert.Null(resolved.Error);
        Assert.Equal(path, resolved.FullPath);
        Assert.Equal(3, resolved.SizeBytes);
    }

    [Fact]
    public void Resolve_TraversalId_ReturnsError()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var service = CreateService(shared);
        var id = FileIdCodec.Encode("../../outside.txt");

        var resolved = service.Resolve(id);

        Assert.NotNull(resolved.Error);
        Assert.Equal("download.invalidPath", resolved.ErrorCode);
        Assert.Empty(resolved.FullPath);
    }

    [Fact]
    public void DownloadCounts_AreTrackedPerFile()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        temp.CreateFile("shared/a.pdf", "a");
        var service = CreateService(shared);
        var id = FileIdCodec.Encode("a.pdf");

        service.IncrementDownload(id);
        service.IncrementDownload(id);

        Assert.Equal(2, service.GetDownloadCount(id));
        Assert.Equal(2, service.TotalDownloads);
    }

    private static SharedFolderService CreateService(string sharedFolder)
    {
        var settings = new AppSettings { SharedFolder = sharedFolder, UploadFolder = sharedFolder + "_uploads" };
        return new SharedFolderService(new StaticSettingsProvider(settings));
    }
}
