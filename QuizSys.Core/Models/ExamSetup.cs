using System.Text.Json.Serialization;

namespace QuizSys.Core.Models;

public static class PortalLanguages
{
    public const string ZhHant = "zh-Hant";
    public const string En = "en";

    public static readonly string[] Supported = [ZhHant, En];

    public static bool IsSupported(string? language) =>
        string.Equals(language, ZhHant, StringComparison.OrdinalIgnoreCase)
        || string.Equals(language, En, StringComparison.OrdinalIgnoreCase);

    public static string Normalize(string? language) =>
        string.Equals(language, En, StringComparison.OrdinalIgnoreCase) ? En : ZhHant;
}

public static class StudentFieldKeys
{
    public const string Name = "name";
    public const string StudentId = "studentId";
    public const string SeatNo = "seatNo";
    public const string Department = "department";
    public const string ClassName = "className";

    public static readonly string[] Ordered = [Name, StudentId, SeatNo, Department, ClassName];
}

/// <summary>
/// Settings that are frozen when the web service starts. Everything the student sees
/// and every rule applied to an upload comes from the snapshot of this object.
/// </summary>
public sealed class ExamSetup
{
    public string DefaultLanguage { get; set; } = PortalLanguages.ZhHant;

    public ThemeSettings Theme { get; set; } = new();

    public PortalCopy ZhHant { get; set; } = new();

    public PortalCopy En { get; set; } = new();

    public UploadPolicy Upload { get; set; } = new();

    public List<StudentFieldSetting> Fields { get; set; } = CreateDefaultFields();

    public FileNameRuleSettings FileNameRule { get; set; } = new();

    public static List<StudentFieldSetting> CreateDefaultFields() =>
    [
        new() { Key = StudentFieldKeys.Name, Enabled = true, Required = true },
        new() { Key = StudentFieldKeys.StudentId, Enabled = false, Required = false },
        new() { Key = StudentFieldKeys.SeatNo, Enabled = false, Required = false },
        new() { Key = StudentFieldKeys.Department, Enabled = false, Required = false },
        new() { Key = StudentFieldKeys.ClassName, Enabled = false, Required = false }
    ];

    public PortalCopy CopyFor(string language) =>
        PortalLanguages.Normalize(language) == PortalLanguages.En ? En : ZhHant;

    public PortalCopy DefaultCopy =>
        PortalLanguages.Normalize(DefaultLanguage) == PortalLanguages.En ? En : ZhHant;

    public StudentFieldSetting? Field(string key) =>
        Fields.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));

    public bool HasEnabledStudentFields
    {
        get
        {
            return Fields.Any(item => item.Enabled);
        }
    }

    public void Normalize()
    {
        DefaultLanguage = PortalLanguages.Normalize(DefaultLanguage);
        Theme ??= new ThemeSettings();
        Theme.Normalize();
        ZhHant ??= new PortalCopy();
        En ??= new PortalCopy();
        ZhHant.Normalize();
        En.Normalize();
        Upload ??= new UploadPolicy();
        Upload.Normalize();
        FileNameRule ??= new FileNameRuleSettings();
        FileNameRule.Normalize();

        var existing = (Fields ?? []).Where(field => field is not null).ToList();
        var normalized = new List<StudentFieldSetting>(StudentFieldKeys.Ordered.Length);
        foreach (var key in StudentFieldKeys.Ordered)
        {
            var match = existing.FirstOrDefault(item =>
                string.Equals(item.Key?.Trim(), key, StringComparison.OrdinalIgnoreCase));
            var enabled = match?.Enabled ?? (key == StudentFieldKeys.Name);
            var required = match?.Required ?? (key == StudentFieldKeys.Name && match is null);
            normalized.Add(new StudentFieldSetting
            {
                Key = key,
                Enabled = enabled,
                Required = enabled && required
            });
        }

        Fields = normalized;
    }

    public ExamSetup Clone() => new()
    {
        DefaultLanguage = DefaultLanguage,
        Theme = Theme.Clone(),
        ZhHant = ZhHant.Clone(),
        En = En.Clone(),
        Upload = Upload.Clone(),
        Fields = Fields.Select(field => field.Clone()).ToList(),
        FileNameRule = FileNameRule.Clone()
    };
}

