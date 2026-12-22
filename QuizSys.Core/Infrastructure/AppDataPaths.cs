namespace QuizSys.Core.Infrastructure;

/// <summary>
/// Central definition of the per-user ExamFlow storage locations. The legacy QuizSys folder
/// is intentionally not read or migrated.
/// </summary>
public static class AppDataPaths
{
    public const string AppFolderName = "ExamFlow";
    public const string SettingsFileName = "settings.json";
    public const string LogsFolderName = "logs";

    public static string GetAppDataDirectory(string localApplicationData)
    {
        if (string.IsNullOrWhiteSpace(localApplicationData))
        {
            throw new ArgumentException("Local application data path is required.", nameof(localApplicationData));
        }

        return Path.Combine(Path.GetFullPath(localApplicationData), AppFolderName);
    }

    public static string GetSettingsPath(string localApplicationData) =>
        Path.Combine(GetAppDataDirectory(localApplicationData), SettingsFileName);

    public static string GetLogDirectory(string localApplicationData) =>
        Path.Combine(GetAppDataDirectory(localApplicationData), LogsFolderName);
}
