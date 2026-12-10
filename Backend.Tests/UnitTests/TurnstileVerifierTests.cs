using System.Net;
using System.Text;
using System.Web;
using Backend.Configuration;
using Backend.Services.Auth;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Backend.Tests.UnitTests;

public class TurnstileVerifierTests
{
    [Fact]
    public void StartupMessage_IsTheOffLineWhenEitherKeyIsMissing()
    {
        TurnstileSettings.StartupMessage(Config()).Should().Be(TurnstileSettings.OffMessage);
        TurnstileSettings.StartupMessage(Config(("Turnstile:SiteKey", TurnstileTestKeys.AlwaysPassSiteKey)))
            .Should().Be(TurnstileSettings.OffMessage);
        TurnstileSettings.StartupMessage(Config(("Turnstile:SecretKey", TurnstileTestKeys.AlwaysPassSecret)))
            .Should().Be(TurnstileSettings.OffMessage);
        TurnstileSettings.StartupMessage(Config(
                ("Turnstile:SiteKey", "<TURNSTILE-SITE-KEY>"),
                ("Turnstile:SecretKey", TurnstileTestKeys.AlwaysPassSecret)))
            .Should().Be(TurnstileSettings.OffMessage);
    }

    [Fact]
    public void StartupMessage_IsTheOnLineWhenBothKeysAreSet()
    {
        TurnstileSettings.StartupMessage(PassConfig()).Should().Be(TurnstileSettings.OnMessage);
    }

    [Fact]
    public void ForClient_HidesTheSiteKeyUntilBothKeysAreSet()
    {
        var off = TurnstileSettings.ForClient(Config(("Turnstile:SiteKey", TurnstileTestKeys.AlwaysPassSiteKey)));
        off.Enabled.Should().BeFalse();
        off.SiteKey.Should().BeNull();

        var on = TurnstileSettings.ForClient(PassConfig());
        on.Enabled.Should().BeTrue();
        on.SiteKey.Should().Be(TurnstileTestKeys.AlwaysPassSiteKey);
    }

