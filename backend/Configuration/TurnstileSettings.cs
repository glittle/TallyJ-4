namespace Backend.Configuration;

/// <summary>
/// Cloudflare Turnstile. On only when both <c>Turnstile:SiteKey</c> and
/// <c>Turnstile:SecretKey</c> are set to real values. A blank value or a
/// placeholder that starts with <c>&lt;</c> leaves it off: no widget and no check.
/// </summary>
public static class TurnstileSettings
{
    public const string SiteKeyName = "Turnstile:SiteKey";
    public const string SecretKeyName = "Turnstile:SecretKey";

    public const string OffMessage =
        "Turnstile is off: Turnstile:SiteKey and Turnstile:SecretKey must both be set. The widget is not rendered and checks are skipped.";

    public const string OnMessage = "Turnstile is on.";

    public static bool Configured(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith('<');

    public static bool IsEnabled(IConfiguration configuration) =>
        Configured(configuration[SiteKeyName]) && Configured(configuration[SecretKeyName]);

    public static string StartupMessage(IConfiguration configuration) =>
        IsEnabled(configuration) ? OnMessage : OffMessage;

    /// <summary>
    /// Public fields for the SPA. The secret is never included.
    /// The site key is included only when verification will actually run.
    /// </summary>
    public static TurnstileClientSettings ForClient(IConfiguration configuration)
    {
        var enabled = IsEnabled(configuration);
        return new TurnstileClientSettings
        {
            Enabled = enabled,
            SiteKey = enabled ? configuration[SiteKeyName]!.Trim() : null
        };
    }
}

/// <summary>
/// Site key and enabled flag exposed by <c>GET /api/auth/sign-in-capabilities</c>.
/// </summary>
public sealed class TurnstileClientSettings
{
    public bool Enabled { get; init; }

    public string? SiteKey { get; init; }
}
