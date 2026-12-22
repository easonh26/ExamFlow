namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SettingsServiceTests
{
    [Fact]
    public async Task SaveAndLoad_RoundTripsAllValues()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsService(System.IO.Path.Combine(temp.Path, "settings.json"));
        var settings = new AppSettings
        {
            SharedFolder = temp.CreateFolder("shared"),
            UploadFolder = temp.CreateFolder("uploads"),
            Port = 8099,
            MaxUploadMB = 42,
            AutoStartServer = true,
            PreventSleep = false
        };
        settings.ExamSetup.DefaultLanguage = PortalLanguages.En;
        settings.ExamSetup.Theme = new ThemeSettings { Preset = "forest", PrimaryColor = "#123456" };
        settings.ExamSetup.En = new PortalCopy
        {
            BrandName = "My Exam",
            LogoMark = "M",
            Eyebrow = "SEMESTER",
            Title = "Midterm",
            Subtitle = "Pick a file",
            NoticeTitle = "Info",
            Notice = "Bring your ID",
            Footer = "{brand} · {host}"
        };
        settings.ExamSetup.Upload = new UploadPolicy
        {
            OpenOnStart = false,
            AllowMultipleFiles = true,
            MaxFilesPerSubmission = 7
        };
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = true;
        settings.ExamSetup.FileNameRule = new FileNameRuleSettings
        {
            Enabled = true,
            Template = "{className}_{name}"
        };

        await service.SaveAsync(settings);
        var loaded = await service.LoadAsync();

        Assert.Equal(settings.SharedFolder, loaded.SharedFolder);
        Assert.Equal(settings.UploadFolder, loaded.UploadFolder);
        Assert.Equal(8099, loaded.Port);
        Assert.Equal(42, loaded.MaxUploadMB);
        Assert.True(loaded.AutoStartServer);
        Assert.False(loaded.PreventSleep);
        Assert.Equal(PortalLanguages.En, loaded.ExamSetup.DefaultLanguage);
        Assert.Equal("forest", loaded.ExamSetup.Theme.Preset);
        Assert.Equal("#123456", loaded.ExamSetup.Theme.PrimaryColor);
        Assert.Equal("My Exam", loaded.ExamSetup.En.BrandName);
        Assert.Equal("{brand} · {host}", loaded.ExamSetup.En.Footer);
        Assert.False(loaded.ExamSetup.Upload.OpenOnStart);
        Assert.True(loaded.ExamSetup.Upload.AllowMultipleFiles);
        Assert.Equal(7, loaded.ExamSetup.Upload.MaxFilesPerSubmission);
        Assert.True(loaded.ExamSetup.Field(StudentFieldKeys.StudentId)!.Enabled);
        Assert.True(loaded.ExamSetup.FileNameRule.Enabled);
        Assert.Equal("{className}_{name}", loaded.ExamSetup.FileNameRule.Template);
    }

    [Fact]
    public async Task Load_MissingFile_ReturnsNeutralDefaults()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsService(System.IO.Path.Combine(temp.Path, "missing.json"));

        var loaded = await service.LoadAsync();
        var copy = PortalCopyResolver.Resolve(loaded.ExamSetup, PortalLanguages.ZhHant, "host");

        Assert.Equal(8080, loaded.Port);
        Assert.Equal("考試入口", copy.Title);
        Assert.DoesNotContain("內網", copy.Footer);
        Assert.True(loaded.ExamSetup.Field(StudentFieldKeys.Name)!.Enabled);
        Assert.True(loaded.ExamSetup.Field(StudentFieldKeys.Name)!.Required);
        Assert.False(loaded.ExamSetup.Upload.AllowMultipleFiles);
        Assert.False(loaded.ExamSetup.FileNameRule.Enabled);
    }

    [Fact]
    public async Task Load_LegacySettings_MigratesCopyFieldsAndStudentPolicy()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "SharedFolder": "/tmp/shared",
              "UploadFolder": "/tmp/uploads",
              "Port": 8091,
              "MaxUploadMB": 55,
              "HomeTitle": "舊版自訂標題",
              "HomeSubtitle": "舊版副標題",
              "Notice": "舊版公告",
              "UploadEnabled": false,
              "RequireStudentName": false,
              "AutoStartServer": true,
              "PreventSleep": false
            }
            """);
        var service = new SettingsService(path);

        var loaded = await service.LoadAsync();

        Assert.Equal(8091, loaded.Port);
        Assert.Equal(55, loaded.MaxUploadMB);
        Assert.True(loaded.AutoStartServer);
        Assert.False(loaded.PreventSleep);
        Assert.Equal("舊版自訂標題", loaded.ExamSetup.ZhHant.Title);
        Assert.Equal("舊版副標題", loaded.ExamSetup.ZhHant.Subtitle);
        Assert.Equal("舊版公告", loaded.ExamSetup.ZhHant.Notice);
        Assert.False(loaded.ExamSetup.Upload.OpenOnStart);
        Assert.False(loaded.ExamSetup.Field(StudentFieldKeys.Name)!.Required);
        Assert.True(loaded.ExamSetup.Field(StudentFieldKeys.Name)!.Enabled);
        Assert.Equal(5, loaded.ExamSetup.Fields.Count);
    }

    [Fact]
    public async Task Load_LegacyDefaultTitle_DoesNotKeepOldDistributionWording()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "SharedFolder": "/tmp/shared",
              "UploadFolder": "/tmp/uploads",
              "Port": 8080,
              "HomeTitle": "考試檔案分發",
              "HomeSubtitle": "請選擇需要下載的檔案"
            }
            """);
        var service = new SettingsService(path);

        var loaded = await service.LoadAsync();
        var copy = PortalCopyResolver.Resolve(loaded.ExamSetup, PortalLanguages.ZhHant, "host");

        Assert.Equal("考試入口", copy.Title);
        Assert.DoesNotContain("分發", copy.Title);
        Assert.Equal("請選擇需要下載的檔案", copy.Subtitle);
        Assert.True(loaded.ExamSetup.Upload.OpenOnStart);
    }

    [Fact]
    public async Task Load_NullStringFields_UsesSafeDefaults()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "settings.json");
        await File.WriteAllTextAsync(path, """
            {
              "sharedFolder": null,
              "uploadFolder": null,
              "port": 8080,
              "maxUploadMB": 100,
              "examSetup": {
                "defaultLanguage": null,
                "zhHant": { "title": null, "subtitle": null, "notice": null },
                "en": null,
                "fields": null,
                "fileNameRule": null
              }
            }
            """);
        var service = new SettingsService(path);

        var loaded = await service.LoadAsync();

        Assert.Equal(string.Empty, loaded.SharedFolder);
        Assert.Equal(string.Empty, loaded.UploadFolder);
        Assert.Equal(PortalLanguages.ZhHant, loaded.ExamSetup.DefaultLanguage);
        Assert.Equal(string.Empty, loaded.ExamSetup.ZhHant.Title);
        Assert.Equal(5, loaded.ExamSetup.Fields.Count);
        Assert.NotNull(loaded.ExamSetup.En);
        Assert.NotNull(loaded.ExamSetup.FileNameRule);
    }

    [Fact]
    public async Task Load_CorruptFile_BacksUpAndReturnsDefaults()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "settings.json");
        await File.WriteAllTextAsync(path, "{ not valid json");
        var service = new SettingsService(path);

        var loaded = await service.LoadAsync();

        Assert.Equal(8080, loaded.Port);
        Assert.True(File.Exists(System.IO.Path.Combine(temp.Path, "settings.bad.json")));
    }

    [Fact]
    public async Task SettingsStore_LoadReadsPersistedValues()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "settings.json");
        var service = new SettingsService(path);
        var saved = AppSettings.CreateDefault();
        saved.Port = 8095;
        saved.ExamSetup.ZhHant.Title = "載入測試";
        await service.SaveAsync(saved);
        var store = new SettingsStore(service);

        await store.LoadAsync();

        Assert.Equal(8095, store.Current.Port);
        Assert.Equal("載入測試", store.Current.ExamSetup.ZhHant.Title);
    }

    [Fact]
    public async Task SettingsStore_SaveUpdatesCurrentAndRaisesChanged()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsService(System.IO.Path.Combine(temp.Path, "settings.json"));
        var store = new SettingsStore(service);
        var changed = 0;
        store.Changed += (_, _) => changed++;
        var settings = AppSettings.CreateDefault();
        settings.Port = 8090;

        await store.SaveAsync(settings);

        Assert.Equal(8090, store.Current.Port);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void SettingsStore_ExposesSettingsPath()
    {
        using var temp = new Support.TempDirectory();
        var path = System.IO.Path.Combine(temp.Path, "ExamFlow", "settings.json");
        var store = new SettingsStore(new SettingsService(path));

        Assert.Equal(path, store.SettingsPath);
    }

    [Fact]
    public void CreateDefault_UsesExamFlowDocumentsFolderForNewInstalls()
    {
        var settings = AppSettings.CreateDefault();

        Assert.EndsWith(Path.Combine("ExamFlow", "Uploads"), settings.UploadFolder);
    }

    [Fact]
    public void Clone_IsDeepForNestedExamSetup()
    {
        var settings = AppSettings.CreateDefault();
        settings.ExamSetup.ZhHant.Title = "Original";
        settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.Name).Enabled = true;

        var clone = settings.Clone();
        clone.ExamSetup.ZhHant.Title = "Changed";
        clone.ExamSetup.Fields[0].Enabled = false;
        clone.ExamSetup.Upload.AllowMultipleFiles = true;

        Assert.Equal("Original", settings.ExamSetup.ZhHant.Title);
        Assert.True(settings.ExamSetup.Fields[0].Enabled);
        Assert.False(settings.ExamSetup.Upload.AllowMultipleFiles);
    }
}
