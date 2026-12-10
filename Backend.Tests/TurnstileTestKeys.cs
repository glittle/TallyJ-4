namespace Backend.Tests;

/// <summary>
/// Cloudflare's documented dummy widget keys.
/// https://developers.cloudflare.com/turnstile/troubleshooting/testing/
/// The always-pass secret makes siteverify succeed. The always-fail secret makes it fail.
/// Tests mock siteverify and still send these values.
/// </summary>
public static class TurnstileTestKeys
{
    public const string AlwaysPassSiteKey = "1x00000000000000000000AA";
    public const string AlwaysPassSecret = "1x0000000000000000000000000000000AA";

    public const string AlwaysFailSiteKey = "2x00000000000000000000AB";
    public const string AlwaysFailSecret = "2x0000000000000000000000000000000AA";
}
