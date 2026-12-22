using System.Text;

namespace QuizSys.Tests.Support;

using QuizSys.Core.Models;
using QuizSys.Core.Services;

public sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "QuizSysTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string CreateFolder(string relative)
    {
        var path = System.IO.Path.Combine(Path, relative);
        Directory.CreateDirectory(path);
        return path;
    }

    public string CreateFile(string relative, string content = "test")
        => CreateFile(relative, Encoding.UTF8.GetBytes(content));

    public string CreateFile(string relative, byte[] content)
    {
        var path = System.IO.Path.Combine(Path, relative);
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(path, content);
        return path;
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch
        {
            // Ignore test cleanup failures.
        }
    }
}

public sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _utcNow;

    public FixedTimeProvider(DateTimeOffset localNow)
    {
        _utcNow = localNow.ToUniversalTime();
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

public sealed class TestServerHost : IAsyncDisposable
{
    private TestServerHost(
        TempDirectory root,
        StaticSettingsProvider settings,
        SharedFolderService sharedFiles,
        UploadService uploads,
        ActivityLogService log,
        WebServerService server,
        HttpClient client)
    {
        Root = root;
        Settings = settings;
        SharedFiles = sharedFiles;
        Uploads = uploads;
        Log = log;
        Server = server;
        Client = client;
    }

    public TempDirectory Root { get; }
    public string SharedFolder => Settings.Current.SharedFolder;
    public string UploadFolder => Settings.Current.UploadFolder;
    public StaticSettingsProvider Settings { get; }
    public SharedFolderService SharedFiles { get; }
    public UploadService Uploads { get; }
    public ActivityLogService Log { get; }
    public WebServerService Server { get; }
    public HttpClient Client { get; }

    public static async Task<TestServerHost> StartAsync(
        Action<AppSettings>? configure = null,
        FixedTimeProvider? timeProvider = null)
    {
        var root = new TempDirectory();
        var shared = root.CreateFolder("shared");
        var uploads = root.CreateFolder("uploads");

        var settings = new AppSettings
        {
            SharedFolder = shared,
            UploadFolder = uploads,
            Port = 0,
            MaxUploadMB = 100
        };

        configure?.Invoke(settings);

        var provider = new StaticSettingsProvider(settings);
        var log = new ActivityLogService(timeProvider);
        var sharedFiles = new SharedFolderService(provider);
        var uploadService = new UploadService(provider, timeProvider);
        var server = new WebServerService(provider, sharedFiles, uploadService, log);
        await server.StartAsync(0);

        var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = new System.Net.CookieContainer(),
            AllowAutoRedirect = false
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri($"http://127.0.0.1:{server.BoundPort}/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        return new TestServerHost(root, provider, sharedFiles, uploadService, log, server, client);
    }

    public async Task<string> GetUploadTokenAsync()
    {
        var html = await Client.GetStringAsync("upload");
        var match = System.Text.RegularExpressions.Regex.Match(
            html,
            "name=\"token\" value=\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            throw new InvalidOperationException("Upload token not found in upload page.");
        }

        return match.Groups[1].Value;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Server.DisposeAsync();
        Root.Dispose();
    }
}
