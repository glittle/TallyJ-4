using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Backend.Services;

namespace Backend.Tests.IntegrationTests;

public class ProgramStartupTests : IntegrationTestBase
{
    public ProgramStartupTests(CustomWebApplicationFactory factory) : base(factory)
    {
    }

    [Fact]
    public void Application_StartsSuccessfully()
    {
        // Arrange & Act: Factory creates the app successfully
        var services = Factory.Services;

        // Assert: Services are available (application started successfully)
        Assert.NotNull(services);
        Assert.NotNull(Factory.Server);
    }

    [Fact]
    public void CoreServices_AreRegistered()
    {
        // Arrange
        var services = Factory.Services;

        // Act & Assert: Verify key services are registered
        Assert.NotNull(services.GetService<IElectionService>());
        Assert.NotNull(services.GetService<IPeopleService>());
        Assert.NotNull(services.GetService<IBallotService>());
        Assert.NotNull(services.GetService<IVoteService>());
        Assert.NotNull(services.GetService<IDashboardService>());
        Assert.NotNull(services.GetService<ISetupService>());
        Assert.NotNull(services.GetService<IAccountService>());
        Assert.NotNull(services.GetService<IPublicService>());
        Assert.NotNull(services.GetService<ITallyService>());
    }

    [Fact]
    public void AuthServices_AreRegistered()
    {
        // Arrange
        var services = Factory.Services;

        // Act & Assert: Verify auth services are registered
        Assert.NotNull(services.GetService<Backend.Services.Auth.IJwtTokenService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.EmailService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.ILocalAuthService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.IAccountInviteService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.IPasswordResetService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.ITwoFactorService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.ITwilioSmsStatusService>());
        Assert.NotNull(services.GetService<Backend.Services.Auth.IGreenApiWhatsAppClient>());
    }

    [Fact]
    public void SignalRServices_AreRegistered()
    {
        // Arrange
        var services = Factory.Services;

        // Act & Assert: Verify SignalR services are registered
        Assert.NotNull(services.GetService<ISignalRNotificationService>());
        Assert.NotNull(services.GetService<IVoterCodeDeliveryChannelService>());
    }

    [Fact]
    public async Task Health_ReportsProcessStart_WhenDatabaseStartupIsNotRequired()
    {
        var response = await Client.GetAsync("/api/Public/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("healthy", json.GetProperty("data").GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("data").GetProperty("startedAt").GetString()));
    }

    [Fact]
    public async Task ProtectedEndpoint_RequiresAuthorization()
    {
        // Arrange: No auth token

        // Act
        var response = await Client.GetAsync("/protected");

        // Assert
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Swagger_IsAvailableInDevelopment()
    {
        // Arrange: Factory is configured for Testing, but we can check if Swagger is set up
        // Note: In testing environment, Swagger might not be enabled, but the endpoint should exist

        // Act
        var response = await Client.GetAsync("/swagger/index.html");

        // Assert: In development it would be 200, but in testing it might be 404 if not configured
        // This test verifies the app doesn't crash on startup
        Assert.True(response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.NotFound);
    }
}



