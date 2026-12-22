using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public sealed class SettingsImportResult
{
    public bool Success { get; init; }
    public AppSettings? Settings { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();

    public string ErrorText => string.Join(Environment.NewLine, Errors);

    public static SettingsImportResult Ok(AppSettings settings) => new()
    {
        Success = true,
        Settings = settings
    };

    public static SettingsImportResult Fail(params string[] errors) => new()
    {
        Success = false,
        Errors = errors
    };

    public static SettingsImportResult Fail(IEnumerable<string> errors) => new()
    {
        Success = false,
        Errors = errors.ToArray()
    };
}

/// <summary>
/// Exports and imports the portable part of the settings. Folder paths stay on the machine
/// and are never written to an export file or overwritten by an import.
/// </summary>
public sealed class SettingsTransferService
{
    public const string FormatName = "ExamFlow.Settings";
    public const int CurrentVersion = 1;
    public const int MaxFileBytes = 1024 * 1024;
    private const int MaxJsonDepth = 32;

    private static readonly JsonSerializerOptions ExportOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = MaxJsonDepth
    };

    private static readonly JsonSerializerOptions ImportOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        MaxDepth = MaxJsonDepth
    };

    private readonly TimeProvider _timeProvider;

    public SettingsTransferService(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string ExportToJson(AppSettings settings, DateTimeOffset exportedAt)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var snapshot = settings.Clone();
        snapshot.Normalize();
        var package = new SettingsPackage
        {
            Format = FormatName,
            Version = CurrentVersion,
            ExportedAt = exportedAt.ToUniversalTime(),
            Settings = new PortableSettings
            {
                Port = snapshot.Port,
                MaxUploadMB = snapshot.MaxUploadMB,
                AutoStartServer = snapshot.AutoStartServer,
                PreventSleep = snapshot.PreventSleep,
                ExamSetup = snapshot.ExamSetup
            }
        };
        return JsonSerializer.Serialize(package, ExportOptions) + Environment.NewLine;
    }

    public async Task ExportToFileAsync(
        string path,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Export path is required.", nameof(path));
        }

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = ExportToJson(settings, _timeProvider.GetUtcNow());
        var tempPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(false), cancellationToken);
            File.Move(tempPath, fullPath, overwrite: true);
            tempPath = string.Empty;
        }
        finally
        {
            if (!string.IsNullOrEmpty(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup; the original export file is left unchanged.
                }
            }
        }
    }

    public async Task<SettingsImportResult> ImportFromFileAsync(
        string path,
        AppSettings currentSettings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(currentSettings);
        if (string.IsNullOrWhiteSpace(path))
        {
            return SettingsImportResult.Fail("請選擇要匯入的設定檔。");
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return SettingsImportResult.Fail("設定檔路徑不合法。");
        }

        try
        {
            if (!File.Exists(fullPath))
            {
                return SettingsImportResult.Fail("找不到設定檔。");
            }

            var info = new FileInfo(fullPath);
            if (info.Length > MaxFileBytes)
            {
                return SettingsImportResult.Fail(TooLargeMessage());
            }

            var json = await File.ReadAllTextAsync(fullPath, cancellationToken);
            return ReadImport(json, currentSettings);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return SettingsImportResult.Fail("無法讀取設定檔：" + ex.Message);
        }
    }

    public SettingsImportResult ReadImport(string json, AppSettings currentSettings)
    {
        ArgumentNullException.ThrowIfNull(currentSettings);
        if (string.IsNullOrWhiteSpace(json))
        {
            return SettingsImportResult.Fail("設定檔是空的。");
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
        {
            return SettingsImportResult.Fail(TooLargeMessage());
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return SettingsImportResult.Fail("設定檔不是有效的 JSON。");
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return SettingsImportResult.Fail("設定檔格式不正確。");
            }
        }

        SettingsPackage? package;
        try
        {
            package = JsonSerializer.Deserialize<SettingsPackage>(json, ImportOptions);
        }
        catch (JsonException)
        {
            return SettingsImportResult.Fail("設定檔格式不正確。");
        }

        if (package is null)
        {
            return SettingsImportResult.Fail("設定檔格式不正確。");
        }

        if (!string.Equals(package.Format, FormatName, StringComparison.Ordinal))
        {
            return SettingsImportResult.Fail("這不是 ExamFlow 的設定檔（format 不正確）。");
        }

        if (package.Version is null)
        {
            return SettingsImportResult.Fail("設定檔內容不完整：缺少版本資訊。");
        }

        if (package.Version > CurrentVersion)
        {
            return SettingsImportResult.Fail($"設定檔版本較新（版本 {package.Version}），請使用較新的 ExamFlow。");
        }

        if (package.Version != CurrentVersion)
        {
            return SettingsImportResult.Fail($"不支援的設定檔版本（版本 {package.Version}）。");
        }

        var portable = package.Settings;
        if (portable is null
            || portable.Port is null
            || portable.MaxUploadMB is null
            || portable.AutoStartServer is null
            || portable.PreventSleep is null
            || portable.ExamSetup is null)
        {
            return SettingsImportResult.Fail("設定檔內容不完整。");
        }

        var merged = currentSettings.Clone();
        merged.Port = portable.Port.Value;
        merged.MaxUploadMB = portable.MaxUploadMB.Value;
        merged.AutoStartServer = portable.AutoStartServer.Value;
        merged.PreventSleep = portable.PreventSleep.Value;
        merged.ExamSetup = portable.ExamSetup;
        merged.Normalize();

        var errors = SettingsValidator.ValidatePortable(merged);
        return errors.Count > 0
            ? SettingsImportResult.Fail(errors)
            : SettingsImportResult.Ok(merged);
    }

    private static string TooLargeMessage() =>
        $"設定檔太大，上限為 {MaxFileBytes / 1024} KB。";

    private sealed class SettingsPackage
    {
        public string? Format { get; set; }
        public int? Version { get; set; }
        public DateTimeOffset? ExportedAt { get; set; }
        public PortableSettings? Settings { get; set; }
    }

    private sealed class PortableSettings
    {
        public int? Port { get; set; }
        public int? MaxUploadMB { get; set; }
        public bool? AutoStartServer { get; set; }
        public bool? PreventSleep { get; set; }
        public ExamSetup? ExamSetup { get; set; }
    }
}
