using System.Text;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public static class FileNamePolicy
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".ppt", ".pptx", ".xls", ".xlsx",
        ".odt", ".ods", ".odp", ".txt", ".rtf", ".csv", ".md",
        ".zip", ".7z", ".rar", ".tar", ".gz",
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic",
        ".mp3", ".mp4", ".wav", ".m4a"
    };

    public static IReadOnlyCollection<string> AcceptedExtensions => AllowedExtensions;

    public static string AcceptedExtensionsCsv => string.Join(",", AllowedExtensions.OrderBy(x => x));

    public static string AcceptedExtensionsLabel =>
        "PDF、Office 文件、壓縮檔、TXT、圖片、音訊";

    public static bool IsAllowedExtension(string? fileName)
    {
        var extension = Path.GetExtension(SanitizeOriginalFileName(fileName));
        return !string.IsNullOrEmpty(extension) && AllowedExtensions.Contains(extension);
    }

    public static string SanitizeOriginalFileName(string? fileName)
    {
        var value = fileName ?? string.Empty;

        value = value.Replace('\\', '/');
        var slash = value.LastIndexOf('/');
        if (slash >= 0)
        {
            value = value[(slash + 1)..];
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsControl(ch) || "<>:\"/\\|?*".Contains(ch))
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(ch);
            }
        }

        value = builder.ToString().Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(value))
        {
            value = "upload";
        }

        value = TruncateFileName(value, 140);

        var baseName = Path.GetFileNameWithoutExtension(value);
        if (ReservedNames.Contains(baseName))
        {
            value = "_" + value;
        }

        return value;
    }

    /// <summary>
    /// Sanitizes one path segment (TA name, student folder, etc.). It never returns separators,
    /// parent-directory markers, trailing dots/spaces or Windows device names.
    /// </summary>
    public static string SanitizePathSegment(string? value, int maxLength = 80, string fallback = "未命名")
    {
        var text = (value ?? string.Empty).Trim();
        var builder = new StringBuilder(text.Length);
        var previousWasSpace = false;
        foreach (var ch in text)
        {
            if (char.IsControl(ch) || "<>:\"/\\|?*".Contains(ch))
            {
                builder.Append('_');
                previousWasSpace = false;
            }
            else if (char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace)
                {
                    builder.Append(' ');
                }

                previousWasSpace = true;
            }
            else
            {
                builder.Append(ch);
                previousWasSpace = false;
            }
        }

        var result = builder.ToString().Trim().TrimEnd('.', ' ');
        if (result.Length == 0 || result is "." or "..")
        {
            return fallback;
        }

        var limit = Math.Max(1, maxLength);
        if (result.Length > limit)
        {
            result = result[..limit].Trim().TrimEnd('.', ' ');
            if (result.Length == 0)
            {
                return fallback;
            }
        }

        if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(result)))
        {
            result = "_" + result;
        }

        return result;
    }

    public static string BuildStudentTag(IReadOnlyDictionary<string, string>? fields)
    {
        if (fields is null || fields.Count == 0)
        {
            return "未填";
        }

        var orderedKeys = new[]
        {
            StudentFieldKeys.StudentId,
            StudentFieldKeys.Name,
            StudentFieldKeys.ClassName,
            StudentFieldKeys.Department,
            StudentFieldKeys.SeatNo
        };

        var values = new List<string>();
        foreach (var key in orderedKeys)
        {
            if (fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                values.Add(value.Trim());
            }
        }

        if (values.Count == 0)
        {
            return "未填";
        }

        return SanitizePathSegment(string.Join("_", values), 60, "未填");
    }

    public static string BuildSavedFileName(
        DateTimeOffset localTime,
        string? studentTag,
        string originalFileName,
        int collisionIndex = 1)
    {
        var tag = string.IsNullOrWhiteSpace(studentTag)
            ? "未填"
            : SanitizePathSegment(studentTag, 60, "未填");
        var original = SanitizeOriginalFileName(originalFileName);
        var suffix = collisionIndex <= 1 ? string.Empty : "_" + collisionIndex;
        var extension = Path.GetExtension(original);
        var baseName = Path.GetFileNameWithoutExtension(original);
        if (string.IsNullOrEmpty(extension))
        {
            extension = string.Empty;
            baseName = original;
        }

        return $"{localTime:yyyyMMdd-HHmmss}_{tag}_{baseName}{suffix}{extension}";
    }

    public static string TruncateFileName(string fileName, int maxLength)
    {
        if (fileName.Length <= maxLength)
        {
            return fileName;
        }

        var extension = Path.GetExtension(fileName);
        if (extension.Length >= maxLength)
        {
            return fileName[..maxLength];
        }

        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var room = Math.Max(1, maxLength - extension.Length);
        if (baseName.Length <= room)
        {
            return fileName;
        }

        return baseName[..room] + extension;
    }
}
