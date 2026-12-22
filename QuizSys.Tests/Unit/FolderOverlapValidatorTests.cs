namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;

public sealed class FolderOverlapValidatorTests
{
    [Fact]
    public void AreOverlapping_DetectsSameNestedAndSiblingPaths()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var nested = temp.CreateFolder("shared/uploads");
        var sibling = temp.CreateFolder("shared2");
        var upload = temp.CreateFolder("uploads");

        Assert.True(FolderOverlapValidator.AreOverlapping(shared, shared));
        Assert.True(FolderOverlapValidator.AreOverlapping(shared, nested));
        Assert.True(FolderOverlapValidator.AreOverlapping(nested, shared));
        Assert.False(FolderOverlapValidator.AreOverlapping(shared, sibling));
        Assert.False(FolderOverlapValidator.AreOverlapping(shared, upload));
    }

    [Fact]
    public void AreOverlapping_IsCaseInsensitiveAndIgnoresTrailingSeparators()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Assert.True(FolderOverlapValidator.AreOverlapping(@"C:\Exam", @"c:\exam\"));
    }

    [Fact]
    public void AreOverlapping_ReturnsFalseForEmptyValues()
    {
        Assert.False(FolderOverlapValidator.AreOverlapping("", "C:\\Exam"));
        Assert.False(FolderOverlapValidator.AreOverlapping("C:\\Exam", ""));
    }

    [Fact]
    public void AreOverlapping_ResolvesSymlinkedUploadFolder()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var actualUploads = temp.CreateFolder("shared/uploads");
        var link = System.IO.Path.Combine(temp.Path, "upload-link");
        Directory.CreateSymbolicLink(link, actualUploads);

        Assert.True(FolderOverlapValidator.AreOverlapping(shared, link));
    }

    [Fact]
    public void Validate_ReturnsNullForSeparateFolders()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var upload = temp.CreateFolder("uploads");

        Assert.Null(FolderOverlapValidator.Validate(shared, upload));
    }

    [Fact]
    public void Validate_ReturnsMessageWhenFoldersOverlap()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");

        var error = FolderOverlapValidator.Validate(shared, System.IO.Path.Combine(shared, "uploads"));

        Assert.NotNull(error);
        Assert.Contains("重疊", error);
    }
}
