using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Backend.Configuration;

namespace Backend.Services.Auth;

public interface ITurnstileVerifier
{
    Task<TurnstileVerification> VerifyAsync(
        string? token,
        string? remoteIp,
        string expectedAction,
        CancellationToken cancellationToken);
}

public sealed class TurnstileVerification
{
    public bool Allowed { get; init; }

    /// <summary>
    /// <c>skipped</c> when keys are absent, <c>ok</c> when siteverify accepted the token,
    /// otherwise <c>missing</c>, <c>rejected</c>, or <c>unreachable</c>.
    /// </summary>
    public string Reason { get; init; } = "";

    public string? Hostname { get; init; }

    public IReadOnlyList<string> ErrorCodes { get; init; } = Array.Empty<string>();

    public static TurnstileVerification Skipped() => new() { Allowed = true, Reason = "skipped" };

    public static TurnstileVerification Ok(string? hostname) =>
        new() { Allowed = true, Reason = "ok", Hostname = hostname };

    public static TurnstileVerification Denied(string reason, string? hostname = null, IReadOnlyList<string>? errorCodes = null) =>
        new()
        {
            Allowed = false,
            Reason = reason,
            Hostname = hostname,
            ErrorCodes = errorCodes ?? Array.Empty<string>()
        };
}

/// <summary>
/// Posts the visitor token to Cloudflare <c>siteverify</c>. A missing token, a
/// <c>success: false</c> body, a non-success HTTP status, or a transport failure
/// all refuse the request. Nothing is sent when this returns <see cref="TurnstileVerification.Allowed"/> false.
/// </summary>
public sealed class TurnstileVerifier : ITurnstileVerifier
{
    public const string HttpClientName = "Turnstile";
    public const string ResponseHeader = "CF-Turnstile-Response";
    public const string FailureKey = "auth.errors.turnstileFailed";
    public const string SiteverifyUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    public static class Actions
    {
        public const string VoterCode = "voter-code";

        // Labels only. The names and values do not contain "password": CodeQL
        // treats a logged value from a password-named constant as clear-text storage.
        public const string AccountRecovery = "account-recovery";
        public const string NewLogin = "new-login";
        public const string TellerJoin = "teller-join";
        public const string Register = "register";
        public const string RegisterInvite = "register-invite";
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TurnstileVerifier> _logger;

    public TurnstileVerifier(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        ILogger<TurnstileVerifier> logger)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<TurnstileVerification> VerifyAsync(
        string? token,
        string? remoteIp,
        string expectedAction,
        CancellationToken cancellationToken)
    {
        if (!TurnstileSettings.IsEnabled(_configuration))
        {
            return TurnstileVerification.Skipped();
        }

        if (string.IsNullOrWhiteSpace(token))
        {
            return TurnstileVerification.Denied("missing");
        }

        var secret = _configuration[TurnstileSettings.SecretKeyName]!.Trim();
        try
        {
            var fields = new Dictionary<string, string>
            {
                ["secret"] = secret,
                ["response"] = token.Trim()
            };
            if (!string.IsNullOrWhiteSpace(remoteIp) && IPAddress.TryParse(remoteIp, out _))
            {
                fields["remoteip"] = remoteIp;
            }

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.PostAsync(
                SiteverifyUrl,
                new FormUrlEncodedContent(fields),
                cancellationToken);

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Turnstile siteverify returned HTTP {Status} for {Action}",
                    (int)response.StatusCode,
                    expectedAction);
                return TurnstileVerification.Denied("unreachable");
            }

            var parsed = JsonSerializer.Deserialize<SiteverifyResponse>(body, JsonOptions);
            if (parsed is null)
            {
                _logger.LogWarning("Turnstile siteverify returned an empty body for {Action}", expectedAction);
                return TurnstileVerification.Denied("unreachable");
            }

            if (!parsed.Success)
            {
                return TurnstileVerification.Denied("rejected", parsed.Hostname, parsed.ErrorCodes);
            }

            if (!string.IsNullOrWhiteSpace(parsed.Action)
                && !string.Equals(parsed.Action, expectedAction, StringComparison.Ordinal))
            {
                return TurnstileVerification.Denied(
                    "rejected",
                    parsed.Hostname,
                    new[] { "action-mismatch" });
            }

            return TurnstileVerification.Ok(parsed.Hostname);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            _logger.LogWarning(ex, "Turnstile siteverify could not be completed for {Action}", expectedAction);
            return TurnstileVerification.Denied("unreachable");
        }
    }

    private sealed class SiteverifyResponse
    {
        public bool Success { get; set; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; set; }

        public string? Hostname { get; set; }

        public string? Action { get; set; }
    }
}
