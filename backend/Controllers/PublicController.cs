using Backend.DTOs.Public;
using Backend.Helpers;
using Backend.Models;
using Backend.Services;
using Backend.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

/// <summary>
/// Controller for anonymous public discovery (guest teller join list), system health,
/// and the Twilio SMS status callback (v3 Public/SmsStatus).
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class PublicController(
    IPublicService publicService,
    ITwilioSmsStatusService twilioSmsStatusService,
    IConfiguration configuration,
    ILogger<PublicController> logger) : ControllerBase
{
    private readonly IPublicService _publicService = publicService;
    private readonly ITwilioSmsStatusService _twilioSmsStatusService = twilioSmsStatusService;
    private readonly IConfiguration _configuration = configuration;
    private readonly ILogger<PublicController> _logger = logger;

    /// <summary>
    /// Gets public home page data including system information.
    /// </summary>
    /// <returns>Public home page information.</returns>
    [HttpGet("home")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<PublicHomeDto>>> GetPublicHome()
    {
        var homeData = await _publicService.GetPublicHomeDataAsync();
        return Ok(ApiResponse<PublicHomeDto>.SuccessResponse(homeData, "Welcome to TallyJ 4"));
    }

    /// <summary>
    /// Gets elections currently open for guest teller join.
    /// </summary>
    /// <returns>A list of available elections.</returns>
    [HttpGet("elections")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<List<AvailableElectionDto>>>> GetAvailableElections()
    {
        var elections = await _publicService.GetAvailableElectionsAsync();
        return Ok(ApiResponse<List<AvailableElectionDto>>.SuccessResponse(
            elections,
            $"Found {elections.Count} available election(s)"));
    }

    /// <summary>
    /// Health check. 200 after migrate/seed, 503 while that work is still running.
    /// <c>data.startedAt</c> is when this process started, so a deploy can tell the
    /// new process from the one it replaced. <c>waitSeconds</c> (0–180) holds the
    /// response open until ready, and only for a loopback caller (IIS warmup).
    /// A public health check is answered immediately.
    /// The probe is excluded from HTTPS redirection.
    /// </summary>
    [HttpGet("health")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<object>>> HealthCheck(
        [FromServices] StartupReadiness readiness,
        CancellationToken cancellationToken)
    {
        var waitSeconds = 0;
        if (StartupReadiness.AllowWait(HttpContext.Connection.RemoteIpAddress) &&
            int.TryParse(Request.Query["waitSeconds"], out var parsed))
        {
            waitSeconds = parsed;
        }

        var ready = await readiness.WaitUntilReadyAsync(
            StartupReadiness.ClampWait(waitSeconds),
            cancellationToken);
        var payload = new
        {
            status = ready ? "healthy" : "starting",
            timestamp = DateTime.UtcNow,
            startedAt = readiness.StartedAt,
            service = "TallyJ 4 API"
        };

        if (!ready)
        {
            Response.Headers.RetryAfter = "5";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ApiResponse<object>
            {
                Success = false,
                Message = "Service is starting",
                Data = payload
            });
        }

        return Ok(ApiResponse<object>.SuccessResponse(payload, "Service is running"));
    }

    /// <summary>
    /// Twilio message status callback (v3 <c>Public/SmsStatus</c>). Requires a valid
    /// <c>X-Twilio-Signature</c> for <c>Twilio:AuthToken</c>. Updates SmsLog when a
    /// row exists for the SID (MessageSid / SmsSid / CallSid), auto-learns
    /// <c>OnlineVoter.SmsStatus</c> on selected terminal failures, and sets that
    /// P-row status to <c>OK</c> on SMS <c>delivered</c> / voice <c>completed</c>
    /// when the SID already has a log row. Does not insert a log or OnlineVoter
    /// row. Invalid signature is 403. Success is 204. Neither leaks whether a
    /// voter row exists.
    /// </summary>
    [HttpPost("smsStatus")]
    [AllowAnonymous]
    [Consumes("application/x-www-form-urlencoded")]
    public async Task<IActionResult> SmsStatus([FromForm] TwilioSmsStatusCallbackDto dto)
    {
        if (!TwilioRequestSignature.IsValid(_configuration["Twilio:AuthToken"], Request))
        {
            _logger.LogWarning("{Method}: invalid signature", nameof(SmsStatus));
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        await _twilioSmsStatusService.ProcessCallbackAsync(
            dto.Sid,
            dto.Status,
            dto.To,
            dto.ErrorCode);
        return NoContent();
    }
}
