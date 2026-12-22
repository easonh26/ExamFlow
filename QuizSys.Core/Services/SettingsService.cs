using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    public SettingsService(string settingsPath)
    {
        if (string.IsNullOrWhiteSpace(settingsPath))
        {
            throw new ArgumentException("Settings path is required.", nameof(settingsPath));
        }

        SettingsPath = settingsPath;
    }

    public string SettingsPath { get; }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return AppSettings.CreateDefault();
            }

            try
            {
                var json = await File.ReadAllTextAsync(SettingsPath, cancellationToken);
                var settings = Parse(json);
                if (settings is null)
                {
                    return AppSettings.CreateDefault();
                }

                settings.Normalize();
                return settings;
            }
            catch
            {
                TryBackupBrokenFile();
                return AppSettings.CreateDefault();
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var tempPath = SettingsPath + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken);
            File.Move(tempPath, SettingsPath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static AppSettings? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var hasExamSetup = document.RootElement
            .EnumerateObject()
            .Any(property => string.Equals(property.Name, nameof(AppSettings.ExamSetup), StringComparison.OrdinalIgnoreCase));

        if (hasExamSetup)
        {
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        }

        var legacy = JsonSerializer.Deserialize<LegacyAppSettings>(json, JsonOptions);
        return legacy is null ? null : MigrateLegacy(legacy);
    }

    private static AppSettings MigrateLegacy(LegacyAppSettings legacy)
    {
        var settings = new AppSettings
        {
            SharedFolder = legacy.SharedFolder ?? string.Empty,
            UploadFolder = legacy.UploadFolder ?? string.Empty,
            Port = legacy.Port ?? 8080,
            MaxUploadMB = legacy.MaxUploadMB ?? 100,
            AutoStartServer = legacy.AutoStartServer ?? false,
            PreventSleep = legacy.PreventSleep ?? true
        };

        var setup = settings.ExamSetup;
        var oldTitle = legacy.HomeTitle?.Trim() ?? string.Empty;
        setup.ZhHant.Title = oldTitle == "考試檔案分發" ? string.Empty : oldTitle;
        setup.ZhHant.Subtitle = legacy.HomeSubtitle?.Trim() ?? string.Empty;
        setup.ZhHant.Notice = legacy.Notice?.Trim() ?? string.Empty;
        setup.Upload.OpenOnStart = legacy.UploadEnabled ?? true;

        var requireName = legacy.RequireStudentName ?? true;
        var nameField = setup.Fields.First(field => field.Key == StudentFieldKeys.Name);
        nameField.Enabled = true;
        nameField.Required = requireName;

        return settings;
    }

    private void TryBackupBrokenFile()
    {
        try
        {
            var backup = Path.Combine(
                Path.GetDirectoryName(SettingsPath) ?? ".",
                "settings.bad.json");
            File.Copy(SettingsPath, backup, overwrite: true);
        }
        catch
        {
            // Ignore: loading defaults is more important than backing up.
        }
    }

    private sealed class LegacyAppSettings
    {
        public string? SharedFolder { get; set; }
        public string? UploadFolder { get; set; }
        public int? Port { get; set; }
        public int? MaxUploadMB { get; set; }
        public string? HomeTitle { get; set; }
        public string? HomeSubtitle { get; set; }
        public string? Notice { get; set; }
        public bool? UploadEnabled { get; set; }
        public bool? RequireStudentName { get; set; }
        public bool? AutoStartServer { get; set; }
        public bool? PreventSleep { get; set; }
    }
}

public sealed class SettingsStore : ISettingsProvider
{
    private readonly SettingsService _service;
    private AppSettings _current;

    public SettingsStore(SettingsService service)
    {
        _service = service;
        _current = AppSettings.CreateDefault();
    }

    public AppSettings Current => _current;

    public string SettingsPath => _service.SettingsPath;

    public event EventHandler<AppSettings>? Changed;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        _current = await _service.LoadAsync(cancellationToken);
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await _service.SaveAsync(settings, cancellationToken);
        _current = settings.Clone();
        Changed?.Invoke(this, _current);
    }

    public void SetInMemory(AppSettings settings)
    {
        _current = settings.Clone();
        Changed?.Invoke(this, _current);
    }
}
