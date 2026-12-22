namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;

public sealed class PathSafetyTests
{
    [Fact]
    public void TryResolveUnderRoot_AllowsNormalRelativePath()
    {
        using var temp = new Support.TempDirectory();
        var root = temp.CreateFolder("shared");
        temp.CreateFolder("shared/講義");
        var file = temp.CreateFile("shared/講義/期中考試題.pdf", "pdf");

        var ok = PathSafety.TryResolveUnderRoot(root, "講義/期中考試題.pdf", out var full);

        Assert.True(ok);
        Assert.Equal(file, full);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("..\\escape.txt")]
    [InlineData("a/../../escape.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("a\0b.txt")]
    [InlineData("")]
    [InlineData(".")]
    public void TryResolveUnderRoot_RejectsUnsafePaths(string relative)
    {
        using var temp = new Support.TempDirectory();
        var root = temp.CreateFolder("shared");

        Assert.False(PathSafety.TryResolveUnderRoot(root, relative, out _));
    }

    [Fact]
    public void TryResolveUnderRoot_RejectsSymlinkPointingOutsideRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new Support.TempDirectory();
        var root = temp.CreateFolder("shared");
        var outside = temp.CreateFile("outside/secret.txt", "secret");
        var link = System.IO.Path.Combine(root, "link.txt");
        File.CreateSymbolicLink(link, outside);

        Assert.False(PathSafety.TryResolveUnderRoot(root, "link.txt", out _));
    }

    [Fact]
    public void TryResolveUnderRoot_RejectsDirectorySymlinkEscape()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var temp = new Support.TempDirectory();
        var root = temp.CreateFolder("shared");
        var outside = temp.CreateFolder("outside");
        temp.CreateFile("outside/secret.txt", "secret");
        Directory.CreateSymbolicLink(System.IO.Path.Combine(root, "link"), outside);

        Assert.False(PathSafety.TryResolveUnderRoot(root, "link/secret.txt", out _));
    }

    [Fact]
    public void IsSameOrUnder_DetectsSiblingAndNestedPaths()
    {
        using var temp = new Support.TempDirectory();
        var root = temp.CreateFolder("shared");
        var nested = temp.CreateFolder("shared/子資料夾");
        var sibling = temp.CreateFolder("shared2");

        Assert.True(PathSafety.IsSameOrUnder(root, nested));
        Assert.False(PathSafety.IsSameOrUnder(root, sibling));
    }
}
