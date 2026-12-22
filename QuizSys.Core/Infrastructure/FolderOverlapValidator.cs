namespace QuizSys.Core.Infrastructure;

public static class FolderOverlapValidator
{
    public static bool AreOverlapping(string first, string second)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(second))
        {
            return false;
        }

        try
        {
            var a = Canonicalize(first);
            var b = Canonicalize(second);

            return a.Equals(b, StringComparison.OrdinalIgnoreCase)
                || a.StartsWith(b, StringComparison.OrdinalIgnoreCase)
                || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string Canonicalize(string path)
    {
        var full = Path.GetFullPath(path);
        try
        {
            if (Directory.Exists(full))
            {
                var target = new DirectoryInfo(full).ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    full = target.FullName;
                }
            }
        }
        catch
        {
            // Fall back to the lexical path.
        }

        return PathSafety.EnsureTrailingSeparator(full);
    }

    public static string? Validate(string sharedFolder, string uploadFolder)
    {
        if (string.IsNullOrWhiteSpace(sharedFolder))
        {
            return "請選擇分享資料夾。";
        }

        if (string.IsNullOrWhiteSpace(uploadFolder))
        {
            return "請選擇上傳資料夾。";
        }

        if (AreOverlapping(sharedFolder, uploadFolder))
        {
            return "上傳資料夾不可與分享資料夾重疊，以免學生答案被公開下載。";
        }

        return null;
    }
}
