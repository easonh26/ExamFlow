namespace QuizSys.Core.Services;

using QuizSys.Core.Models;

public interface ISettingsProvider
{
    AppSettings Current { get; }
}

public sealed class StaticSettingsProvider : ISettingsProvider
{
    public StaticSettingsProvider(AppSettings settings)
    {
        Current = settings;
    }

    public AppSettings Current { get; set; }
}
