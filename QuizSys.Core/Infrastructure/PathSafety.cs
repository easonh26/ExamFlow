namespace QuizSys.Core.Infrastructure;

public static class PathSafety
{
    private static readonly char[] Separators = ['\\', '/'];

    public static bool TryResolveUnderRoot(string root, string relativePath, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        if (relativePath.IndexOf('\0') >= 0 || relativePath.Contains(':'))
        {
            return false;
        }

        if (Path.IsPathRooted(relativePath))
        {
            return false;
        }

        var parts = relativePath.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".."))
        {
            return false;
        }

        string canonicalRoot;
        string candidate;
        try
        {
            canonicalRoot = EnsureTrailingSeparator(Path.GetFullPath(root));
            var combined = Path.Combine(canonicalRoot, string.Join(Path.DirectorySeparatorChar, parts));
            candidate = Path.GetFullPath(combined);
        }
        catch
        {
            return false;
        }

        if (!candidate.StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ContainsReparsePointDirectory(canonicalRoot, parts))
        {
            return false;
        }

        if (File.Exists(candidate))
        {
            try
            {
                var target = File.ResolveLinkTarget(candidate, returnFinalTarget: true);
                if (target is not null && !IsSameOrUnder(canonicalRoot, target.FullName))
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        fullPath = candidate;
        return true;
    }

    private static bool ContainsReparsePointDirectory(string canonicalRoot, string[] parts)
    {
        var current = canonicalRoot;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            current = Path.Combine(current, parts[index]);
            if (!Directory.Exists(current))
            {
                return false;
            }

            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsSameOrUnder(string root, string candidate)
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        try
        {
            var canonicalRoot = EnsureTrailingSeparator(Path.GetFullPath(root));
            var canonicalCandidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return (canonicalCandidate + Path.DirectorySeparatorChar)
                .StartsWith(canonicalRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static string EnsureTrailingSeparator(string path)
    {
        var full = Path.GetFullPath(path);
        return full.EndsWith(Path.DirectorySeparatorChar)
            ? full
            : full + Path.DirectorySeparatorChar;
    }
}
