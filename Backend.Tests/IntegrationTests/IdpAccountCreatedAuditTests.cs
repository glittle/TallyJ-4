using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Backend;
using Backend.Context;
using Backend.DTOs.Auth;
using Backend.Entities;
using Backend.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Backend.Tests.IntegrationTests;

/// <summary>
/// Each external teller sign-in writes one AccountCreated row when it creates the
/// account, and none when the account already exists. Google redirect uses the
/// same create method as One Tap.
/// </summary>
public class IdpAccountCreatedAuditTests : IClassFixture<IdpAccountAuditFactory>, IAsyncLifetime
{
    private readonly IdpAccountAuditFactory _factory;
    private readonly HttpClient _client;

    public IdpAccountCreatedAuditTests(IdpAccountAuditFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync("Officer"))
        {
            (await roleManager.CreateAsync(new IdentityRole("Officer"))).Succeeded.Should().BeTrue();
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task GoogleOneTap_NewAccount_WritesOneAccountCreatedRow()
    {
        var email = UniqueEmail("google");

        var response = await PostGoogleAsync(email);

        await AssertOkAsync(response);
        await AssertCreatedAsync(email, "Google");
    }

    [Fact]
    public async Task GoogleOneTap_ExistingAccount_WritesNoAccountCreatedRow()
    {
        var email = UniqueEmail("google-back");
        await CreateLocalUserAsync(email);

        var response = await PostGoogleAsync(email);

        await AssertOkAsync(response);
        await AssertNoAccountCreatedAsync(email);
    }

    [Fact]
    public async Task Facebook_NewAccount_WritesOneAccountCreatedRow()
    {
        var email = UniqueEmail("facebook");

        var response = await _client.PostAsJsonAsync("/api/auth/facebook", new FacebookLoginRequest
        {
            AccessToken = email
        });

        await AssertOkAsync(response);
        await AssertCreatedAsync(email, "Facebook");
    }

    [Fact]
    public async Task Facebook_ExistingAccount_WritesNoAccountCreatedRow()
    {
        var email = UniqueEmail("facebook-back");
        await CreateLocalUserAsync(email);

        var response = await _client.PostAsJsonAsync("/api/auth/facebook", new FacebookLoginRequest
        {
            AccessToken = email
        });

        await AssertOkAsync(response);
        await AssertNoAccountCreatedAsync(email);
    }

    [Fact]
    public async Task Kakao_NewAccount_WritesOneAccountCreatedRow()
    {
        var email = UniqueEmail("kakao");

        var response = await _client.PostAsJsonAsync("/api/auth/kakao", new KakaoLoginRequest
        {
            AccessToken = email
        });

        await AssertOkAsync(response);
        await AssertCreatedAsync(email, "Kakao");
    }

    [Fact]
    public async Task Kakao_ExistingAccount_WritesNoAccountCreatedRow()
    {
        var email = UniqueEmail("kakao-back");
        await CreateLocalUserAsync(email);

        var response = await _client.PostAsJsonAsync("/api/auth/kakao", new KakaoLoginRequest
        {
            AccessToken = email
        });

        await AssertOkAsync(response);
        await AssertNoAccountCreatedAsync(email);
    }

    [Fact]
    public async Task Telegram_NewAccount_WritesOneAccountCreatedRow()
    {
        var id = NextTelegramId();
        var response = await _client.PostAsJsonAsync("/api/auth/telegram", SignedTelegram(id));

        await AssertOkAsync(response);
        string userId;
        string? email;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.Users.SingleAsync(item => item.TelegramId == id.ToString());
            userId = user.Id;
            email = user.Email;
        }

        var rows = await AccountCreatedAsync(userId);
        rows.Should().ContainSingle();
        rows[0].Details.Should().Be("Account created via Telegram");
        rows[0].Email.Should().Be(email);
        rows[0].Details.Should().NotContain("@");
        rows[0].Details.Should().NotContain(id.ToString());
        var login = await OAuthLoginAsync(userId);
        login.Details.Should().NotContain("@");
        login.Details.Should().NotContain(id.ToString());
    }

