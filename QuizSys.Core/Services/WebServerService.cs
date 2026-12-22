using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace QuizSys.Core.Services;

using QuizSys.Core.Infrastructure;
using QuizSys.Core.Models;

public sealed class WebServerStartException : Exception
{
    public WebServerStartException(string message) : base(message)
    {
    }

    public WebServerStartException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed class WebServerService : IAsyncDisposable
{
    private const string LanguageCookieName = "portal_lang";
    private const long MultipartOverheadBytes = 5L * 1024L * 1024L;

    private static readonly Dictionary<string, string> Assets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["site.css"] = "text/css; charset=utf-8",
        ["home.js"] = "text/javascript; charset=utf-8",
        ["upload.js"] = "text/javascript; charset=utf-8",
        ["favicon.svg"] = "image/svg+xml"
    };

    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    private readonly ISettingsProvider _settings;
    private readonly SharedFolderService _sharedFiles;
    private readonly UploadService _uploads;
    private readonly ActivityLogService _log;
    private readonly NetworkAddressService _network;
    private readonly PortalRenderer _renderer = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private WebApplication? _app;
    private ExamSession? _session;

    public WebServerService(
        ISettingsProvider settings,
        SharedFolderService sharedFiles,
        UploadService uploads,
        ActivityLogService log,
        NetworkAddressService? network = null)
    {
        _settings = settings;
        _sharedFiles = sharedFiles;
        _uploads = uploads;
        _log = log;
        _network = network ?? new NetworkAddressService();
    }

    public bool IsRunning => _app is not null;

