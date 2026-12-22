using System.Globalization;

namespace QuizSys.Core.Infrastructure;

using QuizSys.Core.Models;

public sealed record ResolvedPortalCopy(
    string BrandName,
    string LogoMark,
    string Eyebrow,
    string Title,
    string Subtitle,
    string NoticeTitle,
    string Notice,
    string Footer);

public static class PortalCopyResolver
{
    public static ResolvedPortalCopy Resolve(ExamSetup setup, string language, string hostName)
    {
        var requestedLanguage = PortalLanguages.Normalize(language);
        var requested = setup.CopyFor(requestedLanguage);
        var fallback = setup.CopyFor(setup.DefaultLanguage);

        string Resolve(string? requestedValue, string? fallbackValue, string builtInKey)
        {
            if (!string.IsNullOrWhiteSpace(requestedValue))
            {
                return requestedValue.Trim();
            }

            if (!string.IsNullOrWhiteSpace(fallbackValue))
            {
                return fallbackValue.Trim();
            }

            return PortalStrings.Get(requestedLanguage, builtInKey).Trim();
        }

        var brandName = Resolve(requested.BrandName, fallback.BrandName, "default.brand");
        var logoMark = Resolve(requested.LogoMark, fallback.LogoMark, "default.logo");
        var eyebrow = Resolve(requested.Eyebrow, fallback.Eyebrow, "default.eyebrow");
        var title = Resolve(requested.Title, fallback.Title, "default.title");
        var subtitle = Resolve(requested.Subtitle, fallback.Subtitle, "default.subtitle");
        var noticeTitle = Resolve(requested.NoticeTitle, fallback.NoticeTitle, "default.noticeTitle");
        var notice = Resolve(requested.Notice, fallback.Notice, "default.eyebrow");

        var footerTemplate = Resolve(requested.Footer, fallback.Footer, "default.eyebrow");
        var footer = string.IsNullOrWhiteSpace(footerTemplate)
            ? brandName
            : PortalStrings.FormatTemplate(footerTemplate, new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["brand"] = brandName,
                ["host"] = hostName
            }).Trim();
        if (footer.Length == 0)
        {
            footer = brandName;
        }

        return new ResolvedPortalCopy(
            brandName,
            logoMark.Length > 0 ? logoMark : StringInfo.GetNextTextElement(brandName),
            eyebrow,
            title,
            subtitle,
            noticeTitle,
            notice,
            footer);
    }
}
