namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;

public sealed class FileIdCodecTests
{
    [Theory]
    [InlineData("期中考試題.pdf")]
    [InlineData("資料夾/說明文件.docx")]
    [InlineData("a b/c d.txt")]
    [InlineData("圖片/題目圖.png")]
    public void EncodeDecode_RoundTripsChineseAndSpaces(string relative)
    {
        var id = FileIdCodec.Encode(relative);

        Assert.DoesNotContain('+', id);
        Assert.DoesNotContain('/', id);
        Assert.DoesNotContain('=', id);

        Assert.True(FileIdCodec.TryDecode(id, out var decoded));
        var expected = relative.Replace('/', System.IO.Path.DirectorySeparatorChar);
        Assert.Equal(expected, decoded);
    }

    [Fact]
    public void Encode_EmptyPath_ReturnsEmpty()
    {
        Assert.Equal(string.Empty, FileIdCodec.Encode(""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64 !")]
    [InlineData("a")]
    public void TryDecode_RejectsInvalidValues(string id)
    {
        Assert.False(FileIdCodec.TryDecode(id, out _));
    }
}