    public int? BoundPort { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public bool IsUploadConfigured => _session?.Settings.ExamSetup.Upload.OpenOnStart ?? false;

    public bool IsUploadsOpen => _session?.UploadsOpen ?? false;

    public event EventHandler? StateChanged;

    public async Task StartAsync(int? portOverride = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_app is not null)
            {
                throw new InvalidOperationException("服務已在運作中。");
            }

            var snapshot = _settings.Current.Clone();
            snapshot.Normalize();
            var port = portOverride ?? snapshot.Port;
            if (port is < 0 or > 65535)
            {
                throw new WebServerStartException("連接埠不合法，必須介於 1024 到 65535。");
            }

            var errors = SettingsValidator.Validate(snapshot, allowEphemeralPort: port == 0);
            if (errors.Count > 0)
            {
                throw new WebServerStartException(string.Join(Environment.NewLine, errors));
            }

            var maxUploadMb = Math.Clamp(snapshot.MaxUploadMB, 1, 2048);
            var maxFiles = snapshot.ExamSetup.Upload.EffectiveMaxFiles;
            var hardLimit = (maxUploadMb * (long)maxFiles * 1024L * 1024L) + MultipartOverheadBytes;

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                Args = Array.Empty<string>(),
                ContentRootPath = AppContext.BaseDirectory,
                EnvironmentName = Environments.Production
            });

            builder.WebHost.ConfigureKestrel(options =>
            {
                options.AddServerHeader = false;
                options.ListenAnyIP(port);
                options.Limits.MaxRequestBodySize = hardLimit;
            });

            builder.Services.Configure<FormOptions>(options =>
            {
                options.MultipartBodyLengthLimit = hardLimit;
            });

            builder.Logging.ClearProviders();

            var app = builder.Build();
            var session = new ExamSession(snapshot, CreateToken())
            {
                UploadsOpen = snapshot.ExamSetup.Upload.OpenOnStart
            };
            ConfigurePipeline(app, session);

            try
            {
                await app.StartAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                await app.DisposeAsync();
                throw new WebServerStartException(BuildStartError(ex, port), ex);
            }

            var boundPort = ResolveBoundPort(app, port);
            _app = app;
            _session = session;
            BoundPort = boundPort;
            StartedAt = DateTimeOffset.Now;
            _log.Add("服務", $"已啟動，連接埠 {boundPort}");
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_app is null)
            {
                return;
            }

            var app = _app;
            _app = null;
            _session = null;

            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await app.StopAsync(timeout.Token);
            }
            catch
            {
                // Dispose below still releases the listener.
            }

            await app.DisposeAsync();
            BoundPort = null;
            StartedAt = null;
            _log.Add("服務", "已停止");
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Runtime control for the current exam session. Works only when uploads were enabled when
    /// the session started; the saved settings snapshot is never modified.
    /// </summary>
    public void SetUploadsOpen(bool open)
    {
        var session = _session;
        if (session is null || !session.Settings.ExamSetup.Upload.OpenOnStart)
        {
            return;
        }

        if (session.UploadsOpen == open)
        {
            return;
        }

        session.UploadsOpen = open;
        _log.Add("服務", open ? "已恢復上傳" : "已暫停上傳");
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<ServerUrl> GetUrls()
    {
        var port = BoundPort;
        return port is > 0 ? _network.GetUrls(port.Value) : Array.Empty<ServerUrl>();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _gate.Dispose();
    }

    private void ConfigurePipeline(WebApplication app, ExamSession session)
    {
        app.Use(async (context, next) =>
        {
            ApplySecurityHeaders(context.Response);
            await next();
        });

        app.Use(async (context, next) =>
        {
            var stopwatch = Stopwatch.StartNew();
            try
            {
                await next();
            }
            finally
            {
                stopwatch.Stop();
                var path = context.Request.Path.Value ?? "/";
                if (ShouldLogRequest(path))
                {
                    var category = path == "/" ? "瀏覽" : "請求";
                    var message = $"{context.Request.Method} {path} ({context.Response.StatusCode}, {stopwatch.ElapsedMilliseconds} ms)";
                    _log.Add(category, message, context.Response.StatusCode < 400, ClientIp(context));
                }
            }
        });

        app.Use(async (context, next) =>
        {
            try
            {
                await next();
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                _log.Add("上傳", "請求內容超過伺服器大小上限", false, ClientIp(context));
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(
                        context,
                        session,
                        413,
                        ResolveLanguage(context, session, persist: false),
                        "error.tooLargeTitle",
                        "error.tooLargeMessage",
                        "err.tooLargeRequest");
                }
                else
                {
                    context.Abort();
                }
            }
            catch (BadHttpRequestException ex)
            {
                _log.Add("請求", $"{context.Request.Method} {context.Request.Path}: {ex.Message}", false, ClientIp(context));
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(
                        context,
                        session,
                        ex.StatusCode,
                        ResolveLanguage(context, session, persist: false),
                        "error.requestBadTitle",
                        "error.requestBadMessage",
                        "err.badRequest");
                }
                else
                {
                    context.Abort();
                }
            }
            catch (InvalidDataException ex)
            {
                var tooLarge = ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase)
                    || ex.Message.Contains("too large", StringComparison.OrdinalIgnoreCase);
                _log.Add("上傳", ex.Message, false, ClientIp(context));
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(
                        context,
                        session,
                        tooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest,
                        ResolveLanguage(context, session, persist: false),
                        tooLarge ? "error.tooLargeTitle" : "error.requestBadTitle",
                        tooLarge ? "error.tooLargeMessage" : "error.requestBadMessage",
                        tooLarge ? "err.tooLargeRequest" : "err.badRequest");
                }
                else
                {
                    context.Abort();
                }
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                // Client disconnected; no response can be sent.
            }
            catch (Exception ex)
            {
                _log.Add("錯誤", $"{context.Request.Method} {context.Request.Path}: {ex.Message}", false, ClientIp(context));
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(
                        context,
                        session,
                        500,
                        ResolveLanguage(context, session, persist: false),
                        "error.serverTitle",
                        "error.serverMessage",
                        "err.internal");
                }
                else
                {
                    context.Abort();
                }
            }
        });

        app.MapGet("/", (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            context.Response.Headers["Cache-Control"] = "no-store";
            var uploadsOpen = session.Settings.ExamSetup.Upload.OpenOnStart && session.UploadsOpen;
            return Results.Content(
                _renderer.RenderHome(session.Settings, language, uploadsOpen, "/"),
                "text/html; charset=utf-8",
                Encoding.UTF8);
        });

        app.MapGet("/upload", (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            var setup = session.Settings.ExamSetup;
            context.Response.Headers["Cache-Control"] = "no-store";

            if (!setup.Upload.OpenOnStart)
            {
                return Results.Content(
                    _renderer.RenderMessagePage(
                        session.Settings,
                        language,
                        "404",
                        PortalStrings.Get(language, "upload.closedTitle"),
                        PortalStrings.Get(language, "upload.closedBody"),
                        "/upload"),
                    "text/html; charset=utf-8",
                    Encoding.UTF8,
                    StatusCodes.Status404NotFound);
            }

            if (!session.UploadsOpen)
            {
                return Results.Content(
                    _renderer.RenderMessagePage(
                        session.Settings,
                        language,
                        string.Empty,
                        PortalStrings.Get(language, "upload.pausedTitle"),
                        PortalStrings.Get(language, "upload.pausedBody"),
                        "/upload"),
                    "text/html; charset=utf-8",
                    Encoding.UTF8);
            }

            return Results.Content(
                _renderer.RenderUpload(session.Settings, language, session.UploadToken, "/upload"),
                "text/html; charset=utf-8",
                Encoding.UTF8);
        });

        app.MapGet("/assets/theme.css", (HttpContext context) =>
        {
            context.Response.Headers["Cache-Control"] = "no-store";
            return Results.Text(
                _renderer.BuildThemeCss(session.Settings),
                "text/css; charset=utf-8",
                Encoding.UTF8);
        });

        app.MapGet("/assets/i18n.js", (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            context.Response.Headers["Cache-Control"] = "no-store";
            return Results.Text(
                _renderer.BuildClientStringsScript(language),
                "text/javascript; charset=utf-8",
                Encoding.UTF8);
        });

        app.MapGet("/assets/{name}", (HttpContext context, string name) =>
        {
            if (!Assets.TryGetValue(name, out var contentType) || !EmbeddedWebContent.Exists("assets/" + name))
            {
                return Results.NotFound();
            }

            context.Response.Headers["Cache-Control"] = "public, max-age=3600";
            return Results.Text(
                EmbeddedWebContent.GetText("assets/" + name),
                contentType,
                Encoding.UTF8,
                StatusCodes.Status200OK);
        });

        app.MapGet("/favicon.ico", () => Results.NoContent());

        app.MapGet("/health", () => Results.Text("OK", "text/plain; charset=utf-8"));

        app.MapGet("/api/files", (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            var result = _sharedFiles.GetFiles(session.Settings);
            return Results.Json(new FileListResponse
            {
                Files = result.Files,
                ErrorCode = result.ErrorCode,
                Error = result.ErrorCode is null
                    ? null
                    : PortalStrings.DescribeError(language, result.ErrorCode, null),
                TotalBytes = result.TotalBytes,
                Count = result.Files.Count
            });
        });

        app.MapGet("/api/config", (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            var setup = session.Settings.ExamSetup;
            var copy = PortalCopyResolver.Resolve(setup, language, Environment.MachineName);
            var ruleEnabled = setup.FileNameRule.Enabled
                && UploadFileNameRule.Validate(setup.FileNameRule.Template, setup) == FileNameRuleError.None;

            return Results.Json(new PublicConfigResponse
            {
                Language = language,
                Title = copy.Title,
                Subtitle = copy.Subtitle,
                Notice = copy.Notice,
                BrandName = copy.BrandName,
                UploadConfigured = setup.Upload.OpenOnStart,
                UploadOpen = setup.Upload.OpenOnStart && session.UploadsOpen,
                MaxUploadMB = session.Settings.MaxUploadMB,
                AllowMultipleFiles = setup.Upload.AllowMultipleFiles,
                MaxFilesPerSubmission = setup.Upload.EffectiveMaxFiles,
                FileNameRuleEnabled = ruleEnabled,
                FileNameRule = ruleEnabled ? setup.FileNameRule.Template : string.Empty
            });
        });

        app.MapGet("/download/{id}", (HttpContext context, string id) =>
        {
            var language = ResolveLanguage(context, session);
            var resolved = _sharedFiles.Resolve(session.Settings, id);
            if (resolved.ErrorCode is not null)
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                return Results.Content(
                    _renderer.RenderMessagePage(
                        session.Settings,
                        language,
                        "404",
                        PortalStrings.Get(language, "error.downloadFailedTitle"),
                        PortalStrings.DescribeError(language, resolved.ErrorCode, null),
                        "/"),
                    "text/html; charset=utf-8",
                    Encoding.UTF8,
                    StatusCodes.Status404NotFound);
            }

            FileStream stream;
            try
            {
                stream = new FileStream(
                    resolved.FullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    64 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
            }
            catch
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                return Results.Content(
                    _renderer.RenderMessagePage(
                        session.Settings,
                        language,
                        "404",
                        PortalStrings.Get(language, "error.downloadFailedTitle"),
                        PortalStrings.Get(language, "download.readFailed"),
                        "/"),
                    "text/html; charset=utf-8",
                    Encoding.UTF8,
                    StatusCodes.Status404NotFound);
            }

            context.Response.Headers["Cache-Control"] = "no-store";
            _sharedFiles.IncrementDownload(id);
            _log.Add("下載", resolved.Name, true, ClientIp(context));

            if (!ContentTypeProvider.TryGetContentType(resolved.Name, out var contentType))
            {
                contentType = "application/octet-stream";
            }

            return Results.Stream(
                stream,
                contentType,
                resolved.Name,
                enableRangeProcessing: true,
                lastModified: resolved.ModifiedAt);
        });

        app.MapPost("/api/upload", async (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session);
            var setup = session.Settings.ExamSetup;

            if (!setup.Upload.OpenOnStart)
            {
                return ApiError(StatusCodes.Status404NotFound, "err.uploadClosed", language);
            }

            if (!session.UploadsOpen)
            {
                return ApiError(StatusCodes.Status409Conflict, "err.uploadPaused", language);
            }

            if (!context.Request.HasFormContentType)
            {
                return ApiError(StatusCodes.Status400BadRequest, "err.badRequest", language);
            }

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            var token = form["token"].ToString();
            if (string.IsNullOrEmpty(token))
            {
                token = context.Request.Headers["X-Upload-Token"].ToString();
            }

            if (!string.Equals(token, session.UploadToken, StringComparison.Ordinal))
            {
                _log.Add("上傳", "驗證失敗（token 不正確）", false, ClientIp(context));
                return ApiError(StatusCodes.Status403Forbidden, "err.tokenInvalid", language);
            }

            var files = form.Files.GetFiles("files");
            if (files.Count == 0)
            {
                files = form.Files.GetFiles("file");
            }

            var rawFields = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var key in StudentFieldKeys.Ordered)
            {
                rawFields[key] = form.TryGetValue(key, out var values) ? values.ToString() : null;
            }

            var result = await _uploads.SaveSubmissionAsync(
                session.Settings,
                files,
                rawFields,
                context.RequestAborted);

            if (result.Success)
            {
                _log.Add("上傳", $"{BuildLogSummary(form)} → {string.Join(", ", result.SavedFileNames)}", true, ClientIp(context));
                return Results.Json(new
                {
                    ok = true,
                    message = PortalStrings.Get(language, "upload.successTitle"),
                    submissionId = result.SubmissionId,
                    fileName = result.SavedFileName,
                    fileNames = result.SavedFileNames
                });
            }

            var localizedMessage = PortalStrings.DescribeError(language, result.ErrorKey, result.ErrorArgs);
            _log.Add("上傳", result.Message, false, ClientIp(context));
            var status = result.ErrorKind switch
            {
                UploadErrorKind.TooLarge => StatusCodes.Status413PayloadTooLarge,
                UploadErrorKind.Validation => StatusCodes.Status400BadRequest,
                UploadErrorKind.Disabled => StatusCodes.Status404NotFound,
                _ => StatusCodes.Status500InternalServerError
            };

            return Results.Json(
                new { ok = false, code = result.ErrorKey, message = localizedMessage },
                statusCode: status);
        }).DisableAntiforgery();

        app.MapFallback(async (HttpContext context) =>
        {
            var language = ResolveLanguage(context, session, persist: false);
            var path = context.Request.Path.Value ?? string.Empty;
            if (IsKnownPathWithWrongMethod(path, context.Request.Method))
            {
                await WriteErrorAsync(
                    context,
                    session,
                    StatusCodes.Status405MethodNotAllowed,
                    language,
                    "error.methodTitle",
                    "error.methodMessage",
                    "err.methodNotAllowed",
                    AllowedMethodsFor(path));
                return;
            }

            await WriteErrorAsync(
                context,
                session,
                StatusCodes.Status404NotFound,
                language,
                "error.notFoundTitle",
                "error.notFoundMessage",
                "err.notFound");
        });
    }

    private IResult ApiError(int statusCode, string errorKey, string language) =>
        Results.Json(
            new
            {
                ok = false,
                code = errorKey,
                message = PortalStrings.DescribeError(language, errorKey, null)
            },
            statusCode: statusCode);

    private string ResolveLanguage(HttpContext context, ExamSession session, bool persist = true)
    {
        var queryLanguage = context.Request.Query["lang"].ToString();
        if (TryNormalizeLanguage(queryLanguage, out var language))
        {
            if (persist)
            {
                context.Response.Cookies.Append(
                    LanguageCookieName,
                    language,
                    new CookieOptions
                    {
                        Path = "/",
                        HttpOnly = true,
                        IsEssential = true,
                        SameSite = SameSiteMode.Lax,
                        MaxAge = TimeSpan.FromDays(365)
                    });
            }

            return language;
        }

        if (TryNormalizeLanguage(context.Request.Cookies[LanguageCookieName], out var cookieLanguage))
        {
            return cookieLanguage;
        }

        return PortalLanguages.Normalize(session.Settings.ExamSetup.DefaultLanguage);
    }

    private static bool TryNormalizeLanguage(string? value, out string language)
    {
        language = PortalLanguages.ZhHant;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        if (text.Equals("en", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
        {
            language = PortalLanguages.En;
            return true;
        }

        if (text.Equals("zh", StringComparison.OrdinalIgnoreCase)
            || text.Equals("zh-hant", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
        {
            language = PortalLanguages.ZhHant;
            return true;
        }

        return false;
    }

    private async Task WriteErrorAsync(
        HttpContext context,
        ExamSession session,
        int status,
        string language,
        string titleKey,
        string messageKey,
        string code,
        string? allow = null)
    {
        if (context.Response.HasStarted)
        {
            context.Abort();
            return;
        }

        context.Response.Clear();
        ApplySecurityHeaders(context.Response);
        context.Response.StatusCode = status;
        context.Response.Headers["Cache-Control"] = "no-store";
        if (!string.IsNullOrWhiteSpace(allow))
        {
            context.Response.Headers["Allow"] = allow;
        }

        var title = PortalStrings.Get(language, titleKey);
        var message = PortalStrings.Get(language, messageKey);

        if (IsApiRequest(context))
        {
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(new { ok = false, code, message });
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            _renderer.RenderMessagePage(session.Settings, language, status.ToString(), title, message, "/"));
    }

    private static void ApplySecurityHeaders(HttpResponse response)
    {
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        response.Headers["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    }

    private static bool IsApiRequest(HttpContext context) =>
        context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    private static bool IsKnownPathWithWrongMethod(string path, string method)
    {
        var isRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

        if (path.StartsWith("/download/", StringComparison.OrdinalIgnoreCase))
        {
            return !isRead;
        }

        if (path.Equals("/upload", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/files", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/api/config", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/assets/theme.css", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/assets/i18n.js", StringComparison.OrdinalIgnoreCase))
        {
            return !isRead;
        }

        if (path.Equals("/api/upload", StringComparison.OrdinalIgnoreCase))
        {
            return !HttpMethods.IsPost(method);
        }

        return false;
    }

    private static string AllowedMethodsFor(string path)
    {
        if (path.Equals("/api/upload", StringComparison.OrdinalIgnoreCase))
        {
            return "POST";
        }

        return "GET, HEAD";
    }

    private static bool ShouldLogRequest(string path)
    {
        if (path == "/"
            || path.StartsWith("/assets", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/favicon.ico", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/files", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/config", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/download", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/upload", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static string BuildLogSummary(IFormCollection form)
    {
        var values = new List<string>();
        foreach (var key in StudentFieldKeys.Ordered)
        {
            if (form.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value.ToString()))
            {
                values.Add(value.ToString().Trim());
            }
        }

        return values.Count == 0 ? "未填資料" : string.Join(" ", values);
    }

    private static string ClientIp(HttpContext context) =>
        context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";

    private static string CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static int ResolveBoundPort(WebApplication app, int requestedPort)
    {
        if (requestedPort != 0)
        {
            return requestedPort;
        }

        try
        {
            var server = app.Services.GetService<IServer>();
            var addresses = server?.Features.Get<IServerAddressesFeature>()?.Addresses;
            var address = addresses?.FirstOrDefault();
            if (Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Port > 0)
            {
                return uri.Port;
            }

            foreach (var url in app.Urls)
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out var parsed) && parsed.Port > 0)
                {
                    return parsed.Port;
                }
            }
        }
        catch
        {
            // Fall through.
        }

        return requestedPort;
    }

    private static string BuildStartError(Exception ex, int port)
    {
        var message = ex.Message;
        if (message.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
            || message.Contains("Only one usage of each socket address", StringComparison.OrdinalIgnoreCase)
            || ex is IOException && message.Contains("in use", StringComparison.OrdinalIgnoreCase))
        {
            return $"連接埠 {port} 已被其他程式使用，請到「設定」改用其他連接埠（例如 8081）。";
        }

        if (message.Contains("access denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("permission", StringComparison.OrdinalIgnoreCase))
        {
            return "沒有權限啟動服務。請改用 1024 以上的連接埠，或確認防毒軟體沒有阻擋。";
        }

        return $"啟動服務失敗：{message}";
    }

    private sealed class ExamSession
    {
        private volatile bool _uploadsOpen;

        public ExamSession(AppSettings settings, string uploadToken)
        {
            Settings = settings;
            UploadToken = uploadToken;
        }

        public AppSettings Settings { get; }

        public string UploadToken { get; }

        public bool UploadsOpen
        {
            get => _uploadsOpen;
            set => _uploadsOpen = value;
        }
    }
}
