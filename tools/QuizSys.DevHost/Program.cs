using QuizSys.Core.Models;
using QuizSys.Core.Services;

// Development-only web host for browser verification on macOS/Linux. It is not part of the
// published WPF application. Usage:
//   dotnet run --project tools/QuizSys.DevHost -- --settings <settings.json> [--port <port>]

var settingsPath = string.Empty;
int? portOverride = null;

for (var index = 0; index < args.Length; index++)
{
    switch (args[index])
    {
        case "--settings" when index + 1 < args.Length:
            settingsPath = args[++index];
            break;
        case "--port" when index + 1 < args.Length:
            if (!int.TryParse(args[++index], out var parsedPort))
            {
                Console.Error.WriteLine("Invalid --port.");
                return 2;
            }

            portOverride = parsedPort;
            break;
        default:
            Console.Error.WriteLine($"Unknown argument: {args[index]}");
            return 2;
    }
}

if (string.IsNullOrWhiteSpace(settingsPath))
{
    Console.Error.WriteLine("Usage: --settings <settings.json> [--port <port>]");
    return 2;
}

try
{
    var settingsService = new SettingsService(Path.GetFullPath(settingsPath));
    var settings = await settingsService.LoadAsync();
    var provider = new StaticSettingsProvider(settings);
    var log = new ActivityLogService();
    var sharedFiles = new SharedFolderService(provider);
    var uploads = new UploadService(provider);
    var server = new WebServerService(provider, sharedFiles, uploads, log);

    try
    {
        await server.StartAsync(portOverride);
        Console.WriteLine($"READY http://127.0.0.1:{server.BoundPort}");
        Console.Out.Flush();
        await Task.Delay(Timeout.Infinite);
    }
    finally
    {
        await server.DisposeAsync();
    }
}
catch (WebServerStartException ex)
{
    Console.Error.WriteLine("START FAILED: " + ex.Message);
    return 3;
}
catch (Exception ex)
{
    Console.Error.WriteLine("FAILED: " + ex.Message);
    return 1;
}

return 0;
