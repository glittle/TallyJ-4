using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Backend;
using Backend.Context;
using Backend.Identity;
using Backend.Services.Auth;
using Backend.Tests;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Backend.Tests.IntegrationTests;

public class TurnstilePassGateTests : IClassFixture<TurnstilePassFactory>
{
    private readonly TurnstilePassFactory _factory;
    private readonly HttpClient _client;

    public TurnstilePassGateTests(TurnstilePassFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Capabilities_ExposeThePassSiteKey()
    {
        var json = await _client.GetFromJsonAsync<JsonElement>("/api/auth/sign-in-capabilities");
        json.GetProperty("turnstile").GetProperty("enabled").GetBoolean().Should().BeTrue();
        json.GetProperty("turnstile").GetProperty("siteKey").GetString()
            .Should().Be(TurnstileTestKeys.AlwaysPassSiteKey);
        json.GetRawText().Should().NotContain(TurnstileTestKeys.AlwaysPassSecret);
    }

    [Fact]
    public async Task MissingToken_RefusesForgotPassword_WritesAudit_AndSendsNothing()
    {
        var email = UniqueEmail();
        await CreateUser(email);
        var beforeMail = MailTo(email);
        var beforeAudit = await AuditCount();
        var beforeCalls = _factory.Handler.Bodies.Count;

        var response = await Post("/api/auth/forgotPassword", new { email });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(TurnstileVerifier.FailureKey);
        MailTo(email).Should().Be(beforeMail);
        (await AuditCount()).Should().Be(beforeAudit + 1);
        _factory.Handler.Bodies.Count.Should().Be(beforeCalls);
    }

    [Fact]
    public async Task PassToken_LetsForgotPasswordSend()
    {
        var email = UniqueEmail();
        await CreateUser(email);
        _factory.Handler.Bodies.Clear();

        var response = await Post("/api/auth/forgotPassword", new { email }, "widget-token");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(PasswordResetService.AcceptedKey);
        MailTo(email).Should().Be(1);
        _factory.Handler.Bodies.Should().ContainSingle();
        _factory.Handler.Bodies[0].Should().Contain(TurnstileTestKeys.AlwaysPassSecret);
        _factory.Handler.Bodies[0].Should().Contain("widget-token");
        _factory.Handler.LastUrl.Should().Be(TurnstileVerifier.SiteverifyUrl);
    }

    [Fact]
    public async Task MissingToken_RefusesRequestCode_BeforeTheNeutralReply()
    {
        var response = await Post("/api/online-voting/requestCode", new
        {
            voterId = UniqueEmail(),
            voterIdType = "E",
            deliveryMethod = "email"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Contain(TurnstileVerifier.FailureKey);
        body.Should().NotContain("sentIfListed");
    }

    [Fact]
    public async Task PassToken_LetsRequestCodeReturnTheNeutralReply()
    {
        var response = await Post("/api/online-voting/requestCode", new
        {
            voterId = UniqueEmail(),
            voterIdType = "E",
            deliveryMethod = "email"
        }, "widget-token");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain("voting.auth.requestCode.sentIfListed");
    }

    [Fact]
    public async Task MissingToken_RefusesTellerJoin_Register_AndReset_WithoutWriting()
    {
        var email = UniqueEmail();
        var teller = await Post("/api/auth/teller-login", new
        {
            electionGuid = Guid.NewGuid(),
            accessCode = "not-a-code"
        });
        var register = await Post("/api/auth/registerAccount", new
        {
            email,
            displayName = "New Teller",
            password = "NewPassword123!",
            confirmPassword = "NewPassword123!"
        });
        var reset = await Post("/api/auth/resetPassword", new
        {
            email,
            token = "unused",
            newPassword = "NewPassword123!",
            confirmPassword = "NewPassword123!"
        });

        foreach (var response in new[] { teller, register, reset })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await response.Content.ReadAsStringAsync()).Should().Contain(TurnstileVerifier.FailureKey);
        }

        (await teller.Content.ReadAsStringAsync()).Should().NotContain("auth.tellerJoin.invalidElection");
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        (await users.FindByEmailAsync(email)).Should().BeNull();
    }

    [Fact]
    public async Task MissingToken_RefusesRegisterWithInvite_WithoutCreatingAUser()
    {
        var email = UniqueEmail();
        var response = await Post("/api/auth/registerWithInvite", new
        {
            email,
            displayName = "Invited Teller",
            password = "NewPassword123!",
            confirmPassword = "NewPassword123!",
            token = "not-a-real-invite"
        });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(TurnstileVerifier.FailureKey);
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        (await users.FindByEmailAsync(email)).Should().BeNull();
    }

    [Fact]
    public async Task PassToken_LetsRegisterWithInvitePastTheGate()
    {
        var before = _factory.Handler.Bodies.Count;
        var response = await Post("/api/auth/registerWithInvite", new
        {
            email = UniqueEmail(),
            displayName = "Invited Teller",
            password = "NewPassword123!",
            confirmPassword = "NewPassword123!",
            token = "not-a-real-invite"
        }, "widget-token");

        (await response.Content.ReadAsStringAsync()).Should().NotContain(TurnstileVerifier.FailureKey);
        _factory.Handler.Bodies.Count.Should().Be(before + 1);
    }

    [Fact]
    public async Task PassToken_LetsTellerLoginPastTheGate()
    {
        var before = _factory.Handler.Bodies.Count;
        var response = await Post("/api/auth/teller-login", new
        {
            electionGuid = Guid.NewGuid(),
            accessCode = "not-a-code"
        }, "widget-token");

        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain(TurnstileVerifier.FailureKey);
        body.Should().Contain("auth.tellerJoin.invalidElection");
        _factory.Handler.Bodies.Count.Should().Be(before + 1);
    }

    [Fact]
    public async Task Login_IsNotGated()
    {
        var response = await Post("/api/auth/login", new
        {
            email = UniqueEmail(),
            password = "NewPassword123!"
        });

        var body = await response.Content.ReadAsStringAsync();
        body.Should().NotContain(TurnstileVerifier.FailureKey);
    }

    private async Task<HttpResponseMessage> Post(string url, object body, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };
        if (token != null)
        {
            request.Headers.TryAddWithoutValidation(TurnstileVerifier.ResponseHeader, token);
        }

        return await _client.SendAsync(request);
    }

