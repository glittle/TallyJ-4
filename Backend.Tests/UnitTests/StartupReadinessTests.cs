using System.Net;
using System.Text.Json;
using Backend.Middleware;
using Backend.Services;
using Microsoft.AspNetCore.Http;

namespace Backend.Tests.UnitTests;

public class StartupReadinessTests
{
    [Fact]
    public async Task NotReady_DatabaseRoutesReturn503_ProbesAndPagesContinue()
    {
        var readiness = new StartupReadiness();
        var middleware = new StartupReadinessMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Items["called"] = true;
            return Task.CompletedTask;
        }, readiness);

        var api = Context("/api/elections");
        await middleware.InvokeAsync(api);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, api.Response.StatusCode);
        Assert.Equal("5", api.Response.Headers.RetryAfter.ToString());
        Assert.False(api.Items.ContainsKey("called"));
        var body = await ReadBody(api);
        Assert.Equal("starting", body.GetProperty("data").GetProperty("status").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("data").GetProperty("startedAt").GetString()));

        var capabilities = Context("/api/Auth/sign-in-capabilities");
        await middleware.InvokeAsync(capabilities);
        Assert.Equal(StatusCodes.Status200OK, capabilities.Response.StatusCode);
        Assert.True(capabilities.Items.ContainsKey("called"));

        var health = Context("/api/Public/health");
        await middleware.InvokeAsync(health);
        Assert.Equal(StatusCodes.Status200OK, health.Response.StatusCode);

        var version = Context("/api/version");
        await middleware.InvokeAsync(version);
        Assert.Equal(StatusCodes.Status200OK, version.Response.StatusCode);
        Assert.True(version.Items.ContainsKey("called"));

        var postProbe = Context("/api/Public/health", HttpMethods.Post);
        await middleware.InvokeAsync(postProbe);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, postProbe.Response.StatusCode);

        var spa = Context("/login");
        await middleware.InvokeAsync(spa);
        Assert.Equal(StatusCodes.Status200OK, spa.Response.StatusCode);

        var hub = Context("/hubs/main");
        await middleware.InvokeAsync(hub);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, hub.Response.StatusCode);

        readiness.MarkReady();
        var after = Context("/api/elections");
        await middleware.InvokeAsync(after);
        Assert.Equal(StatusCodes.Status200OK, after.Response.StatusCode);
        Assert.True(after.Items.ContainsKey("called"));
    }

    [Fact]
    public async Task Version_IsServedWhileDatabaseStartupIsStillRunning()
    {
        var readiness = new StartupReadiness();
        var middleware = new StartupReadinessMiddleware(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Items["called"] = true;
            return Task.CompletedTask;
        }, readiness);

        var version = Context("/api/Version");
        await middleware.InvokeAsync(version);
        Assert.Equal(StatusCodes.Status200OK, version.Response.StatusCode);
        Assert.True(version.Items.ContainsKey("called"));
        Assert.False(readiness.IsReady);

        var post = Context("/api/version", HttpMethods.Post);
        await middleware.InvokeAsync(post);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, post.Response.StatusCode);
        Assert.False(post.Items.ContainsKey("called"));
    }

    [Fact]
    public async Task WaitUntilReady_CompletesWhenMarked_AndTimesOutOtherwise()
    {
        var readiness = new StartupReadiness();
        var waiting = readiness.WaitUntilReadyAsync(TimeSpan.FromSeconds(2), CancellationToken.None);
        Assert.False(waiting.IsCompleted);
        readiness.MarkReady();
        Assert.True(await waiting);

        var already = new StartupReadiness();
        already.MarkReady();
        Assert.True(await already.WaitUntilReadyAsync(TimeSpan.Zero, CancellationToken.None));

        var slow = new StartupReadiness();
        Assert.False(await slow.WaitUntilReadyAsync(TimeSpan.FromMilliseconds(30), CancellationToken.None));
    }

    [Fact]
    public void ClampWait_RejectsNegative_AndCapsAtThreeMinutes()
    {
        Assert.Equal(TimeSpan.Zero, StartupReadiness.ClampWait(-5));
        Assert.Equal(TimeSpan.FromSeconds(12), StartupReadiness.ClampWait(12));
        Assert.Equal(TimeSpan.FromSeconds(StartupReadiness.MaxWaitSeconds), StartupReadiness.ClampWait(9999));
    }

    [Fact]
    public void AllowWait_IsLoopbackOnly()
    {
        Assert.True(StartupReadiness.AllowWait(IPAddress.Loopback));
        Assert.True(StartupReadiness.AllowWait(IPAddress.IPv6Loopback));
        Assert.True(StartupReadiness.AllowWait(IPAddress.Parse("::ffff:127.0.0.1")));
        Assert.False(StartupReadiness.AllowWait(IPAddress.Parse("8.8.8.8")));
        Assert.False(StartupReadiness.AllowWait(null));
    }

    [Fact]
    public void StartupLogTimeout_IsShorterThanTheHttpClientDefault()
    {
        // HttpClient's default is 100 seconds. That used to run before listen.
        Assert.InRange(DatabaseStartupService.StartupLogTimeoutSeconds, 1, 10);
    }

    private static DefaultHttpContext Context(string path, string? method = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Method = method ?? HttpMethods.Get;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<JsonElement> ReadBody(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await JsonSerializer.DeserializeAsync<JsonElement>(context.Response.Body);
    }
}
