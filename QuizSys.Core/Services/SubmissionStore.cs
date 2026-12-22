using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public sealed class SubmissionStoreException : Exception
{
    public SubmissionStoreException(string message) : base(message)
    {
    }

    public SubmissionStoreException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>
/// Stores upload metadata next to the uploaded files in a hidden folder. The manifest is the
/// source of truth for grading distribution; it is never parsed from display file names.
/// </summary>
public sealed class SubmissionStore
{
    public const string MetadataFolderName = ".quizsys";
    public const string ManifestFileName = "submissions.json";

    private static readonly ConcurrentDictionary<string, object> PathLocks =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly object _pathLock;

    public SubmissionStore(string uploadFolder)
    {
        if (string.IsNullOrWhiteSpace(uploadFolder))
        {
            throw new ArgumentException("Upload folder is required.", nameof(uploadFolder));
        }

        UploadFolder = Path.GetFullPath(uploadFolder);
        MetadataDirectory = Path.Combine(UploadFolder, MetadataFolderName);
        ManifestPath = Path.Combine(MetadataDirectory, ManifestFileName);
        _pathLock = PathLocks.GetOrAdd(ManifestPath, static _ => new object());
    }

    public string UploadFolder { get; }

    public string MetadataDirectory { get; }

    public string ManifestPath { get; }

    public SubmissionManifest Load()
    {
        lock (_pathLock)
        {
            return LoadUnsafe();
        }
    }

    public void Append(SubmissionRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (string.IsNullOrWhiteSpace(record.Id))
        {
            throw new ArgumentException("Submission id is required.", nameof(record));
        }

        lock (_pathLock)
        {
            SubmissionManifest manifest;
            try
            {
                manifest = LoadUnsafe();
            }
            catch (SubmissionStoreException)
            {
                throw;
            }

            if (manifest.Submissions.Any(existing => string.Equals(existing.Id, record.Id, StringComparison.Ordinal)))
            {
                throw new SubmissionStoreException("A submission with the same id already exists.");
            }

            manifest.Submissions.Add(record);
            WriteUnsafe(manifest);
        }
    }

    private SubmissionManifest LoadUnsafe()
    {
        if (!File.Exists(ManifestPath))
        {
            return new SubmissionManifest();
        }

        try
        {
            var json = File.ReadAllText(ManifestPath);
            var manifest = JsonSerializer.Deserialize<SubmissionManifest>(json, JsonOptions);
            if (manifest is null)
            {
                throw new SubmissionStoreException("Submission manifest is empty or invalid.");
            }

            if (manifest.Version <= 0)
            {
                manifest.Version = 1;
            }
            else if (manifest.Version > 1)
            {
                throw new SubmissionStoreException($"Unsupported submission manifest version {manifest.Version}.");
            }

            if (manifest.Submissions is null)
            {
                throw new SubmissionStoreException("Submission manifest has no submissions collection.");
            }

            foreach (var record in manifest.Submissions)
            {
                if (record is null || string.IsNullOrWhiteSpace(record.Id))
                {
                    throw new SubmissionStoreException("Submission manifest contains an invalid record.");
                }

                record.Fields ??= new Dictionary<string, string>(StringComparer.Ordinal);
                record.Files ??= [];
                foreach (var file in record.Files)
                {
                    if (file is null || string.IsNullOrWhiteSpace(file.SavedName))
                    {
                        throw new SubmissionStoreException("Submission manifest contains an invalid file entry.");
                    }
                }
            }

            return manifest;
        }
        catch (SubmissionStoreException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SubmissionStoreException("Submission manifest could not be read: " + ex.Message, ex);
        }
    }

    private void WriteUnsafe(SubmissionManifest manifest)
    {
        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(MetadataDirectory);
            tempPath = Path.Combine(MetadataDirectory, $"submissions.{Guid.NewGuid():N}.tmp");
            var json = JsonSerializer.Serialize(manifest, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, ManifestPath, overwrite: true);
            tempPath = null;
        }
        catch (Exception ex)
        {
            throw new SubmissionStoreException("Submission manifest could not be written: " + ex.Message, ex);
        }
        finally
        {
            if (tempPath is not null)
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Ignore cleanup failure; the temporary file is ignored by every reader.
                }
            }
        }
    }
}
