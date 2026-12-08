using System.Net;
using Backend.Services;

namespace Backend.Middleware;

/// <summary>
/// Paths that can be answered before SQL migrate/seed finishes.
/// </summary>
public static class StartupPaths
{
    public static bool IsHealth(PathString path) =>
        path.StartsWithSegments("/api/public/health");

    public static bool IsSignInCapabilities(PathString path) =>
        path.StartsWithSegments("/api/auth/sign-in-capabilities");

    public static bool IsVersion(PathString path) =>
        path.StartsWithSegments("/api/version");

    /// <summary>
    /// GET probes the login page, the platform health check, and build identity
    /// need while SQL is still starting.
    /// </summary>
    public static bool IsEarlyProbe(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method))
        {
            return false;
        }

        return IsHealth(request.Path) || IsSignInCapabilities(request.Path) || IsVersion(request.Path);
    }

    public static bool NeedsDatabase(PathString path) =>
        path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs");
}

/// <summary>
/// While migrate/seed is still running, database routes return 503. Static files,
/// the SPA shell, sign-in capabilities, the health probe, and /api/version continue.
/// </summary>
public class StartupReadinessMiddleware
{
    private readonly RequestDelegate _next;
    private readonly StartupReadiness _readiness;

    public StartupReadinessMiddleware(RequestDelegate next, StartupReadiness readiness)
    {
        _next = next;
        _readiness = readiness;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (_readiness.IsReady ||
            StartupPaths.IsEarlyProbe(context.Request) ||
            !StartupPaths.NeedsDatabase(context.Request.Path))
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
        context.Response.Headers.RetryAfter = "5";
        await context.Response.WriteAsJsonAsync(new
        {
            success = false,
            message = "Service is starting",
            data = new
            {
                status = "starting",
                startedAt = _readiness.StartedAt
            }
        });
    }
}
