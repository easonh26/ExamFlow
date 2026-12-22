using System.Reflection;

namespace QuizSys.Core.Infrastructure;

public static class EmbeddedWebContent
{
    private static readonly Assembly Assembly = typeof(EmbeddedWebContent).Assembly;

    public static string GetText(string relativePath)
    {
        var resourceName = "QuizSys.Core.Web." + relativePath
            .Replace('/', '.')
            .Replace('\\', '.');

        using var stream = Assembly.GetManifestResourceStream(resourceName)
            ?? throw new FileNotFoundException($"Embedded web resource not found: {resourceName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static bool Exists(string relativePath)
    {
        var resourceName = "QuizSys.Core.Web." + relativePath
            .Replace('/', '.')
            .Replace('\\', '.');
        return Assembly.GetManifestResourceInfo(resourceName) is not null;
    }
}