public sealed class PortalCopy
{
    public string BrandName { get; set; } = string.Empty;
    public string LogoMark { get; set; } = string.Empty;
    public string Eyebrow { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string NoticeTitle { get; set; } = string.Empty;
    public string Notice { get; set; } = string.Empty;
    public string Footer { get; set; } = string.Empty;

    public void Normalize()
    {
        BrandName ??= string.Empty;
        LogoMark ??= string.Empty;
        Eyebrow ??= string.Empty;
        Title ??= string.Empty;
        Subtitle ??= string.Empty;
        NoticeTitle ??= string.Empty;
        Notice ??= string.Empty;
        Footer ??= string.Empty;
    }

    public PortalCopy Clone() => new()
    {
        BrandName = BrandName,
        LogoMark = LogoMark,
        Eyebrow = Eyebrow,
        Title = Title,
        Subtitle = Subtitle,
        NoticeTitle = NoticeTitle,
        Notice = Notice,
        Footer = Footer
    };
}

public sealed class ThemeSettings
{
    public string Preset { get; set; } = "ocean";

    /// <summary>Optional #RRGGBB override of the preset's primary color.</summary>
    public string PrimaryColor { get; set; } = string.Empty;

    public void Normalize()
    {
        Preset = string.IsNullOrWhiteSpace(Preset) ? "ocean" : Preset.Trim().ToLowerInvariant();
        PrimaryColor ??= string.Empty;
        PrimaryColor = PrimaryColor.Trim();
    }

    public ThemeSettings Clone() => new()
    {
        Preset = Preset,
        PrimaryColor = PrimaryColor
    };
}

public sealed class UploadPolicy
{
    public bool OpenOnStart { get; set; } = true;

    public bool AllowMultipleFiles { get; set; } = false;

    public int MaxFilesPerSubmission { get; set; } = 5;

    public int EffectiveMaxFiles => AllowMultipleFiles ? Math.Clamp(MaxFilesPerSubmission, 2, 10) : 1;

    public void Normalize()
    {
        if (MaxFilesPerSubmission <= 0)
        {
            MaxFilesPerSubmission = 5;
        }
    }

    public UploadPolicy Clone() => new()
    {
        OpenOnStart = OpenOnStart,
        AllowMultipleFiles = AllowMultipleFiles,
        MaxFilesPerSubmission = MaxFilesPerSubmission
    };
}

public sealed class StudentFieldSetting
{
    public string Key { get; set; } = string.Empty;
    public bool Enabled { get; set; }
    public bool Required { get; set; }

    public StudentFieldSetting Clone() => new()
    {
        Key = Key,
        Enabled = Enabled,
        Required = Required
    };
}

public sealed class FileNameRuleSettings
{
    public bool Enabled { get; set; }
    public string Template { get; set; } = string.Empty;

    public void Normalize()
    {
        Template ??= string.Empty;
        Template = Template.Trim();
    }

    public FileNameRuleSettings Clone() => new()
    {
        Enabled = Enabled,
        Template = Template
    };
}

public sealed class SubmissionRecord
{
    public string Id { get; set; } = string.Empty;

    public DateTimeOffset SubmittedAt { get; set; }

    public Dictionary<string, string> Fields { get; set; } = new(StringComparer.Ordinal);

    public List<SubmissionFileRecord> Files { get; set; } = [];

    [JsonIgnore]
    public string StudentSummary => string.Join(
        " ",
        StudentFieldKeys.Ordered
            .Where(key => Fields.ContainsKey(key))
            .Select(key => Fields[key])
            .Where(value => !string.IsNullOrWhiteSpace(value)));
}

public sealed class SubmissionFileRecord
{
    public string OriginalName { get; set; } = string.Empty;
    public string SavedName { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}

public sealed class SubmissionManifest
{
    public int Version { get; set; } = 1;
    public List<SubmissionRecord> Submissions { get; set; } = [];
}

public sealed class UploadItem
{
    public string FileName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public DateTimeOffset ModifiedAt { get; init; }
}
