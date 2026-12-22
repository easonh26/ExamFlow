namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class SharedFolderService
{
    private readonly ISettingsProvider _settings;
    private readonly Dictionary<string, int> _downloadCounts = new(StringComparer.Ordinal);

    public SharedFolderService(ISettingsProvider settings)
    {
        _settings = settings;
    }

    public SharedFileListResult GetFiles() => GetFiles(_settings.Current);

    public SharedFileListResult GetFiles(AppSettings settings)
    {
        var root = settings.SharedFolder;

        if (string.IsNullOrWhiteSpace(root))
        {
            return Error("files.errorNoSharedFolder");
        }

        if (!Directory.Exists(root))
        {
            return Error("files.errorSharedFolderMissing");
        }

        var list = new List<SharedFileItem>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint
        };

        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", options))
            {
                var name = Path.GetFileName(path);
                if (name.StartsWith("~$", StringComparison.Ordinal)
                    || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                var relative = Path.GetRelativePath(root, path);
                var id = FileIdCodec.Encode(relative);
                var folder = Path.GetDirectoryName(relative) ?? string.Empty;
                list.Add(new SharedFileItem
                {
                    Id = id,
                    Name = name,
                    RelativePath = relative,
                    Folder = folder.Replace('\\', '/'),
                    SizeBytes = info.Length,
                    ModifiedAt = info.LastWriteTime,
                    DownloadCount = GetDownloadCount(id)
                });
            }
        }
        catch
        {
            return Error("files.errorReadFailed");
        }

        var files = list
            .OrderBy(f => f.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new SharedFileListResult
        {
            Files = files,
            TotalBytes = files.Sum(f => f.SizeBytes)
        };
    }

    public ResolvedSharedFile Resolve(string id) => Resolve(_settings.Current, id);

    public ResolvedSharedFile Resolve(AppSettings settings, string id)
    {
        if (!FileIdCodec.TryDecode(id, out var relative))
        {
            return ResolveError("download.invalidId");
        }

        var root = settings.SharedFolder;
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return ResolveError("download.folderMissing");
        }

        if (!PathSafety.TryResolveUnderRoot(root, relative, out var fullPath))
        {
            return ResolveError("download.invalidPath");
        }

        if (!File.Exists(fullPath))
        {
            return ResolveError("download.notFound");
        }

        try
        {
            var info = new FileInfo(fullPath);
            return new ResolvedSharedFile
            {
                FullPath = fullPath,
                Name = info.Name,
                SizeBytes = info.Length,
                ModifiedAt = info.LastWriteTime
            };
        }
        catch
        {
            return ResolveError("download.readFailed");
        }
    }

    public void IncrementDownload(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        lock (_downloadCounts)
        {
            _downloadCounts.TryGetValue(id, out var count);
            _downloadCounts[id] = count + 1;
        }
    }

    public int GetDownloadCount(string id)
    {
        lock (_downloadCounts)
        {
            return _downloadCounts.TryGetValue(id, out var count) ? count : 0;
        }
    }

    public int TotalDownloads
    {
        get
        {
            lock (_downloadCounts)
            {
                return _downloadCounts.Values.Sum();
            }
        }
    }

    private static SharedFileListResult Error(string errorCode) => new()
    {
        ErrorCode = errorCode,
        Error = PortalStrings.DescribeError(PortalLanguages.ZhHant, errorCode, null)
    };

    private static ResolvedSharedFile ResolveError(string errorCode) => new()
    {
        ErrorCode = errorCode,
        Error = PortalStrings.DescribeError(PortalLanguages.ZhHant, errorCode, null)
    };
}
