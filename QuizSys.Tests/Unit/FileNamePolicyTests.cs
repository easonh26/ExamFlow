namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class FileNamePolicyTests
{
    [Theory]
    [InlineData("../../evil.pdf", "evil.pdf")]
    [InlineData("..\\..\\evil.pdf", "evil.pdf")]
    [InlineData(" bad<>:\"|?*name.pdf ", "bad_______name.pdf")]
    public void SanitizeOriginalFileName_RemovesUnsafeParts(string input, string expected)
    {
        Assert.Equal(expected, FileNamePolicy.SanitizeOriginalFileName(input));
    }

    [Fact]
    public void SanitizeOriginalFileName_HandlesWindowsReservedNames()
    {
        Assert.Equal("_CON.pdf", FileNamePolicy.SanitizeOriginalFileName("CON.pdf"));
        Assert.Equal("_NUL.txt", FileNamePolicy.SanitizeOriginalFileName("NUL.txt"));
    }

    [Fact]
    public void SanitizeOriginalFileName_TruncatesLongNamesButKeepsExtension()
    {
        var input = new string('a', 300) + ".pdf";
        var result = FileNamePolicy.SanitizeOriginalFileName(input);

        Assert.True(result.Length <= 140);
        Assert.EndsWith(".pdf", result);
    }

    [Fact]
    public void SanitizeOriginalFileName_UsesFallbackForEmptyName()
    {
        Assert.Equal("upload", FileNamePolicy.SanitizeOriginalFileName("   "));
    }

    [Fact]
    public void BuildStudentTag_UsesStableFieldOrderAndSanitizes()
    {
        var fields = new Dictionary<string, string>
        {
            [StudentFieldKeys.Name] = "王小明",
            [StudentFieldKeys.StudentId] = "112001",
            [StudentFieldKeys.ClassName] = "資工一",
            [StudentFieldKeys.SeatNo] = "12"
        };

        Assert.Equal("112001_王小明_資工一_12", FileNamePolicy.BuildStudentTag(fields));
        Assert.Equal("未填", FileNamePolicy.BuildStudentTag(new Dictionary<string, string>()));
    }

    [Theory]
    [InlineData("../../evil", ".._.._evil")]
    [InlineData("CON", "_CON")]
    [InlineData("  ..  ", "未命名")]
    [InlineData("班級/王小明", "班級_王小明")]
    public void SanitizePathSegment_RemovesTraversalAndReservedNames(string input, string expected)
    {
        Assert.Equal(expected, FileNamePolicy.SanitizePathSegment(input, 80, "未命名"));
    }

    [Fact]
    public void BuildSavedFileName_UsesTimestampTagAndOriginal()
    {
        var now = new DateTimeOffset(2026, 11, 6, 10, 41, 58, TimeSpan.Zero);

        var name = FileNamePolicy.BuildSavedFileName(now, "王小明", "答案.pdf");

        Assert.Equal("20261106-104158_王小明_答案.pdf", name);
    }

    [Fact]
    public void BuildSavedFileName_AddsCollisionSuffixBeforeExtension()
    {
        var now = new DateTimeOffset(2026, 11, 6, 10, 41, 58, TimeSpan.Zero);

        var name = FileNamePolicy.BuildSavedFileName(now, "王小明", "答案.pdf", 2);

        Assert.Equal("20261106-104158_王小明_答案_2.pdf", name);
        Assert.Equal("20261106-104158_未填_答案.pdf", FileNamePolicy.BuildSavedFileName(now, null, "答案.pdf"));
    }

    [Theory]
    [InlineData("answer.pdf", true)]
    [InlineData("answer.DOCX", true)]
    [InlineData("answer.zip", true)]
    [InlineData("answer.exe", false)]
    [InlineData("answer.ps1", false)]
    [InlineData("answer", false)]
    [InlineData("answer.svg", false)]
    public void IsAllowedExtension_EnforcesWhitelist(string name, bool expected)
    {
        Assert.Equal(expected, FileNamePolicy.IsAllowedExtension(name));
    }
}
