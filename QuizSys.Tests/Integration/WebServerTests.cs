using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace QuizSys.Tests.Integration;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class WebServerTests
{
    [Fact]
    public async Task Home_Default_RendersNeutralPortalWithSecurityHeaders()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        host.Root.CreateFile("shared/期中考試題.pdf", "exam-pdf-content");
        host.Root.CreateFile("shared/說明/作答格式.docx", "format");

        var response = await host.Client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<html lang=\"zh-Hant\">", html);
        Assert.Contains("考試入口", html);
        Assert.Contains("class=\"upload-cta\"", html);
        Assert.Contains("href=\"/upload?lang=zh-Hant\"", html);
        Assert.Contains("id=\"file-list\"", html);
        Assert.DoesNotContain("內網", html);
        Assert.DoesNotContain("分發", html);
        Assert.DoesNotContain("QuizSys", html);
        Assert.DoesNotContain("ExamFlow", html);
        Assert.DoesNotContain("QUIZ FILE DISTRIBUTION", html);
        Assert.DoesNotContain("{{", html);

        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        Assert.False(response.Headers.Contains("Server"));

        var listResponse = await host.Client.GetAsync("/api/files");
        var data = JsonSerializer.Deserialize<FileListResponse>(
            await listResponse.Content.ReadAsStringAsync(),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.NotNull(data);
        Assert.Null(data!.Error);
        Assert.Equal(2, data.Files.Count);
        var pdf = Assert.Single(data.Files, file => file.Name == "期中考試題.pdf");
        Assert.Equal(string.Empty, pdf.Folder);
        var docx = Assert.Single(data.Files, file => file.Name == "作答格式.docx");
        Assert.Contains("說明", docx.Folder);
    }

    [Fact]
    public async Task Assets_ThemeCssCssAndClientStrings_AreServed()
    {
        await using var host = await Support.TestServerHost.StartAsync();

        var theme = await host.Client.GetAsync("/assets/theme.css");
        var themeCss = await theme.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, theme.StatusCode);
        Assert.Equal("text/css", theme.Content.Headers.ContentType?.MediaType);
        Assert.Contains("--primary: #2563eb;", themeCss);
        Assert.Contains("--surface-rgb: 255, 255, 255;", themeCss);
        Assert.Contains("no-store", theme.Headers.CacheControl?.ToString());

        var i18n = await host.Client.GetStringAsync("/assets/i18n.js?lang=en");
        Assert.Contains("window.__PORTAL_I18N__", i18n);
        Assert.Contains("\"upload.pageTitle\":\"Submit answers\"", i18n);
        Assert.DoesNotContain("內網", i18n);

        var cssResponse = await host.Client.GetAsync("/assets/site.css");
        Assert.Equal(HttpStatusCode.OK, cssResponse.StatusCode);
        Assert.Contains("max-age=3600", cssResponse.Headers.CacheControl?.ToString());
        var css = await cssResponse.Content.ReadAsStringAsync();
        Assert.Contains("display: inline-flex;", css);
        Assert.Contains("align-items: center;", css);
        Assert.Contains(".download-btn", css);
        Assert.Contains("place-items: center;", css);

        var missing = await host.Client.GetAsync("/assets/secret.txt");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("OK", await host.Client.GetStringAsync("/health"));
    }

    [Fact]
    public async Task LanguageSwitch_UsesQueryThenCookie_AndSwitchesCopy()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.ZhHant.BrandName = "校園入口";
            settings.ExamSetup.ZhHant.Title = "中文標題";
            settings.ExamSetup.En.BrandName = "Campus Portal";
            settings.ExamSetup.En.Title = "English Title";
        });

        var englishResponse = await host.Client.GetAsync("/?lang=en");
        var english = await englishResponse.Content.ReadAsStringAsync();
        Assert.Contains("<html lang=\"en\">", english);
        Assert.Contains("Campus Portal", english);
        Assert.Contains("English Title", english);
        Assert.Contains("Submit answers", english);
        Assert.Contains("lang=\"zh-Hant\"", english);
        Assert.Contains("portal_lang=en", englishResponse.Headers.GetValues("Set-Cookie").FirstOrDefault() ?? string.Empty);

        var cookieEnglish = await host.Client.GetStringAsync("/");
        Assert.Contains("English Title", cookieEnglish);
        Assert.Contains("Submit answers", cookieEnglish);

        var chinese = await host.Client.GetStringAsync("/?lang=zh-Hant");
        Assert.Contains("中文標題", chinese);
        Assert.Contains("校園入口", chinese);
        Assert.Contains("上傳答案", chinese);

        var afterSwitch = await host.Client.GetStringAsync("/");
        Assert.Contains("中文標題", afterSwitch);
    }

    [Fact]
    public async Task Home_DefaultLanguageSetting_English()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
            settings.ExamSetup.DefaultLanguage = PortalLanguages.En);

        var html = await host.Client.GetStringAsync("/");

        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("Exam Portal", html);
        Assert.Contains("Submit answers", html);
        Assert.DoesNotContain("內網", html);
        Assert.DoesNotContain("分發", html);
    }

    [Fact]
    public async Task Home_EscapesCustomCopyAndResolvesFooterPlaceholders()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.ZhHant.BrandName = "<script>alert(1)</script>";
            settings.ExamSetup.ZhHant.Title = "A & B <b>標題</b>";
            settings.ExamSetup.ZhHant.Notice = "<img src=x onerror=alert(2)>";
            settings.ExamSetup.ZhHant.Footer = "{brand} / {host}";
        });

        var html = await host.Client.GetStringAsync("/");

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain("<img src=x onerror=alert(2)>", html);
        Assert.DoesNotContain("<b>標題</b>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("&lt;img src=x onerror=alert(2)&gt;", html);
        Assert.Contains("A &amp; B &lt;b&gt;標題&lt;/b&gt;", html);
        Assert.Contains(" / ", html);
    }

    [Fact]
    public async Task ThemeCss_ReflectsPresetAndCustomColor()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.Theme.Preset = "forest";
            settings.ExamSetup.Theme.PrimaryColor = "#123456";
        });

        var css = await host.Client.GetStringAsync("/assets/theme.css");

        Assert.Contains("--primary: #123456;", css);
        Assert.Contains("--bg: #f3f8f3;", css);
        Assert.Contains("--on-primary: #ffffff;", css);
        Assert.DoesNotContain("<", css);
    }

    [Fact]
    public async Task UploadPage_RendersConfiguredFieldsPolicyAndRule()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
            settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = false;
            var className = settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.ClassName);
            className.Enabled = true;
            className.Required = true;
            settings.ExamSetup.Upload.AllowMultipleFiles = true;
            settings.ExamSetup.Upload.MaxFilesPerSubmission = 3;
            settings.ExamSetup.FileNameRule.Enabled = true;
            settings.ExamSetup.FileNameRule.Template = "{className}_{name}";
        });

        var zh = await host.Client.GetStringAsync("/upload");
        Assert.Contains("id=\"field-name\"", zh);
        Assert.Contains("id=\"field-studentId\"", zh);
        Assert.Contains("id=\"field-className\"", zh);
        Assert.DoesNotContain("id=\"field-seatNo\"", zh);
        Assert.DoesNotContain("id=\"field-department\"", zh);
        Assert.Matches(new Regex("id=\"field-name\"[^>]*required"), zh);
        Assert.DoesNotMatch(new Regex("id=\"field-studentId\"[^>]*required"), zh);
        Assert.Matches(new Regex("id=\"field-className\"[^>]*required"), zh);
        Assert.Contains("班級_姓名", zh);
        Assert.Contains("data-allow-multiple=\"true\"", zh);
        Assert.Contains("data-max-files=\"3\"", zh);
        Assert.Matches(new Regex("id=\"file-input\" type=\"file\" hidden accept=\"[^\"]+\" multiple"), zh);
        Assert.DoesNotContain("內網", zh);
        Assert.DoesNotContain("分發", zh);

        var en = await host.Client.GetStringAsync("/upload?lang=en");
        Assert.Contains("Student ID", en);
        Assert.Contains("Class_Name", en);
        Assert.Contains("Up to 3 files", en);
        Assert.Contains("Submit answers", en);
    }

    [Fact]
    public async Task Upload_DefaultSingleMode_HasNoMultipleAndRejectsTwoFiles()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        var uploadPage = await host.Client.GetStringAsync("/upload");
        Assert.Contains("data-allow-multiple=\"false\"", uploadPage);
        Assert.DoesNotMatch(new Regex("id=\"file-input\" type=\"file\" hidden accept=\"[^\"]+\" multiple"), uploadPage);

        var token = await host.GetUploadTokenAsync();
        var response = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("a.pdf", [1]), ("b.pdf", [2])]);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"code\":\"err.tooManyFiles\"", body);
        Assert.Contains("最多只能上傳 1 個檔案", body);
        Assert.Empty(Directory.GetFiles(host.UploadFolder));
    }

    [Fact]
    public async Task Upload_StoresStructuredFieldsFilesAndManifest()
    {
        await using var host = await Support.TestServerHost.StartAsync(
            settings =>
            {
                settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
                settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = true;
            },
            new Support.FixedTimeProvider(new DateTimeOffset(2026, 11, 6, 10, 41, 58, TimeSpan.Zero)));
        var token = await host.GetUploadTokenAsync();
        var bytes = Encoding.UTF8.GetBytes("%PDF-1.4 answer");

        var response = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?>
            {
                ["name"] = "王小明",
                ["studentId"] = "112001"
            },
            [("答案.pdf", bytes)]);
        var json = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(json.GetProperty("ok").GetBoolean());
        Assert.Equal("上傳成功", json.GetProperty("message").GetString());
        var savedName = json.GetProperty("fileNames").EnumerateArray().Single().GetString();
        Assert.Equal("20261106-104158_112001_王小明_答案.pdf", savedName);
        var savedPath = Path.Combine(host.UploadFolder, savedName!);
        Assert.True(File.Exists(savedPath));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(savedPath));

        var manifest = new SubmissionStore(host.UploadFolder).Load();
        var record = Assert.Single(manifest.Submissions);
        Assert.Equal("112001", record.Fields["studentId"]);
        Assert.Equal("王小明", record.Fields["name"]);
        Assert.Equal("答案.pdf", record.Files.Single().OriginalName);
        Assert.Equal(savedName, record.Files.Single().SavedName);

        var list = await host.Client.GetStringAsync("/api/files");
        Assert.DoesNotContain("答案.pdf", list);
        Assert.DoesNotContain(savedName!, list);
    }

    [Fact]
    public async Task Upload_InvalidToken_ReturnsForbiddenWithoutSaving()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        var response = await UploadAsync(
            host.Client,
            token: null,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("答案.pdf", [1, 2, 3])]);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("err.tokenInvalid", await response.Content.ReadAsStringAsync());
        Assert.Empty(Directory.GetFiles(host.UploadFolder));
    }

    [Fact]
    public async Task Upload_FieldAndRuleErrors_AreLocalizedAndNothingIsSaved()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Enabled = true;
            settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.StudentId).Required = true;
            var className = settings.ExamSetup.Fields.First(field => field.Key == StudentFieldKeys.ClassName);
            className.Enabled = true;
            className.Required = true;
            settings.ExamSetup.FileNameRule.Enabled = true;
            settings.ExamSetup.FileNameRule.Template = "{className}_{name}";
        });
        var token = await host.GetUploadTokenAsync();

        var missingField = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明", ["className"] = "資工一" },
            [("答案.pdf", [1])],
            language: "en");
        var missingBody = await ReadJsonAsync(missingField);
        Assert.Equal(HttpStatusCode.BadRequest, missingField.StatusCode);
        Assert.Equal("err.fieldRequired", missingBody.GetProperty("code").GetString());
        Assert.Equal("Please enter Student ID.", missingBody.GetProperty("message").GetString());

        var badName = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明", ["studentId"] = "112001", ["className"] = "資工一" },
            [("answer.pdf", [1])],
            language: "en");
        var badNameBody = await ReadJsonAsync(badName);
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
        Assert.Equal("err.fileNameRuleMismatch", badNameBody.GetProperty("code").GetString());
        var message = badNameBody.GetProperty("message").GetString()!;
        Assert.Contains("Class_Name", message);
        Assert.Contains("answer.pdf", message);
        Assert.Contains("資工一_王小明.pdf", message);
        Assert.Empty(Directory.GetFiles(host.UploadFolder));

        var accepted = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明", ["studentId"] = "112001", ["className"] = "資工一" },
            [("資工一_王小明.pdf", [1])]);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task Upload_MultipleFiles_OneRequestOneSubmission()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.Upload.AllowMultipleFiles = true;
            settings.ExamSetup.Upload.MaxFilesPerSubmission = 2;
        });
        var token = await host.GetUploadTokenAsync();

        var response = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("答案.pdf", [1, 2]), ("補充.docx", [3, 4, 5])]);
        var json = await ReadJsonAsync(response);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, json.GetProperty("fileNames").GetArrayLength());
        var record = Assert.Single(new SubmissionStore(host.UploadFolder).Load().Submissions);
        Assert.Equal(2, record.Files.Count);
        Assert.Equal(2, Directory.GetFiles(host.UploadFolder).Length);

        var tooMany = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("a.pdf", [1]), ("b.pdf", [2]), ("c.pdf", [3])]);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("err.tooManyFiles", await tooMany.Content.ReadAsStringAsync());
        Assert.Equal(2, Directory.GetFiles(host.UploadFolder).Length);
    }

    [Fact]
    public async Task Upload_OversizedFile_Returns413()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings => settings.MaxUploadMB = 1);
        var token = await host.GetUploadTokenAsync();

        var response = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("big.pdf", new byte[2 * 1024 * 1024])]);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("err.fileTooLarge", await response.Content.ReadAsStringAsync());
        Assert.Empty(Directory.GetFiles(host.UploadFolder));
    }

    [Fact]
    public async Task Upload_PausedAndReopened_ThroughRuntimeControl()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        var token = await host.GetUploadTokenAsync();

        host.Server.SetUploadsOpen(false);
        Assert.False(host.Server.IsUploadsOpen);
        var homePaused = await host.Client.GetStringAsync("/");
        Assert.Contains("上傳目前暫停", homePaused);
        Assert.Contains("aria-disabled=\"true\"", homePaused);
        Assert.DoesNotContain("href=\"/upload?lang=zh-Hant\"", homePaused);

        var uploadPausedResponse = await host.Client.GetAsync("/upload?lang=en");
        var uploadPaused = await uploadPausedResponse.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, uploadPausedResponse.StatusCode);
        Assert.Contains("Submissions are paused", uploadPaused);
        Assert.DoesNotContain("id=\"upload-form\"", uploadPaused);

        var apiPaused = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("答案.pdf", [1])],
            language: "en");
        Assert.Equal(HttpStatusCode.Conflict, apiPaused.StatusCode);
        var pausedBody = await ReadJsonAsync(apiPaused);
        Assert.Equal("err.uploadPaused", pausedBody.GetProperty("code").GetString());
        Assert.Contains("paused", pausedBody.GetProperty("message").GetString(), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(host.UploadFolder));

        host.Server.SetUploadsOpen(true);
        var resumed = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("答案.pdf", [1])]);
        Assert.Equal(HttpStatusCode.OK, resumed.StatusCode);
        Assert.Single(Directory.GetFiles(host.UploadFolder));

        var config = await host.Client.GetFromJsonAsync<PublicConfigResponse>("/api/config?lang=en");
        Assert.True(config!.UploadOpen);
    }

    [Fact]
    public async Task Upload_NotConfigured_HidesCtaAndReturns404()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
            settings.ExamSetup.Upload.OpenOnStart = false);
        var token = Guid.NewGuid().ToString("N");

        var home = await host.Client.GetStringAsync("/");
        Assert.DoesNotContain("class=\"upload-cta", home);
        Assert.DoesNotContain("href=\"/upload?lang=", home);

        var page = await host.Client.GetAsync("/upload?lang=en");
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Contains("Submissions are closed", await page.Content.ReadAsStringAsync());

        var api = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("答案.pdf", [1])],
            language: "en");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Contains("err.uploadClosed", await api.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SessionSnapshot_ChangesApplyOnlyAfterRestart()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
            settings.ExamSetup.ZhHant.Title = "第一版");
        var token = await host.GetUploadTokenAsync();
        Assert.Contains("第一版", await host.Client.GetStringAsync("/"));
        Assert.Contains("--primary: #2563eb;", await host.Client.GetStringAsync("/assets/theme.css"));

        host.Settings.Current.ExamSetup.ZhHant.Title = "第二版";
        host.Settings.Current.ExamSetup.Theme.Preset = "forest";
        host.Settings.Current.ExamSetup.Upload.AllowMultipleFiles = true;
        host.Settings.Current.ExamSetup.Upload.MaxFilesPerSubmission = 3;

        var stillOld = await host.Client.GetStringAsync("/");
        Assert.Contains("第一版", stillOld);
        Assert.DoesNotContain("第二版", stillOld);
        Assert.Contains("--primary: #2563eb;", await host.Client.GetStringAsync("/assets/theme.css"));
        Assert.Contains("data-allow-multiple=\"false\"", await host.Client.GetStringAsync("/upload"));
        var oldSingle = await UploadAsync(
            host.Client,
            token,
            new Dictionary<string, string?> { ["name"] = "王小明" },
            [("old.pdf", [1])]);
        Assert.Equal(HttpStatusCode.OK, oldSingle.StatusCode);

        await host.Server.StopAsync();
        await host.Server.StartAsync(0);
        using var restartedClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{host.Server.BoundPort}/") };

        Assert.Contains("第二版", await restartedClient.GetStringAsync("/"));
        Assert.Contains("--bg: #f3f8f3;", await restartedClient.GetStringAsync("/assets/theme.css"));
        Assert.Contains("data-allow-multiple=\"true\"", await restartedClient.GetStringAsync("/upload"));
    }

    [Fact]
    public async Task Download_ReturnsContentRangeAndLocalizedErrors()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        var bytes = Enumerable.Range(0, 256).Select(value => (byte)value).ToArray();
        host.Root.CreateFile("shared/期中考試題.pdf", bytes);

        var files = await host.Client.GetFromJsonAsync<FileListResponse>("/api/files");
        var id = files!.Files.Single().Id;

        var response = await host.Client.GetAsync($"download/{id}");
        var downloaded = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(bytes, downloaded);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(bytes)),
            Convert.ToHexString(SHA256.HashData(downloaded)));
        Assert.Contains("filename*=", response.Content.Headers.ToString());
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());

        var rangeRequest = new HttpRequestMessage(HttpMethod.Get, $"download/{id}");
        rangeRequest.Headers.Range = new RangeHeaderValue(10, 19);
        var rangeResponse = await host.Client.SendAsync(rangeRequest);
        Assert.Equal(HttpStatusCode.PartialContent, rangeResponse.StatusCode);
        Assert.Equal(bytes.Skip(10).Take(10), await rangeResponse.Content.ReadAsByteArrayAsync());

        var missingId = FileIdCodec.Encode("missing.pdf");
        var missing = await host.Client.GetAsync($"download/{missingId}?lang=en");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var missingHtml = await missing.Content.ReadAsStringAsync();
        Assert.Contains("Unable to download", missingHtml);
        Assert.Contains("The file does not exist or has been moved.", missingHtml);
        Assert.True(missing.Headers.Contains("Content-Security-Policy"));

        var invalid = await host.Client.GetAsync("download/not-a-valid-id");
        Assert.Equal(HttpStatusCode.NotFound, invalid.StatusCode);
    }

    [Fact]
    public async Task Download_RejectsTraversalAndAbsolutePaths()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        host.Root.CreateFile("outside.txt", "secret");
        host.Root.CreateFile("shared/ok.pdf", "ok");

        foreach (var malicious in new[] { "../../outside.txt", "/etc/passwd", "C:\\Windows\\win.ini" })
        {
            var id = FileIdCodec.Encode(malicious);
            var response = await host.Client.GetAsync($"download/{id}");
            Assert.True(
                response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound,
                $"Unexpected status {response.StatusCode} for {malicious}");
        }
    }

    [Fact]
    public async Task MissingSharedFolder_ReturnsLocalizedErrorWithoutCrashing()
    {
        await using var host = await Support.TestServerHost.StartAsync();
        host.Root.CreateFile("shared/ok.pdf", "ok");
        // StartAsync captured the snapshot; mutate a fresh server snapshot via a direct service check.
        var settings = host.Settings.Current.Clone();
        settings.SharedFolder = System.IO.Path.Combine(host.Root.Path, "does-not-exist");
        var sharedFiles = new SharedFolderService(new StaticSettingsProvider(settings));

        var result = sharedFiles.GetFiles(settings);
        var zh = PortalStrings.DescribeError(PortalLanguages.ZhHant, result.ErrorCode!, null);
        var en = PortalStrings.DescribeError(PortalLanguages.En, result.ErrorCode!, null);

        Assert.Equal("files.errorSharedFolderMissing", result.ErrorCode);
        Assert.Contains("分享資料夾", zh);
        Assert.Contains("shared folder", en);
    }

    [Fact]
    public async Task NotFoundAndWrongMethods_ReturnLocalizedResponsesWithSecurityHeaders()
    {
        await using var host = await Support.TestServerHost.StartAsync();

        var api = await host.Client.GetAsync("api/does-not-exist?lang=en");
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Equal("application/json", api.Content.Headers.ContentType?.MediaType);
        var apiBody = await ReadJsonAsync(api);
        Assert.Equal("err.notFound", apiBody.GetProperty("code").GetString());
        Assert.Contains("does not exist", apiBody.GetProperty("message").GetString());
        Assert.Equal("nosniff", api.Headers.GetValues("X-Content-Type-Options").Single());

        var page = await host.Client.GetAsync("does-not-exist?lang=en");
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        var pageHtml = await page.Content.ReadAsStringAsync();
        Assert.Contains("Page not found", pageHtml);
        Assert.Contains("The page you are looking for does not exist.", pageHtml);
        Assert.True(page.Headers.Contains("Content-Security-Policy"));
        Assert.DoesNotContain("內網", pageHtml);

        var postDownload = await host.Client.PostAsync("download/anything", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, postDownload.StatusCode);

        var getUpload = await host.Client.GetAsync("api/upload");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, getUpload.StatusCode);

        var invalidMultipart = await host.Client.PostAsync(
            "api/upload",
            new StringContent("not multipart", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidMultipart.StatusCode);
        Assert.Contains("err.badRequest", await invalidMultipart.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Config_ReturnsPublicLocalizedSettings()
    {
        await using var host = await Support.TestServerHost.StartAsync(settings =>
        {
            settings.ExamSetup.ZhHant.Title = "公開標題";
            settings.ExamSetup.En.Notice = "Public notice";
            settings.MaxUploadMB = 55;
            settings.ExamSetup.Upload.AllowMultipleFiles = true;
            settings.ExamSetup.Upload.MaxFilesPerSubmission = 4;
        });

        var config = await host.Client.GetFromJsonAsync<PublicConfigResponse>("api/config?lang=en");

        Assert.NotNull(config);
        Assert.Equal("en", config!.Language);
        Assert.Equal("Exam Portal", config.BrandName);
        Assert.Equal("Public notice", config.Notice);
        Assert.Equal(55, config.MaxUploadMB);
        Assert.True(config.AllowMultipleFiles);
        Assert.Equal(4, config.MaxFilesPerSubmission);
        Assert.True(config.UploadConfigured);
        Assert.True(config.UploadOpen);
    }

    [Fact]
    public async Task Start_InvalidPort_ThrowsFriendlyException()
    {
        using var root = new Support.TempDirectory();
        var settings = CreateServerSettings(root);
        settings.Port = 70000;
        var provider = new StaticSettingsProvider(settings);
        var server = new WebServerService(
            provider,
            new SharedFolderService(provider),
            new UploadService(provider),
            new ActivityLogService());

        var exception = await Assert.ThrowsAsync<WebServerStartException>(() => server.StartAsync());

        Assert.Contains("連接埠", exception.Message);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Start_MissingSharedFolderOrOverlap_IsRejected()
    {
        using var root = new Support.TempDirectory();
        var settings = CreateServerSettings(root);
        var provider = new StaticSettingsProvider(settings);
        settings.SharedFolder = System.IO.Path.Combine(root.Path, "not-exists");
        var server = new WebServerService(
            provider,
            new SharedFolderService(provider),
            new UploadService(provider),
            new ActivityLogService());

        var missing = await Assert.ThrowsAsync<WebServerStartException>(() => server.StartAsync(0));
        Assert.Contains("分享資料夾", missing.Message);

        settings.SharedFolder = root.CreateFolder("shared2");
        settings.UploadFolder = System.IO.Path.Combine(settings.SharedFolder, "uploads");
        Directory.CreateDirectory(settings.UploadFolder);
        var overlap = await Assert.ThrowsAsync<WebServerStartException>(() => server.StartAsync(0));
        Assert.Contains("重疊", overlap.Message);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task PortConflict_ThrowsFriendlyStartException()
    {
        await using var first = await Support.TestServerHost.StartAsync();
        using var root = new Support.TempDirectory();
        var settings = CreateServerSettings(root);
        settings.Port = first.Server.BoundPort!.Value;
        var provider = new StaticSettingsProvider(settings);
        var server = new WebServerService(
            provider,
            new SharedFolderService(provider),
            new UploadService(provider),
            new ActivityLogService());

        var exception = await Assert.ThrowsAsync<WebServerStartException>(() => server.StartAsync());

        Assert.Contains("連接埠", exception.Message);
        await server.DisposeAsync();
    }

    [Fact]
    public async Task Server_CanRestartRepeatedly()
    {
        using var root = new Support.TempDirectory();
        var settings = CreateServerSettings(root);
        var provider = new StaticSettingsProvider(settings);
        var server = new WebServerService(
            provider,
            new SharedFolderService(provider),
            new UploadService(provider),
            new ActivityLogService());

        for (var index = 0; index < 3; index++)
        {
            await server.StartAsync(0);
            Assert.True(server.IsRunning);
            Assert.True(server.BoundPort is > 0);
            await server.StopAsync();
            Assert.False(server.IsRunning);
        }

        Assert.Empty(server.GetUrls());
        await server.DisposeAsync();
    }

    private static AppSettings CreateServerSettings(Support.TempDirectory root)
    {
        var shared = root.CreateFolder("shared");
        var uploads = root.CreateFolder("uploads");
        return new AppSettings
        {
            SharedFolder = shared,
            UploadFolder = uploads,
            Port = 0,
            MaxUploadMB = 100
        };
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string? token,
        IReadOnlyDictionary<string, string?> fields,
        IReadOnlyList<(string FileName, byte[] Bytes)> files,
        string language = "zh-Hant")
    {
        using var content = new MultipartFormDataContent();
        if (token is not null)
        {
            content.Add(new StringContent(token, Encoding.UTF8), "token");
        }

        foreach (var (key, value) in fields)
        {
            if (value is not null)
            {
                content.Add(new StringContent(value, Encoding.UTF8), key);
            }
        }

        foreach (var (fileName, bytes) in files)
        {
            var file = new ByteArrayContent(bytes);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            content.Add(file, "files", fileName);
        }

        return await client.PostAsync($"api/upload?lang={language}", content);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
