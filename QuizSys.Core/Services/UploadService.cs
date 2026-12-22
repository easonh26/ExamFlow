using System.Security.Cryptography;

namespace QuizSys.Core.Services;

using Microsoft.AspNetCore.Http;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class UploadService
{
    private readonly ISettingsProvider _settings;
    private readonly TimeProvider _timeProvider;
    private readonly object _nameLock = new();

    public UploadService(ISettingsProvider settings, TimeProvider? timeProvider = null)
    {
        _settings = settings;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public event EventHandler<UploadResult>? UploadSaved;

    /// <summary>
    /// Validates and saves one student submission. All files in the request belong to the same
    /// submission and are committed atomically; a failure never leaves partial files or metadata.
    /// </summary>
    public async Task<UploadResult> SaveSubmissionAsync(
        AppSettings settings,
        IReadOnlyList<IFormFile>? files,
        IReadOnlyDictionary<string, string?>? rawFields,
        CancellationToken cancellationToken = default)
    {
        var setup = settings.ExamSetup;
        if (!setup.Upload.OpenOnStart)
        {
            return Fail(UploadErrorKind.Disabled, "err.uploadClosed");
        }

        var fileList = (files ?? []).Where(file => file is not null).ToList();
        if (fileList.Count == 0)
        {
            return Fail(UploadErrorKind.Validation, "err.noFiles");
        }

        var maxFiles = setup.Upload.EffectiveMaxFiles;
        if (fileList.Count > maxFiles)
        {
            return Fail(
                UploadErrorKind.Validation,
                "err.tooManyFiles",
                new Dictionary<string, string> { ["max"] = maxFiles.ToString() });
        }

        var maxBytes = Math.Max(1, settings.MaxUploadMB) * 1024L * 1024L;
        var validatedFiles = new List<ValidatedFile>(fileList.Count);
        foreach (var file in fileList)
        {
            var originalName = FileNamePolicy.SanitizeOriginalFileName(file.FileName);
            if (file.Length <= 0)
            {
                return Fail(
                    UploadErrorKind.Validation,
                    "err.fileEmpty",
                    new Dictionary<string, string> { ["file"] = originalName });
            }

            if (!FileNamePolicy.IsAllowedExtension(originalName))
            {
                return Fail(
                    UploadErrorKind.Validation,
                    "err.unsupportedExtension",
                    new Dictionary<string, string> { ["file"] = originalName });
            }

            if (file.Length > maxBytes)
            {
                return Fail(
                    UploadErrorKind.TooLarge,
                    "err.fileTooLarge",
                    new Dictionary<string, string>
                    {
                        ["file"] = originalName,
                        ["max"] = settings.MaxUploadMB.ToString()
                    });
            }

            validatedFiles.Add(new ValidatedFile(file, originalName));
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in setup.Fields.Where(field => field.Enabled))
        {
            var key = field.Key;
            var value = rawFields is not null && rawFields.TryGetValue(key, out var raw)
                ? (raw ?? string.Empty).Trim()
                : string.Empty;

            if (field.Required && value.Length == 0)
            {
                return Fail(
                    UploadErrorKind.Validation,
                    "err.fieldRequired",
                    new Dictionary<string, string> { ["field"] = key });
            }

            var valueError = StudentFieldPolicy.ValidateRawValue(key, value);
            if (valueError == StudentFieldValueError.TooLong)
            {
                return Fail(
                    UploadErrorKind.Validation,
                    "err.fieldTooLong",
                    new Dictionary<string, string>
                    {
                        ["field"] = key,
                        ["max"] = StudentFieldPolicy.Get(key).MaxLength.ToString()
                    });
            }

            if (valueError == StudentFieldValueError.InvalidCharacter)
            {
                return Fail(
                    UploadErrorKind.Validation,
                    "err.fieldInvalid",
                    new Dictionary<string, string> { ["field"] = key });
            }

            fields[key] = value;
        }

        if (setup.FileNameRule.Enabled)
        {
            if (!UploadFileNameRule.TryCreate(setup.FileNameRule.Template, setup, out var rule, out _) || rule is null)
            {
                return Fail(UploadErrorKind.Server, "err.invalidFileNameRule");
            }

            foreach (var file in validatedFiles)
            {
                var stem = Path.GetFileNameWithoutExtension(file.OriginalName);
                if (rule.IsMatch(stem, fields))
                {
                    continue;
                }

                var example = rule.BuildExample(fields, Path.GetExtension(file.OriginalName));
                return Fail(
                    UploadErrorKind.Validation,
                    "err.fileNameRuleMismatch",
                    new Dictionary<string, string>
                    {
                        ["file"] = file.OriginalName,
                        ["pattern"] = rule.Template,
                        ["example"] = example
                    });
            }
        }

        if (FolderOverlapValidator.Validate(settings.SharedFolder, settings.UploadFolder) is not null)
        {
            return Fail(UploadErrorKind.Validation, "err.uploadFolderOverlap");
        }

        try
        {
            Directory.CreateDirectory(settings.UploadFolder);
        }
        catch
        {
            return Fail(UploadErrorKind.Server, "err.folderUnavailable");
        }

        var now = _timeProvider.GetLocalNow();
        var studentTag = FileNamePolicy.BuildStudentTag(fields);
        var reserved = ReserveFiles(settings.UploadFolder, now, studentTag, validatedFiles);
        if (reserved is null)
        {
            return Fail(UploadErrorKind.Server, "err.saveFailed");
        }

        SubmissionStore? store = null;
        try
        {
            store = new SubmissionStore(settings.UploadFolder);
            foreach (var item in reserved)
            {
                await using var stream = new FileStream(
                    item.TempPath,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None,
                    64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                await item.Source.CopyToAsync(stream, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            foreach (var item in reserved)
            {
                File.Move(item.TempPath, item.FinalPath, overwrite: false);
            }

            var submissionId = CreateSubmissionId(now);
            var record = new SubmissionRecord
            {
                Id = submissionId,
                SubmittedAt = now,
                Fields = new Dictionary<string, string>(fields, StringComparer.Ordinal),
                Files = reserved
                    .Select(item => new SubmissionFileRecord
                    {
                        OriginalName = item.OriginalName,
                        SavedName = item.SavedName,
                        SizeBytes = item.Source.Length
                    })
                    .ToList()
            };
            store.Append(record);

            var names = reserved.Select(item => item.SavedName).ToArray();
            var paths = reserved.Select(item => item.FinalPath).ToArray();
            var result = UploadResult.Ok(
                submissionId,
                names,
                paths,
                reserved.Sum(item => item.Source.Length),
                PortalStrings.Get(PortalLanguages.ZhHant, "upload.successTitle"));

            try
            {
                UploadSaved?.Invoke(this, result);
            }
            catch
            {
                // A subscriber failure must not turn a committed upload into an error response.
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            Cleanup(reserved);
            return Fail(UploadErrorKind.Server, "err.cancelled");
        }
        catch
        {
            Cleanup(reserved);
            return Fail(UploadErrorKind.Server, "err.saveFailed");
        }
    }

    public IReadOnlyList<UploadItem> ListUploadedFiles() => ListUploadedFiles(_settings.Current);

    public IReadOnlyList<UploadItem> ListUploadedFiles(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.UploadFolder) || !Directory.Exists(settings.UploadFolder))
        {
            return Array.Empty<UploadItem>();
        }

        try
        {
            return Directory.EnumerateFiles(settings.UploadFolder, "*", SearchOption.TopDirectoryOnly)
                .Where(path => !path.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
                .Select(path =>
                {
                    var info = new FileInfo(path);
                    return new UploadItem
                    {
                        FileName = info.Name,
                        FullPath = info.FullName,
                        SizeBytes = info.Length,
                        ModifiedAt = info.LastWriteTime
                    };
                })
                .OrderByDescending(item => item.ModifiedAt)
                .ToArray();
        }
        catch
        {
            return Array.Empty<UploadItem>();
        }
    }

    public void DeleteStaleParts(TimeSpan maxAge)
    {
        var folder = _settings.Current.UploadFolder;
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return;
        }

        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.part", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (DateTimeOffset.UtcNow - info.LastWriteTimeUtc > maxAge)
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // Ignore individual cleanup failures.
                }
            }
        }
        catch
        {
            // Ignore: stale cleanup must never block startup.
        }
    }

    private List<ReservedFile>? ReserveFiles(
        string folder,
        DateTimeOffset now,
        string studentTag,
        IReadOnlyList<ValidatedFile> files)
    {
        lock (_nameLock)
        {
            var reserved = new List<ReservedFile>(files.Count);
            foreach (var file in files)
            {
                var found = false;
                for (var index = 1; index <= 9999; index++)
                {
                    var savedName = FileNamePolicy.BuildSavedFileName(now, studentTag, file.OriginalName, index);
                    var finalPath = Path.Combine(folder, savedName);
                    var tempPath = finalPath + ".part";
                    if (File.Exists(finalPath) || File.Exists(tempPath))
                    {
                        continue;
                    }

                    try
                    {
                        using var _ = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                        reserved.Add(new ReservedFile(file.Source, file.OriginalName, savedName, finalPath, tempPath));
                        found = true;
                        break;
                    }
                    catch (IOException)
                    {
                        // The name was taken between checks; try the next suffix.
                    }
                    catch
                    {
                        Cleanup(reserved);
                        return null;
                    }
                }

                if (!found)
                {
                    Cleanup(reserved);
                    return null;
                }
            }

            return reserved;
        }
    }

    private static void Cleanup(IReadOnlyList<ReservedFile> reserved)
    {
        foreach (var item in reserved)
        {
            TryDelete(item.TempPath);
            TryDelete(item.FinalPath);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }

    private static UploadResult Fail(
        UploadErrorKind kind,
        string errorKey,
        IReadOnlyDictionary<string, string>? args = null)
    {
        var message = PortalStrings.DescribeError(PortalLanguages.ZhHant, errorKey, args);
        return UploadResult.Fail(kind, errorKey, message, args);
    }

    private static string CreateSubmissionId(DateTimeOffset now)
    {
        Span<byte> bytes = stackalloc byte[4];
        RandomNumberGenerator.Fill(bytes);
        return $"{now:yyyyMMdd-HHmmss}-{Convert.ToHexString(bytes).ToLowerInvariant()}";
    }

    private sealed record ValidatedFile(IFormFile Source, string OriginalName);

    private sealed record ReservedFile(
        IFormFile Source,
        string OriginalName,
        string SavedName,
        string FinalPath,
        string TempPath);
}
