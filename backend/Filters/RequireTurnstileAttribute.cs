using Backend;
using Backend.DTOs.Security;
using Backend.Helpers;
using Backend.Services;
using Backend.Services.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Backend.Filters;

/// <summary>
/// Server-side Turnstile gate. When both keys are configured, a missing or
/// rejected token ends the request before the action sends a message or writes a row.
/// The visitor sees one phrase key. The audit row records the reason.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireTurnstileAttribute : Attribute, IFilterFactory, IOrderedFilter
{
    public RequireTurnstileAttribute(string action)
    {
        ActionName = action;
    }

    public string ActionName { get; }

    /// <summary>
    /// Run before other action filters so a bad token never reaches the send.
    /// </summary>
    public int Order => -1000;

    public bool IsReusable => false;

    public IFilterMetadata CreateInstance(IServiceProvider serviceProvider)
    {
        return new TurnstileActionFilter(
            serviceProvider.GetRequiredService<ITurnstileVerifier>(),
            serviceProvider.GetRequiredService<ISecurityAuditService>(),
            ActionName);
    }
}

public sealed class TurnstileActionFilter : IAsyncActionFilter, IOrderedFilter
{
    private readonly ITurnstileVerifier _verifier;
    private readonly ISecurityAuditService _audit;
    private readonly string _action;

    public TurnstileActionFilter(
        ITurnstileVerifier verifier,
        ISecurityAuditService audit,
        string action)
    {
        _verifier = verifier;
        _audit = audit;
        _action = action;
    }

    public int Order => -1000;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var token = http.Request.Headers[TurnstileVerifier.ResponseHeader].ToString();
        var verification = await _verifier.VerifyAsync(
            token,
            http.GetClientIpAddress(),
            _action,
            http.RequestAborted);

        if (verification.Reason == "bypassed")
        {
            await _audit.LogSecurityEventAsync(new CreateSecurityAuditLogDto
            {
                EventType = SecurityEventType.TurnstileBypassed,
                IpAddress = Trim(http.GetClientIpAddress(), 45),
                UserAgent = Trim(http.Request.Headers.UserAgent.ToString(), 500),
                Details = Trim(
                    $"Turnstile bypassed for {_action} because siteverify was unreachable",
                    2000),
                IsSuspicious = false,
                Severity = SecurityEventSeverity.Warning
            });
        }

        if (verification.Allowed)
        {
            await next();
            return;
        }

        var codes = verification.ErrorCodes.Count == 0
            ? ""
            : " (" + string.Join(",", verification.ErrorCodes) + ")";
        var host = string.IsNullOrWhiteSpace(verification.Hostname)
            ? ""
            : " host " + verification.Hostname;
        var details = Trim($"Turnstile {verification.Reason} for {_action}{codes}{host}", 2000);
        var userAgent = http.Request.Headers.UserAgent.ToString();

        await _audit.LogSecurityEventAsync(new CreateSecurityAuditLogDto
        {
            EventType = SecurityEventType.TurnstileRejected,
            IpAddress = Trim(http.GetClientIpAddress(), 45),
            UserAgent = Trim(userAgent, 500),
            Details = details,
            IsSuspicious = verification.Reason is "missing" or "rejected",
            Severity = SecurityEventSeverity.Warning
        });

        context.Result = new BadRequestObjectResult(new { error = TurnstileVerifier.FailureKey });
    }

    private static string Trim(string? value, int max)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "";
        }

        return value.Length <= max ? value : value[..max];
    }
}
