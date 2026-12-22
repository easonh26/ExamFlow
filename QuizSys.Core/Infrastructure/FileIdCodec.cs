using System.Text;

namespace QuizSys.Core.Infrastructure;

public static class FileIdCodec
{
    public static string Encode(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return string.Empty;
        }

        var normalized = relativePath.Replace('\\', '/');
        return ToBase64Url(Encoding.UTF8.GetBytes(normalized));
    }

    public static bool TryDecode(string id, out string relativePath)
    {
        relativePath = string.Empty;

        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        try
        {
            var bytes = FromBase64Url(id);
            relativePath = Encoding.UTF8.GetString(bytes).Replace('/', Path.DirectorySeparatorChar);
            return relativePath.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static byte[] FromBase64Url(string value)
    {
        var text = value.Replace('-', '+').Replace('_', '/');
        switch (text.Length % 4)
        {
            case 2:
                text += "==";
                break;
            case 3:
                text += "=";
                break;
            case 1:
                throw new FormatException("Invalid Base64Url length.");
        }

        return Convert.FromBase64String(text);
    }
}