    [Fact]
    public async Task Telegram_ExistingAccount_WritesNoAccountCreatedRow()
    {
        var id = NextTelegramId();
        var email = $"telegram_{id}@telegram.local";
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var created = await users.CreateAsync(new AppUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                TelegramId = id.ToString(),
                AuthMethod = "Telegram",
                DisplayName = "Existing Telegram"
            });
            created.Succeeded.Should().BeTrue(string.Join(", ", created.Errors.Select(error => error.Description)));
        }

        var response = await _client.PostAsJsonAsync("/api/auth/telegram", SignedTelegram(id));

        await AssertOkAsync(response);
        string userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.Users.SingleAsync(item => item.TelegramId == id.ToString());
            userId = user.Id;
        }

        (await AccountCreatedAsync(userId)).Should().BeEmpty();
    }

    private static async Task AssertOkAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.OK, body);
    }

    private async Task<HttpResponseMessage> PostGoogleAsync(string email)
    {
        return await _client.PostAsJsonAsync("/api/auth/google/one-tap", new GoogleOneTapRequest
        {
            Credential = "dev-google:" + email
        });
    }

    private async Task CreateLocalUserAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var created = await users.CreateAsync(new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            AuthMethod = "Local",
            DisplayName = "Existing Officer"
        });
        created.Succeeded.Should().BeTrue(string.Join(", ", created.Errors.Select(error => error.Description)));
    }

    private async Task AssertCreatedAsync(string email, string provider)
    {
        string userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = await users.FindByEmailAsync(email);
            user.Should().NotBeNull();
            userId = user!.Id;
        }

        var rows = await AccountCreatedAsync(userId);
        rows.Should().ContainSingle();
        rows[0].Details.Should().Be("Account created via " + provider);
        rows[0].Email.Should().Be(email);
        rows[0].UserId.Should().Be(userId);
        rows[0].Details.Should().NotContain(email);
        rows[0].Details.Should().NotContain("@");

        var login = await OAuthLoginAsync(userId);
        login.Details.Should().NotContain(email);
        login.Details.Should().NotContain("@");
    }

    private async Task AssertNoAccountCreatedAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = await users.FindByEmailAsync(email);
        user.Should().NotBeNull();
        var context = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        var rows = await context.SecurityAuditLogs
            .Where(log => log.UserId == user!.Id && log.EventType == SecurityEventType.AccountCreated)
            .ToListAsync();
        rows.Should().BeEmpty();
    }

    private async Task<List<SecurityAuditLog>> AccountCreatedAsync(string userId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        return await context.SecurityAuditLogs
            .Where(log => log.UserId == userId && log.EventType == SecurityEventType.AccountCreated)
            .ToListAsync();
    }

    private async Task<SecurityAuditLog> OAuthLoginAsync(string userId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        return await context.SecurityAuditLogs
            .SingleAsync(log => log.UserId == userId && log.EventType == SecurityEventType.OAuthLoginSuccess);
    }

    private static string UniqueEmail(string provider) => $"{provider}-{Guid.NewGuid():N}@tallyj.test";

    private static long NextTelegramId() => Random.Shared.NextInt64(1, 1_000_000_000_000);

    private static TelegramLoginRequest SignedTelegram(long id)
    {
        var request = new TelegramLoginRequest
        {
            Id = id,
            FirstName = "Teller",
            LastName = "Example",
            AuthDate = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        };
        request.Hash = TelegramHash(request, IdpAccountAuditFactory.TelegramBotToken);
        return request;
    }

    private static string TelegramHash(TelegramLoginRequest request, string botToken)
    {
        var fields = new SortedDictionary<string, string>
        {
            ["auth_date"] = request.AuthDate.ToString(),
            ["first_name"] = request.FirstName,
            ["id"] = request.Id.ToString(),
            ["last_name"] = request.LastName!
        };
        var dataCheckString = string.Join("\n", fields.Select(pair => pair.Key + "=" + pair.Value));
        var secretKey = SHA256.HashData(Encoding.UTF8.GetBytes(botToken));
        var computed = HMACSHA256.HashData(secretKey, Encoding.UTF8.GetBytes(dataCheckString));
        return Convert.ToHexString(computed).ToLowerInvariant();
    }
}

public sealed class IdpAccountAuditFactory : CustomWebApplicationFactory
{
    public const string TelegramBotToken = "test-telegram-bot-token";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SignIn:Officers:Telegram"] = "true",
                ["Telegram:BotToken"] = TelegramBotToken,
                ["ClientEnv:telegramBotUsername"] = "tallyj_test_bot"
            });
        });
        builder.ConfigureServices(services =>
        {
            services.AddHttpClient("Facebook")
                .ConfigurePrimaryHttpMessageHandler(() => new IdpProfileStubHandler());
            services.AddHttpClient("Kakao")
                .ConfigurePrimaryHttpMessageHandler(() => new IdpProfileStubHandler());
        });
    }

    /// <summary>
    /// Returns a profile whose email is the bearer token, so each test can name its account
    /// without calling Facebook or Kakao.
    /// </summary>
    private sealed class IdpProfileStubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var token = request.Headers.Authorization?.Parameter ?? "";
            var path = request.RequestUri?.AbsolutePath ?? "";
            var id = StableId(token);
            string json = path.Contains("user/me", StringComparison.Ordinal)
                ? JsonSerializer.Serialize(new
                {
                    id,
                    kakao_account = new
                    {
                        email = token,
                        profile = new { nickname = "Kakao Officer" }
                    }
                })
                : JsonSerializer.Serialize(new
                {
                    id = "fb-" + id,
                    email = token,
                    name = "Facebook Officer"
                });

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(response);
        }

        private static long StableId(string value)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
            var id = BitConverter.ToInt64(hash, 0) & long.MaxValue;
            return id == 0 ? 1 : id;
        }
    }
}
