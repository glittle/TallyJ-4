namespace Backend.DTOs.Public;

/// <summary>
/// Public build identity. Values come from <c>version.json</c> (product version)
/// and <c>build-info.json</c> stamped at build time. Missing values are
/// <c>unknown</c>. This DTO has no configuration or secrets.
/// </summary>
public class VersionInfoDto
{
    /// <summary>Product version from <c>version.json</c>.</summary>
    public string Version { get; set; } = "unknown";

    /// <summary>Source commit stamped at build time (<c>Build.SourceVersion</c>).</summary>
    public string Commit { get; set; } = "unknown";

    /// <summary>UTC build time stamped at build time, or <c>unknown</c>.</summary>
    public string BuildTime { get; set; } = "unknown";

    /// <summary>Backend pipeline build number (<c>Build.BuildNumber</c>).</summary>
    public string BackendBuildNumber { get; set; } = "unknown";

    /// <summary>Frontend pipeline build number, when that artifact is deployed beside the API.</summary>
    public string FrontendBuildNumber { get; set; } = "unknown";
}