    private async Task CreateUser(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var result = await users.CreateAsync(new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            AuthMethod = "Local",
            DisplayName = "Reset User"
        }, "OldPassword123!");
        result.Succeeded.Should().BeTrue(string.Join(", ", result.Errors.Select(error => error.Description)));
    }

    private async Task<int> AuditCount()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        return await db.SecurityAuditLogs.CountAsync(row =>
            row.EventType == SecurityEventType.TurnstileRejected);
    }

    private static int MailTo(string email) =>
        CustomWebApplicationFactory.MockEmailSender.Sent.Count(message =>
            message.To.Mailboxes.Any(box =>
                string.Equals(box.Address, email, StringComparison.OrdinalIgnoreCase)));

    private static string UniqueEmail() => $"turnstile-{Guid.NewGuid():N}@example.com";
}

public class TurnstileFailGateTests : IClassFixture<TurnstileFailFactory>
{
    private readonly TurnstileFailFactory _factory;
    private readonly HttpClient _client;

    public TurnstileFailGateTests(TurnstileFailFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task AlwaysFailSecret_RefusesForgotPassword_AndSendsNothing()
    {
        var email = $"turnstile-fail-{Guid.NewGuid():N}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                AuthMethod = "Local"
            }, "OldPassword123!");
            created.Succeeded.Should().BeTrue();
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgotPassword")
        {
            Content = JsonContent.Create(new { email })
        };
        request.Headers.TryAddWithoutValidation(TurnstileVerifier.ResponseHeader, "widget-token");
        var response = await _client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(TurnstileVerifier.FailureKey);
        CustomWebApplicationFactory.MockEmailSender.Sent.Any(message =>
                message.To.Mailboxes.Any(box =>
                    string.Equals(box.Address, email, StringComparison.OrdinalIgnoreCase)))
            .Should().BeFalse();
        _factory.Handler.Bodies.Should().Contain(body => body.Contains(TurnstileTestKeys.AlwaysFailSecret));
    }
}

public class TurnstileTimeoutOpenTests : IClassFixture<TurnstileTimeoutOpenFactory>
{
    private const string Token = "widget-token-not-for-storage";
    private readonly TurnstileTimeoutOpenFactory _factory;
    private readonly HttpClient _client;

    public TurnstileTimeoutOpenTests(TurnstileTimeoutOpenFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Timeout_AllowsForgotPassword_AndTheAuditRowHasNoToken()
    {
        var email = $"turnstile-open-{Guid.NewGuid():N}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                AuthMethod = "Local"
            }, "OldPassword123!");
            created.Succeeded.Should().BeTrue();
        }

        var response = await TurnstileAuditAssert.PostForgot(_client, email, Token);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Contain(PasswordResetService.AcceptedKey);
        CustomWebApplicationFactory.MockEmailSender.Sent.Any(message =>
                message.To.Mailboxes.Any(box =>
                    string.Equals(box.Address, email, StringComparison.OrdinalIgnoreCase)))
            .Should().BeTrue();
        await TurnstileAuditAssert.AssertOmitsToken(_factory, SecurityEventType.TurnstileBypassed, Token);
    }
}

public class TurnstileTimeoutClosedTests : IClassFixture<TurnstileTimeoutClosedFactory>
{
    private const string Token = "widget-token-not-for-storage";
    private readonly TurnstileTimeoutClosedFactory _factory;
    private readonly HttpClient _client;

