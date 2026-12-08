using System.Text.Json;
using Backend.DTOs.Public;

namespace Backend.Services;

/// <summary>
/// Reads the product version and the CI build stamp. Does not load configuration
/// and ignores any extra JSON fields, so a stamp file cannot leak secrets.
/// </summary>
public static class BuildInfoReader
{
    public const string Unknown = "unknown";

    public static string VersionPath(string contentRoot, bool repoRoot) =>
        repoRoot
            ? Path.Combine(contentRoot, "..", "version.json")
            : Path.Combine(contentRoot, "version.json");

    public static string BackendInfoPath(string contentRoot, bool repoRoot) =>
        repoRoot
            ? Path.Combine(contentRoot, "..", "build-info.json")
            : Path.Combine(contentRoot, "build-info.json");

    public static string FrontendInfoPath(string contentRoot, string? webRoot) =>
        Path.Combine(string.IsNullOrEmpty(webRoot) ? Path.Combine(contentRoot, "wwwroot") : webRoot, "build-info.json");

    /// <summary>
    /// Product version comes from <paramref name="versionJsonPath"/>. Commit, build
    /// time, and the backend build number prefer the backend stamp. The frontend
    /// build number prefers <paramref name="frontendInfoPath"/> (the frontend
    /// pipeline's <c>wwwroot/build-info.json</c>). A missing or unreadable file
    /// contributes <c>unknown</c>.
    /// </summary>
    public static VersionInfoDto Read(string? versionJsonPath, string? backendInfoPath, string? frontendInfoPath)
    {
        var backend = ReadStamp(backendInfoPath);
        var frontend = ReadStamp(frontendInfoPath);
        return new VersionInfoDto
        {
            Version = ReadVersion(versionJsonPath),
            Commit = FirstKnown(backend.Commit, frontend.Commit),
            BuildTime = FirstKnown(backend.BuildTime, frontend.BuildTime),
            BackendBuildNumber = FirstKnown(backend.BackendBuildNumber, frontend.BackendBuildNumber),
            FrontendBuildNumber = FirstKnown(frontend.FrontendBuildNumber, backend.FrontendBuildNumber),
        };
    }

    private static string ReadVersion(string? path)
    {
        if (!TryReadRoot(path, out var root))
        {
            return Unknown;
        }

        return StringProperty(root, "version");
    }

    private static VersionInfoDto ReadStamp(string? path)
    {
        if (!TryReadRoot(path, out var root))
        {
            return new VersionInfoDto();
        }

        return new VersionInfoDto
        {
            Commit = StringProperty(root, "commit"),
            BuildTime = StringProperty(root, "buildTime"),
            BackendBuildNumber = StringProperty(root, "backendBuildNumber"),
            FrontendBuildNumber = StringProperty(root, "frontendBuildNumber"),
        };
    }

    private static bool TryReadRoot(string? path, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string StringProperty(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            return Unknown;
        }

        return FirstKnown(value.GetString());
    }

    private static string FirstKnown(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) &&
                !value.Trim().Equals(Unknown, StringComparison.OrdinalIgnoreCase))
            {
                return value.Trim();
            }
        }

        return Unknown;
    }
}
