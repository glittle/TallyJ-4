using System.Globalization;

namespace Backend.Localization;

/// <summary>
/// Cultures <see cref="Microsoft.AspNetCore.Localization.RequestLocalizationOptions"/> will accept.
/// An empty configured list means every culture folder in the catalog, so Accept-Language
/// follows the files that were published.
/// </summary>
internal static class SupportedCultureResolver
{
    public static CultureInfo[] Resolve(string[]? configured, string? resourcesPath, string? defaultCulture)
    {
        var names = configured is { Length: > 0 }
            ? configured
            : Discover(resourcesPath);

        var cultures = new List<CultureInfo>();
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (TryGetCulture(name, out var culture))
            {
                cultures.Add(culture);
            }
        }

        if (cultures.Count == 0)
        {
            var fallback = string.IsNullOrWhiteSpace(defaultCulture) ? "en" : defaultCulture;
            cultures.Add(CultureInfo.GetCultureInfo(fallback));
        }

        return cultures.ToArray();
    }

    private static string[] Discover(string? resourcesPath)
    {
        if (string.IsNullOrWhiteSpace(resourcesPath) || !Directory.Exists(resourcesPath))
        {
            return [];
        }

        return Directory.GetDirectories(resourcesPath)
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name)
                && !string.Equals(name, "bundled", StringComparison.OrdinalIgnoreCase))
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
    }

    private static bool TryGetCulture(string name, out CultureInfo culture)
    {
        try
        {
            culture = CultureInfo.GetCultureInfo(name);
            return true;
        }
        catch (CultureNotFoundException)
        {
            culture = CultureInfo.InvariantCulture;
            return false;
        }
    }
}
