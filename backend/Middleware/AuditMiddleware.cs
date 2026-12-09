using System.Diagnostics;
using System.Security.Claims;
using Backend;
using Backend.DTOs.Security;
using Backend.Helpers;
using Backend.Services;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Backend.Middleware;

/// <summary>
/// Middleware that records successful mutating API calls into <see cref="ISecurityAuditService"/>.
/// The row is written after the response is sent. Auth paths that already emit
/// typed security events are skipped to avoid duplicates.
/// </summary>
public class AuditMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<AuditMiddleware> _logger;

    public AuditMiddleware(RequestDelegate next, ILogger<AuditMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context, IServiceScopeFactory scopeFactory)
    {
        var shouldLog = ShouldLogRequest(context);
        await _next(context);

        if (!shouldLog
            || context.Response.StatusCode < 200
            || context.Response.StatusCode >= 300)
        {
            return;
        }

        CreateSecurityAuditLogDto entry;
        try
        {
            entry = CaptureAuditEntry(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create operational audit log entry");
            return;
        }

        // The ballot (or other mutation) is already saved. Write the operational
        // row after the response is sent so the client does not wait on it.
        // A new scope keeps the write off the request DbContext. Failures are
        // logged here; they are not discarded.
        // The matched route template is server-defined. The request path is not
        // logged: it is caller-controlled and would be written into the log line.
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        context.Response.OnCompleted(async () =>
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var audit = scope.ServiceProvider.GetRequiredService<ISecurityAuditService>();
                await audit.LogSecurityEventAsync(entry);
                _logger.LogInformation(
                    "Operational audit write finished in {ElapsedMs} ms for route {Route}",
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    route ?? "(unmatched)");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to create operational audit log entry");
            }
        });
    }

    private static bool ShouldLogRequest(HttpContext context)
    {
        var path = context.Request.Path.Value?.ToLowerInvariant() ?? "";
        var method = context.Request.Method.ToUpperInvariant();

        // Skip infra, hubs, and routes that already write typed SecurityAuditLogs.
        // Accept-all writes its own operational row (who / when / counts); a
        // generic POST path log would be a second, incomplete success record.
        if (path.StartsWith("/api/auth") ||
            path.StartsWith("/api/account") ||
            path.StartsWith("/api/audit-logs") ||
            path.StartsWith("/api/security-audit-logs") ||
            path.Contains("/online-ballots/accept-all") ||
            path.StartsWith("/swagger") ||
            path.StartsWith("/hubs") ||
            path.StartsWith("/health"))
        {
            return false;
        }

        return method is "POST" or "PUT" or "DELETE" or "PATCH";
    }

    private static CreateSecurityAuditLogDto CaptureAuditEntry(HttpContext context)
    {
        var userId = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? context.User.FindFirst("sub")?.Value;

        Guid? electionGuid = null;
        var electionGuidClaim = context.User.FindFirst("ElectionGuid")?.Value;
        if (electionGuidClaim != null && Guid.TryParse(electionGuidClaim, out var eg))
        {
            electionGuid = eg;
        }

        if (!electionGuid.HasValue &&
            context.Request.RouteValues.TryGetValue("electionGuid", out var routeElectionGuid) &&
            Guid.TryParse(routeElectionGuid?.ToString(), out var parsedElectionGuid))
        {
            electionGuid = parsedElectionGuid;
        }

        var computerCode = context.Request.Headers["X-Computer-Code"].FirstOrDefault();
        var metadata = new Dictionary<string, string>();
        if (!string.IsNullOrWhiteSpace(computerCode))
        {
            metadata["computerCode"] = computerCode;
        }

        if (context.Request.RouteValues.TryGetValue("locationGuid", out var routeLocationGuid) &&
            Guid.TryParse(routeLocationGuid?.ToString(), out var locationGuid))
        {
            metadata["locationGuid"] = locationGuid.ToString();
        }

        var details = $"{context.Request.Method} {context.Request.Path}{context.Request.QueryString}";
        var ipAddress = context.GetClientIpAddress();
        var userAgent = context.Request.Headers.UserAgent.FirstOrDefault();

        return new CreateSecurityAuditLogDto
        {
            EventType = SecurityEventType.OperationalActivity,
            UserId = userId,
            ElectionGuid = electionGuid,
            IpAddress = ipAddress,
            UserAgent = userAgent,
            Details = details,
            Severity = SecurityEventSeverity.Info,
            Metadata = metadata.Count > 0 ? metadata : null
        };
    }
}
