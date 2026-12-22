using System.Text.Json.Serialization;

namespace QuizSys.Core.Models;

public sealed class AppSettings
{
    public string SharedFolder { get; set; } = string.Empty;

    public string UploadFolder { get; set; } = string.Empty;

    public int Port { get; set; } = 8080;

    public int MaxUploadMB { get; set; } = 100;

    public bool AutoStartServer { get; set; } = false;

    public bool PreventSleep { get; set; } = true;

    public ExamSetup ExamSetup { get; set; } = new();

    public static AppSettings CreateDefault()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = AppContext.BaseDirectory;
        }

        return new AppSettings
        {
            UploadFolder = Path.Combine(documents, "ExamFlow", "Uploads")
        };
    }

    public void Normalize()
    {
        SharedFolder ??= string.Empty;
        UploadFolder ??= string.Empty;
        ExamSetup ??= new ExamSetup();
        ExamSetup.Normalize();
    }

    public AppSettings Clone() => new()
    {
        SharedFolder = SharedFolder,
        UploadFolder = UploadFolder,
        Port = Port,
        MaxUploadMB = MaxUploadMB,
        AutoStartServer = AutoStartServer,
        PreventSleep = PreventSleep,
        ExamSetup = ExamSetup.Clone()
    };
}

public sealed class SharedFileItem
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string Folder { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTimeOffset ModifiedAt { get; init; }
    public int DownloadCount { get; init; }
}

public sealed class SharedFileListResult
{
    public IReadOnlyList<SharedFileItem> Files { get; init; } = Array.Empty<SharedFileItem>();
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }
    public long TotalBytes { get; init; }
}

public sealed class ResolvedSharedFile
{
    public string FullPath { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public DateTimeOffset ModifiedAt { get; init; }
    public long SizeBytes { get; init; }
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }
}

public enum UploadErrorKind
{
    None,
    Disabled,
    Validation,
    TooLarge,
    Server
}

public sealed class UploadResult
{
    public bool Success { get; init; }
    public UploadErrorKind ErrorKind { get; init; }
    public string ErrorKey { get; init; } = string.Empty;
    public IReadOnlyDictionary<string, string> ErrorArgs { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
    public string Message { get; init; } = string.Empty;
    public string? SubmissionId { get; init; }
    public string? SavedFileName { get; init; }
    public string? SavedPath { get; init; }
    public IReadOnlyList<string> SavedFileNames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> SavedPaths { get; init; } = Array.Empty<string>();
    public long SizeBytes { get; init; }

    public static UploadResult Ok(
        string submissionId,
        IReadOnlyList<string> savedFileNames,
        IReadOnlyList<string> savedPaths,
        long sizeBytes,
        string message = "上傳成功") => new()
        {
            Success = true,
            ErrorKind = UploadErrorKind.None,
            Message = message,
            SubmissionId = submissionId,
            SavedFileName = savedFileNames.FirstOrDefault(),
            SavedPath = savedPaths.FirstOrDefault(),
            SavedFileNames = savedFileNames,
            SavedPaths = savedPaths,
            SizeBytes = sizeBytes
        };

    public static UploadResult Fail(
        UploadErrorKind kind,
        string errorKey,
        string message,
        IReadOnlyDictionary<string, string>? args = null) => new()
        {
            Success = false,
            ErrorKind = kind,
            ErrorKey = errorKey,
            ErrorArgs = args ?? new Dictionary<string, string>(StringComparer.Ordinal),
            Message = message
        };
}

public sealed class ActivityLogEntry
{
    public DateTimeOffset Timestamp { get; init; }
    public string Category { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? ClientIp { get; init; }
    public bool Success { get; init; }

    [JsonIgnore]
    public string TimeText => Timestamp.ToLocalTime().ToString("HH:mm:ss");
}

public sealed class NetworkAddress
{
    public string Ip { get; init; } = string.Empty;
    public string AdapterName { get; init; } = string.Empty;
    public bool IsPrivate { get; init; }
}

public sealed class ServerUrl
{
    public string Label { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
}

public sealed class FileListResponse
{
    public IReadOnlyList<SharedFileItem> Files { get; init; } = Array.Empty<SharedFileItem>();
    public string? Error { get; init; }
    public string? ErrorCode { get; init; }
    public long TotalBytes { get; init; }
    public int Count { get; init; }
}

public sealed class PublicConfigResponse
{
    public string Language { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Notice { get; init; } = string.Empty;
    public string BrandName { get; init; } = string.Empty;
    public bool UploadConfigured { get; init; }
    public bool UploadOpen { get; init; }
    public int MaxUploadMB { get; init; }
    public bool AllowMultipleFiles { get; init; }
    public int MaxFilesPerSubmission { get; init; }
    public bool FileNameRuleEnabled { get; init; }
    public string FileNameRule { get; init; } = string.Empty;
}
