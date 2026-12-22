namespace QuizSys.Tests.Unit;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SettingsValidatorTests
{
    [Fact]
    public void Validate_AcceptsValidSettings()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.ExamSetup.ZhHant.Title = "自訂標題";
        settings.ExamSetup.Theme.Preset = "forest";
        settings.ExamSetup.Theme.PrimaryColor = "#0f766e";

        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Fact]
    public void Validate_RejectsInvalidPortAndSize()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.Port = 80;
        settings.MaxUploadMB = 0;

        var errors = SettingsValidator.Validate(settings);

        Assert.Contains(errors, error => error.Contains("連接埠"));
        Assert.Contains(errors, error => error.Contains("大小上限"));
    }

    [Fact]
    public void Validate_RejectsMissingUploadFolderAndOverlap()
    {
        using var temp = new Support.TempDirectory();
        var shared = temp.CreateFolder("shared");
        var settings = CreateValid(temp);
        settings.UploadFolder = "";

        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("上傳資料夾"));

        settings.UploadFolder = System.IO.Path.Combine(shared, "uploads");
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("重疊"));

        settings.SharedFolder = System.IO.Path.Combine(temp.Path, "not-exists");
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("不存在"));
    }

    [Fact]
    public void Validate_RejectsOverlongCopyAndInvalidTheme()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.ExamSetup.ZhHant.Title = new string('a', 101);
        settings.ExamSetup.En.Notice = new string('c', 2001);
        settings.ExamSetup.Theme.Preset = "missing";
        settings.ExamSetup.Theme.PrimaryColor = "blue";

        var errors = SettingsValidator.Validate(settings);

        Assert.Contains(errors, error => error.Contains("主標題"));
        Assert.Contains(errors, error => error.Contains("公告內容"));
        Assert.Contains(errors, error => error.Contains("主題預設"));
        settings.ExamSetup.Theme.Preset = "ocean";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("主色格式"));
    }

    [Fact]
    public void Validate_RejectsRequiredFieldThatIsDisabled()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        var name = settings.ExamSetup.Field(StudentFieldKeys.Name)!;
        name.Enabled = false;
        name.Required = true;

        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("必填"));
    }

    [Fact]
    public void Validate_RejectsInvalidMultipleFileLimit()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.ExamSetup.Upload.AllowMultipleFiles = true;
        settings.ExamSetup.Upload.MaxFilesPerSubmission = 11;

        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("2 到 10"));
    }

    [Fact]
    public void Validate_FileNameRule_RejectsBadTemplates()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.ExamSetup.FileNameRule.Enabled = true;

        settings.ExamSetup.FileNameRule.Template = "";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("命名格式"));

        settings.ExamSetup.FileNameRule.Template = "{unknown}_{name}";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("無效的欄位"));

        settings.ExamSetup.FileNameRule.Template = "{className}_{name}";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("班級") && error.Contains("尚未啟用"));

        var className = settings.ExamSetup.Field(StudentFieldKeys.ClassName)!;
        className.Enabled = true;
        className.Required = false;
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("班級") && error.Contains("必須設為必填"));

        className.Required = true;
        settings.ExamSetup.FileNameRule.Template = "{name}*a*b*c";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("最多可使用"));

        settings.ExamSetup.FileNameRule.Template = "{name}**";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("連續"));

        settings.ExamSetup.FileNameRule.Template = "{name}/x";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("不允許的字元"));

        settings.ExamSetup.FileNameRule.Template = "常數*";
        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("至少要加入一個"));

        settings.ExamSetup.FileNameRule.Template = "{className}_{name}_*";
        Assert.Empty(SettingsValidator.Validate(settings));
    }

    [Fact]
    public void Warnings_WhenNoStudentFieldsEnabled()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        foreach (var field in settings.ExamSetup.Fields)
        {
            field.Enabled = false;
            field.Required = false;
        }

        Assert.Empty(SettingsValidator.Validate(settings));
        Assert.Contains(SettingsValidator.GetWarnings(settings), warning => warning.Contains("批改分發"));
    }

    [Fact]
    public void ValidateExamSetup_AllowsFreshInstallWithoutFoldersButChecksExamRules()
    {
        var settings = AppSettings.CreateDefault();
        settings.ExamSetup.Upload.AllowMultipleFiles = true;
        settings.ExamSetup.Upload.MaxFilesPerSubmission = 7;

        Assert.Empty(SettingsValidator.ValidateExamSetup(settings));
        Assert.NotEmpty(SettingsValidator.Validate(settings));

        settings.ExamSetup.Theme.Preset = "missing";
        Assert.Contains(SettingsValidator.ValidateExamSetup(settings), error => error.Contains("主題預設"));
    }

    [Fact]
    public void ValidatePortable_IgnoresFoldersButChecksPortableRules()
    {
        using var temp = new Support.TempDirectory();
        var settings = new AppSettings
        {
            SharedFolder = System.IO.Path.Combine(temp.Path, "missing-shared"),
            UploadFolder = string.Empty,
            Port = 8090,
            MaxUploadMB = 100
        };

        Assert.Empty(SettingsValidator.ValidatePortable(settings));
        Assert.NotEmpty(SettingsValidator.Validate(settings));

        settings.Port = 80;
        Assert.Contains(SettingsValidator.ValidatePortable(settings), error => error.Contains("連接埠"));

        settings.Port = 8090;
        settings.ExamSetup.Theme.Preset = "missing";
        Assert.Contains(SettingsValidator.ValidatePortable(settings), error => error.Contains("主題預設"));
    }

    [Fact]
    public void Validate_AllowEphemeralPort_ForTests()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateValid(temp);
        settings.Port = 0;

        Assert.Contains(SettingsValidator.Validate(settings), error => error.Contains("連接埠"));
        Assert.Empty(SettingsValidator.Validate(settings, allowEphemeralPort: true));
    }

    private static AppSettings CreateValid(Support.TempDirectory temp) => new()
    {
        SharedFolder = temp.CreateFolder("shared"),
        UploadFolder = temp.CreateFolder("uploads"),
        Port = 8080,
        MaxUploadMB = 100
    };
}
