using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuizSys.Tests.Unit;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class SettingsTransferServiceTests
{
    private static readonly DateTimeOffset ExportedAt =
        new(2026, 12, 22, 10, 30, 0, TimeSpan.FromHours(8));

    [Fact]
    public void ExportToJson_WritesVersionedPortablePackageWithoutFolderPaths()
    {
        using var temp = new Support.TempDirectory();
        var settings = CreateSourceSettings(temp);
        var service = new SettingsTransferService();

        var json = service.ExportToJson(settings, ExportedAt);

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("ExamFlow.Settings", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal(ExportedAt.ToUniversalTime(), root.GetProperty("exportedAt").GetDateTimeOffset());

        var portable = root.GetProperty("settings");
        Assert.Equal(8123, portable.GetProperty("port").GetInt32());
        Assert.Equal(77, portable.GetProperty("maxUploadMB").GetInt32());
        Assert.True(portable.GetProperty("autoStartServer").GetBoolean());
        Assert.False(portable.GetProperty("preventSleep").GetBoolean());
        Assert.True(portable.TryGetProperty("examSetup", out _));

        Assert.DoesNotContain("sharedFolder", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uploadFolder", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(settings.SharedFolder, json, StringComparison.Ordinal);
        Assert.DoesNotContain(settings.UploadFolder, json, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadImport_AppliesPortableSettingsAndKeepsCurrentFolderPaths()
    {
        using var temp = new Support.TempDirectory();
        var source = CreateSourceSettings(temp);
        var service = new SettingsTransferService();
        var json = service.ExportToJson(source, ExportedAt);
        var current = AppSettings.CreateDefault();
        current.SharedFolder = System.IO.Path.Combine(temp.Path, "current-shared");
        current.UploadFolder = System.IO.Path.Combine(temp.Path, "current-uploads");
        current.Port = 8080;
        current.MaxUploadMB = 100;
        current.AutoStartServer = false;
        current.PreventSleep = true;

        var result = service.ReadImport(json, current);

        Assert.True(result.Success, result.ErrorText);
        var imported = result.Settings!;
        Assert.Equal(current.SharedFolder, imported.SharedFolder);
        Assert.Equal(current.UploadFolder, imported.UploadFolder);
        Assert.Equal(8123, imported.Port);
        Assert.Equal(77, imported.MaxUploadMB);
        Assert.True(imported.AutoStartServer);
        Assert.False(imported.PreventSleep);
        Assert.Equal(PortalLanguages.En, imported.ExamSetup.DefaultLanguage);
        Assert.Equal("forest", imported.ExamSetup.Theme.Preset);
        Assert.Equal("#123456", imported.ExamSetup.Theme.PrimaryColor);
        Assert.Equal("匯出品牌", imported.ExamSetup.ZhHant.BrandName);
        Assert.Equal("Export Brand", imported.ExamSetup.En.BrandName);
        Assert.Equal("匯出主標題", imported.ExamSetup.ZhHant.Title);
        Assert.Equal("Export Title", imported.ExamSetup.En.Title);
        Assert.False(imported.ExamSetup.Upload.OpenOnStart);
        Assert.True(imported.ExamSetup.Upload.AllowMultipleFiles);
        Assert.Equal(7, imported.ExamSetup.Upload.MaxFilesPerSubmission);
        Assert.True(imported.ExamSetup.Field(StudentFieldKeys.StudentId)!.Enabled);
        Assert.True(imported.ExamSetup.Field(StudentFieldKeys.ClassName)!.Required);
        Assert.False(imported.ExamSetup.Field(StudentFieldKeys.SeatNo)!.Enabled);
        Assert.True(imported.ExamSetup.FileNameRule.Enabled);
        Assert.Equal("{className}_{name}_*", imported.ExamSetup.FileNameRule.Template);
    }

    [Fact]
    public void ExportImportRoundTrip_ProducesEquivalentPortableJson()
    {
        using var temp = new Support.TempDirectory();
        var source = CreateSourceSettings(temp);
        var service = new SettingsTransferService();
        var json = service.ExportToJson(source, ExportedAt);
        var current = AppSettings.CreateDefault();
        current.SharedFolder = "different-shared";
        current.UploadFolder = "different-uploads";

        var imported = service.ReadImport(json, current);

        Assert.True(imported.Success, imported.ErrorText);
        var reExported = service.ExportToJson(imported.Settings!, ExportedAt);
        Assert.Equal(json, reExported);
    }

    [Fact]
    public async Task FileExportAndImport_RoundTripAndRejectMissingFile()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsTransferService(new Support.FixedTimeProvider(ExportedAt));
        var exportPath = System.IO.Path.Combine(temp.Path, "exports", "my-settings.json");
        var source = CreateSourceSettings(temp);

        await service.ExportToFileAsync(exportPath, source);
        Assert.True(File.Exists(exportPath));
        Assert.Empty(Directory.GetFiles(System.IO.Path.GetDirectoryName(exportPath)!, "*.tmp"));

        var current = AppSettings.CreateDefault();
        current.SharedFolder = "keep-shared";
        current.UploadFolder = "keep-uploads";
        var imported = await service.ImportFromFileAsync(exportPath, current);
        Assert.True(imported.Success, imported.ErrorText);
        Assert.Equal("keep-shared", imported.Settings!.SharedFolder);
        Assert.Equal("keep-uploads", imported.Settings.UploadFolder);
        Assert.Equal(8123, imported.Settings.Port);

        var exportedJson = await File.ReadAllTextAsync(exportPath);
        using var document = JsonDocument.Parse(exportedJson);
        Assert.Equal(ExportedAt.ToUniversalTime(), document.RootElement.GetProperty("exportedAt").GetDateTimeOffset());

        var missing = await service.ImportFromFileAsync(System.IO.Path.Combine(temp.Path, "missing.json"), current);
        Assert.False(missing.Success);
        Assert.Contains("找不到", missing.ErrorText);
    }

    [Fact]
    public void ReadImport_RejectsMalformedOrIncompatibleFiles()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsTransferService();
        var current = CreateCurrentSettings(temp);
        var valid = service.ExportToJson(CreateSourceSettings(temp), ExportedAt);

        AssertFailure(service, current, "", "空的");
        AssertFailure(service, current, "{ not json", "有效的 JSON");
        AssertFailure(service, current, "[]", "格式不正確");

        var mutated = Mutate(valid, root => root["format"] = "Other.Settings");
        AssertFailure(service, current, mutated, "format 不正確");

        mutated = Mutate(valid, root => root.Remove("format"));
        AssertFailure(service, current, mutated, "format 不正確");

        mutated = Mutate(valid, root => root["version"] = 2);
        AssertFailure(service, current, mutated, "版本較新");

        mutated = Mutate(valid, root => root["version"] = 0);
        AssertFailure(service, current, mutated, "不支援");

        mutated = Mutate(valid, root => root.Remove("version"));
        AssertFailure(service, current, mutated, "缺少版本");

        mutated = Mutate(valid, root => root.Remove("settings"));
        AssertFailure(service, current, mutated, "不完整");

        mutated = Mutate(valid, root => root["settings"]!.AsObject().Remove("port"));
        AssertFailure(service, current, mutated, "不完整");

        mutated = Mutate(valid, root => root["settings"]!.AsObject().Remove("examSetup"));
        AssertFailure(service, current, mutated, "不完整");

        var tooLarge = "{" + new string(' ', SettingsTransferService.MaxFileBytes) + "}";
        AssertFailure(service, current, tooLarge, "太大");
    }

    [Fact]
    public void ReadImport_RejectsInvalidPortableSettings()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsTransferService();
        var current = CreateCurrentSettings(temp);
        var valid = service.ExportToJson(CreateSourceSettings(temp), ExportedAt);

        AssertFailure(service, current, Mutate(valid, root => root["settings"]!["port"] = 80), "連接埠");
        AssertFailure(service, current, Mutate(valid, root => root["settings"]!["maxUploadMB"] = 0), "大小上限");

        var badTheme = Mutate(valid, root =>
            root["settings"]!["examSetup"]!["theme"]!["preset"] = "missing");
        AssertFailure(service, current, badTheme, "主題預設");

        var badRule = Mutate(valid, root =>
        {
            var setup = root["settings"]!["examSetup"]!.AsObject();
            setup["fileNameRule"]!["enabled"] = true;
            setup["fileNameRule"]!["template"] = "{department}_{name}";
        });
        AssertFailure(service, current, badRule, "尚未啟用");

        var badLimit = Mutate(valid, root =>
        {
            var upload = root["settings"]!["examSetup"]!["upload"]!;
            upload["allowMultipleFiles"] = true;
            upload["maxFilesPerSubmission"] = 11;
        });
        AssertFailure(service, current, badLimit, "2 到 10");
    }

    [Fact]
    public void ReadImport_AllowsMissingFoldersBecauseFoldersAreNotPartOfPackage()
    {
        using var temp = new Support.TempDirectory();
        var service = new SettingsTransferService();
        var json = service.ExportToJson(CreateSourceSettings(temp), ExportedAt);
        var current = AppSettings.CreateDefault();
        current.SharedFolder = System.IO.Path.Combine(temp.Path, "does-not-exist");
        current.UploadFolder = System.IO.Path.Combine(temp.Path, "missing-uploads");

        var result = service.ReadImport(json, current);

        Assert.True(result.Success, result.ErrorText);
        Assert.Equal(current.SharedFolder, result.Settings!.SharedFolder);
        Assert.Equal(current.UploadFolder, result.Settings.UploadFolder);
    }

    private static void AssertFailure(
        SettingsTransferService service,
        AppSettings current,
        string json,
        string expectedErrorPart)
    {
        var result = service.ReadImport(json, current);

        Assert.False(result.Success);
        Assert.Null(result.Settings);
        Assert.Contains(expectedErrorPart, result.ErrorText);
    }

    private static string Mutate(string json, Action<JsonObject> mutate)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        mutate(root);
        return root.ToJsonString();
    }

    private static AppSettings CreateSourceSettings(Support.TempDirectory temp)
    {
        var settings = new AppSettings
        {
            SharedFolder = System.IO.Path.Combine(temp.Path, "SOURCE_SHARED_SENTINEL"),
            UploadFolder = System.IO.Path.Combine(temp.Path, "SOURCE_UPLOADS_SENTINEL"),
            Port = 8123,
            MaxUploadMB = 77,
            AutoStartServer = true,
            PreventSleep = false
        };
        var setup = settings.ExamSetup;
        setup.DefaultLanguage = PortalLanguages.En;
        setup.Theme = new ThemeSettings { Preset = "forest", PrimaryColor = "#123456" };
        setup.ZhHant.BrandName = "匯出品牌";
        setup.ZhHant.Title = "匯出主標題";
        setup.En.BrandName = "Export Brand";
        setup.En.Title = "Export Title";
        setup.Upload = new UploadPolicy
        {
            OpenOnStart = false,
            AllowMultipleFiles = true,
            MaxFilesPerSubmission = 7
        };
        setup.Field(StudentFieldKeys.StudentId)!.Enabled = true;
        setup.Field(StudentFieldKeys.StudentId)!.Required = true;
        setup.Field(StudentFieldKeys.ClassName)!.Enabled = true;
        setup.Field(StudentFieldKeys.ClassName)!.Required = true;
        setup.FileNameRule = new FileNameRuleSettings
        {
            Enabled = true,
            Template = "{className}_{name}_*"
        };
        return settings;
    }

    private static AppSettings CreateCurrentSettings(Support.TempDirectory temp)
    {
        var current = AppSettings.CreateDefault();
        current.SharedFolder = System.IO.Path.Combine(temp.Path, "current-shared");
        current.UploadFolder = System.IO.Path.Combine(temp.Path, "current-uploads");
        return current;
    }
}
