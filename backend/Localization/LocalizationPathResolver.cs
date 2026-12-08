namespace Backend.Localization;

/// <summary>
/// Resolves <c>Localization:ResourcesPath</c> without depending on the process working directory.
/// </summary>
internal static class LocalizationPathResolver
{
    /// <summary>
    /// A <c>locales</c> folder beside the content root, then beside the application base,
    /// is the published copy and is used first. The configured path is the dev-tree fallback:
    /// a rooted path as given, otherwise relative to the content root and then the application
    /// base. When nothing exists, the content-root interpretation of a relative path is returned
    /// so the missing-directory log names a stable path.
    /// </summary>
    public static string Resolve(string? configuredPath, string? contentRoot, string? applicationBaseDirectory = null)
    {
        var appBase = string.IsNullOrEmpty(applicationBaseDirectory)
            ? AppContext.BaseDirectory
            : applicationBaseDirectory;

        if (!string.IsNullOrEmpty(contentRoot))
        {
            var besideContentRoot = Path.Combine(contentRoot, "locales");
            if (Directory.Exists(besideContentRoot))
            {
                return besideContentRoot;
            }
        }

        var besideApp = Path.Combine(appBase, "locales");
        if (Directory.Exists(besideApp))
        {
            return besideApp;
        }

        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return string.Empty;
        }

        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        string? contentRootInterpretation = null;
        if (!string.IsNullOrEmpty(contentRoot))
        {
            contentRootInterpretation = Path.GetFullPath(Path.Combine(contentRoot, configuredPath));
            if (Directory.Exists(contentRootInterpretation))
            {
                return contentRootInterpretation;
            }
        }

        var baseInterpretation = Path.GetFullPath(Path.Combine(appBase, configuredPath));
        if (Directory.Exists(baseInterpretation))
        {
            return baseInterpretation;
        }

        return contentRootInterpretation ?? baseInterpretation;
    }
}
