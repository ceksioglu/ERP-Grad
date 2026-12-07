using System.Globalization;
using Microsoft.AspNetCore.Localization;

namespace Erp.Api.Localization;

/// <summary>Languages the API answers in. The caller chooses with the Accept-Language header.</summary>
public static class Languages
{
    public const string Default = "en-US";

    public static readonly IReadOnlyList<string> Supported = ["en-US", "tr-TR"];

    /// <summary>
    /// Only the language of messages follows Accept-Language. Formatting and parsing stay en-US,
    /// so Turkish casing rules (i and İ) never change how the code compares or converts text.
    /// "tr" and "en" without a region are accepted too.
    /// </summary>
    public static RequestLocalizationOptions Options()
    {
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(Default),
            SupportedCultures = [new CultureInfo(Default)],
            SupportedUICultures = new[] { "en-US", "en", "tr-TR", "tr" }.Select(name => new CultureInfo(name)).ToList(),
        };
        options.RequestCultureProviders = [new AcceptLanguageHeaderRequestCultureProvider()];
        return options;
    }
}