    [Fact]
    public async Task Disabled_SkipsSiteverify()
    {
        var handler = new RecordingHandler();
        var verifier = Verifier(handler, Config());

        var result = await verifier.VerifyAsync("any-token", "203.0.113.8", "account-recovery", CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Reason.Should().Be("skipped");
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task MissingToken_RefusesWithoutCallingSiteverify()
    {
        var handler = new RecordingHandler();
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("  ", "203.0.113.8", TurnstileVerifier.Actions.VoterCode, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be("missing");
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task AlwaysPassSecret_PostsSecretTokenAndRemoteIp()
    {
        var handler = new RecordingHandler
        {
            ResponseJson = """{"success":true,"hostname":"uat.v4.tallyj.com","action":"voter-code"}"""
        };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync(
            "token-from-widget",
            "203.0.113.8",
            TurnstileVerifier.Actions.VoterCode,
            CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Reason.Should().Be("ok");
        handler.Calls.Should().ContainSingle();
        var call = handler.Calls[0];
        call.Url.Should().Be(TurnstileVerifier.SiteverifyUrl);
        call.Method.Should().Be(HttpMethod.Post);
        var form = HttpUtility.ParseQueryString(call.Body);
        form["secret"].Should().Be(TurnstileTestKeys.AlwaysPassSecret);
        form["response"].Should().Be("token-from-widget");
        form["remoteip"].Should().Be("203.0.113.8");
    }

    [Fact]
    public async Task AlwaysFailSecret_RefusesWhenSiteverifySaysSo()
    {
        var handler = new RecordingHandler
        {
            ResponseJson = """{"success":false,"error-codes":["invalid-input-response"]}"""
        };
        var verifier = Verifier(handler, FailConfig());

        var result = await verifier.VerifyAsync(
            "token-from-widget",
            "203.0.113.9",
            TurnstileVerifier.Actions.AccountRecovery,
            CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be("rejected");
        result.ErrorCodes.Should().Contain("invalid-input-response");
        HttpUtility.ParseQueryString(handler.Calls[0].Body)["secret"]
            .Should().Be(TurnstileTestKeys.AlwaysFailSecret);
    }

    [Fact]
    public async Task ActionMismatch_Refuses()
    {
        var handler = new RecordingHandler
        {
            ResponseJson = """{"success":true,"action":"register"}"""
        };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", "198.51.100.10", TurnstileVerifier.Actions.TellerJoin, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.ErrorCodes.Should().Contain("action-mismatch");
    }

    [Fact]
    public async Task HostnameInTheBody_DoesNotReject()
    {
        var handler = new RecordingHandler
        {
            ResponseJson = """{"success":true,"hostname":"other.example"}"""
        };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", null, TurnstileVerifier.Actions.Register, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Hostname.Should().Be("other.example");
        HttpUtility.ParseQueryString(handler.Calls[0].Body)["remoteip"].Should().BeNull();
    }

    [Fact]
    public async Task SiteverifyHttp5xx_FailsOpenByDefault()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.InternalServerError, ResponseJson = "nope" };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", "203.0.113.8", TurnstileVerifier.Actions.NewLogin, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Reason.Should().Be("bypassed");
    }

    [Fact]
    public async Task SiteverifyHttp4xx_StillRefusesWhenFailOpen()
    {
        var handler = new RecordingHandler { Status = HttpStatusCode.BadRequest, ResponseJson = "nope" };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", "203.0.113.8", TurnstileVerifier.Actions.NewLogin, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be("unreachable");
    }

    [Fact]
    public async Task SiteverifyTimeout_FailsOpenByDefault()
    {
        var handler = new RecordingHandler { Throw = new TaskCanceledException("timeout") };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", "203.0.113.8", TurnstileVerifier.Actions.AccountRecovery, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Reason.Should().Be("bypassed");
    }

    [Fact]
    public async Task SiteverifyTimeout_FailsClosedWhenConfigured()
    {
        var handler = new RecordingHandler { Throw = new TaskCanceledException("timeout") };
        var verifier = Verifier(handler, FailClosedConfig());

        var result = await verifier.VerifyAsync("token", "203.0.113.8", TurnstileVerifier.Actions.AccountRecovery, CancellationToken.None);

        result.Allowed.Should().BeFalse();
        result.Reason.Should().Be("unreachable");
    }

    [Fact]
    public async Task SiteverifyThrow_FailsOpenByDefault()
    {
        var handler = new RecordingHandler { Throw = new HttpRequestException("down") };
        var verifier = Verifier(handler, PassConfig());

        var result = await verifier.VerifyAsync("token", "203.0.113.8", TurnstileVerifier.Actions.RegisterInvite, CancellationToken.None);

        result.Allowed.Should().BeTrue();
        result.Reason.Should().Be("bypassed");
    }

    [Fact]
    public void StartupMessage_SaysFailClosedWhenTheFlagIsFalse()
    {
        TurnstileSettings.StartupMessage(FailClosedConfig()).Should().Be(TurnstileSettings.OnMessageFailClosed);
    }

    private static TurnstileVerifier Verifier(RecordingHandler handler, IConfiguration configuration) =>
        new(new SingleHandlerFactory(handler), configuration, NullLogger<TurnstileVerifier>.Instance);

    private static IConfiguration PassConfig() => Config(
        ("Turnstile:SiteKey", TurnstileTestKeys.AlwaysPassSiteKey),
        ("Turnstile:SecretKey", TurnstileTestKeys.AlwaysPassSecret));

    private static IConfiguration FailConfig() => Config(
        ("Turnstile:SiteKey", TurnstileTestKeys.AlwaysFailSiteKey),
        ("Turnstile:SecretKey", TurnstileTestKeys.AlwaysFailSecret));

    private static IConfiguration FailClosedConfig() => Config(
        ("Turnstile:SiteKey", TurnstileTestKeys.AlwaysPassSiteKey),
        ("Turnstile:SecretKey", TurnstileTestKeys.AlwaysPassSecret),
        ("Turnstile:FailOpenWhenUnreachable", "false"));

    private static IConfiguration Config(params (string Key, string? Value)[] values)
    {
        var dict = values.ToDictionary(pair => pair.Key, pair => pair.Value);
        return new ConfigurationBuilder().AddInMemoryCollection(dict).Build();
    }

    private sealed class SingleHandlerFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public SingleHandlerFactory(HttpMessageHandler handler) => _handler = handler;

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Call> Calls { get; } = new();
        public string ResponseJson { get; set; } = """{"success":true}""";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public Exception? Throw { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (Throw != null)
            {
                throw Throw;
            }

            var body = request.Content == null
                ? ""
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add(new Call(request.Method, request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(Status)
            {
                Content = new StringContent(ResponseJson, Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed record Call(HttpMethod Method, string Url, string Body);
}