    public TurnstileTimeoutClosedTests(TurnstileTimeoutClosedFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Timeout_RefusesForgotPassword_AndTheAuditRowHasNoToken()
    {
        var email = $"turnstile-closed-{Guid.NewGuid():N}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                AuthMethod = "Local"
            }, "OldPassword123!");
            created.Succeeded.Should().BeTrue();
        }

        var response = await TurnstileAuditAssert.PostForgot(_client, email, Token);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain(TurnstileVerifier.FailureKey);
        CustomWebApplicationFactory.MockEmailSender.Sent.Any(message =>
                message.To.Mailboxes.Any(box =>
                    string.Equals(box.Address, email, StringComparison.OrdinalIgnoreCase)))
            .Should().BeFalse();
        await TurnstileAuditAssert.AssertOmitsToken(_factory, SecurityEventType.TurnstileRejected, Token);
    }
}

public class TurnstileTimeoutOpenFactory : TurnstileFactory
{
    public TurnstileTimeoutOpenFactory()
        : base(TurnstileTestKeys.AlwaysPassSiteKey, TurnstileTestKeys.AlwaysPassSecret, failOpen: true)
    {
        Handler.Throw = new TaskCanceledException("timeout");
    }
}

public class TurnstileTimeoutClosedFactory : TurnstileFactory
{
    public TurnstileTimeoutClosedFactory()
        : base(TurnstileTestKeys.AlwaysPassSiteKey, TurnstileTestKeys.AlwaysPassSecret, failOpen: false)
    {
        Handler.Throw = new TaskCanceledException("timeout");
    }
}

public class TurnstilePassFactory : TurnstileFactory
{
    public TurnstilePassFactory() : base(TurnstileTestKeys.AlwaysPassSiteKey, TurnstileTestKeys.AlwaysPassSecret)
    {
    }
}

public class TurnstileFailFactory : TurnstileFactory
{
    public TurnstileFailFactory() : base(TurnstileTestKeys.AlwaysFailSiteKey, TurnstileTestKeys.AlwaysFailSecret)
    {
    }
}

public abstract class TurnstileFactory : CustomWebApplicationFactory
{
    private readonly string _siteKey;
    private readonly string _secret;
    private readonly bool? _failOpen;

    protected TurnstileFactory(string siteKey, string secret, bool? failOpen = null)
    {
        _siteKey = siteKey;
        _secret = secret;
        _failOpen = failOpen;
    }

    public SiteverifyHandler Handler { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        var handler = Handler;
        var siteKey = _siteKey;
        var secret = _secret;
        var failOpen = _failOpen;
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var values = new Dictionary<string, string?>
            {
                ["Turnstile:SiteKey"] = siteKey,
                ["Turnstile:SecretKey"] = secret
            };
            if (failOpen.HasValue)
            {
                values["Turnstile:FailOpenWhenUnreachable"] = failOpen.Value ? "true" : "false";
            }

            config.AddInMemoryCollection(values);
        });
        builder.ConfigureServices(services =>
        {
            services.AddHttpClient(TurnstileVerifier.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => handler);
        });
    }
}

/// <summary>
/// Mimics Cloudflare's dummy secrets: the always-pass secret succeeds and the always-fail secret does not.
/// </summary>
public sealed class SiteverifyHandler : HttpMessageHandler
{
    public List<string> Bodies { get; } = new();
    public string? LastUrl { get; private set; }
    public Exception? Throw { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (Throw != null)
        {
            throw Throw;
        }

        LastUrl = request.RequestUri?.ToString();
        var body = request.Content == null
            ? ""
            : await request.Content.ReadAsStringAsync(cancellationToken);
        Bodies.Add(body);
        var success = body.Contains(TurnstileTestKeys.AlwaysPassSecret, StringComparison.Ordinal)
            && !body.Contains(TurnstileTestKeys.AlwaysFailSecret, StringComparison.Ordinal);
        var json = success
            ? """{"success":true,"hostname":"localhost"}"""
            : """{"success":false,"error-codes":["invalid-input-response"]}""";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    protected override void Dispose(bool disposing)
    {
    }
}

internal static class TurnstileAuditAssert
{
    public static async Task<HttpResponseMessage> PostForgot(HttpClient client, string email, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgotPassword")
        {
            Content = JsonContent.Create(new { email })
        };
        request.Headers.TryAddWithoutValidation(TurnstileVerifier.ResponseHeader, token);
        return await client.SendAsync(request);
    }

    public static async Task AssertOmitsToken(
        CustomWebApplicationFactory factory,
        SecurityEventType eventType,
        string token)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        var rows = await db.SecurityAuditLogs.Where(row => row.EventType == eventType).ToListAsync();
        rows.Should().NotBeEmpty();
        foreach (var row in rows)
        {
            (row.Details ?? "").Should().NotContain(token);
            (row.Email ?? "").Should().NotContain(token);
            (row.IpAddress ?? "").Should().NotContain(token);
            (row.UserAgent ?? "").Should().NotContain(token);
        }
    }
}
