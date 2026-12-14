using System.Security.Claims;
using Backend.Authorization;
using Backend.Enumerations;
using Backend.Helpers;
using Backend.DTOs.Elections;
using Backend.DTOs.OnlineVoting;
using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;

namespace Backend.Controllers;

/// <summary>
/// Controller for managing election operations including creation, retrieval, updates, and deletion.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ElectionsController : ControllerBase
{
    private readonly IElectionService _electionService;
    private readonly IElectionAdminService _electionAdminService;
    private readonly IOnlineVotingService _onlineVotingService;
    private readonly ILogger<ElectionsController> _logger;

    /// <summary>
    /// Initializes a new instance of the ElectionsController.
    /// </summary>
    /// <param name="electionService">The election service for election operations.</param>
    /// <param name="electionAdminService">Owners and co-admins for one election.</param>
    /// <param name="onlineVotingService">Online ballot submit and Accept-all.</param>
    /// <param name="logger">The logger for recording operations.</param>
    public ElectionsController(
        IElectionService electionService,
        IElectionAdminService electionAdminService,
        IOnlineVotingService onlineVotingService,
        ILogger<ElectionsController> logger)
    {
        _electionService = electionService;
        _electionAdminService = electionAdminService;
        _onlineVotingService = onlineVotingService;
        _logger = logger;
    }

    /// <summary>
    /// Gets a paginated list of elections with optional status filtering.
    /// </summary>
    /// <param name="pageNumber">The page number (starting from 1).</param>
    /// <param name="pageSize">The number of items per page (1-100).</param>
    /// <param name="status">Optional status filter for elections.</param>
    /// <returns>A paginated response containing the elections.</returns>
    [HttpGet("getElections")]
    public async Task<ActionResult<PaginatedResponse<ElectionSummaryDto>>> GetElections(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? status = null)
    {
        if (pageNumber < 1 || pageSize < 1 || pageSize > 100)
        {
            return BadRequest(new { message = "Invalid pagination parameters. PageNumber must be >= 1, PageSize must be between 1 and 100." });
        }

        var result = await _electionService.GetElectionsAsync(pageNumber, pageSize, status);
        return Ok(result);
    }

    /// <summary>
    /// Gets a specific election by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <returns>The election information.</returns>
    [HttpGet("{guid}/election")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> GetElection(Guid guid)
    {
        var refreshPaidChannels = string.Equals(
            Request.Headers[PaidChannelStatus.RefreshHeaderName],
            "1",
            StringComparison.Ordinal);
        var election = await _electionService.GetElectionByGuidAsync(guid, refreshPaidChannels);

        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election));
    }

    /// <summary>
    /// Gets aggregate statistics (voters, ballots, locations) for a specific election by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <returns>The election statistics.</returns>
    [HttpGet("{guid}/stats")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<ActionResult<ApiResponse<ElectionStatsDto>>> GetElectionStats(Guid guid)
    {
        var stats = await _electionService.GetElectionStatsAsync(guid);

        if (stats == null)
        {
            return NotFound(ApiResponse<ElectionStatsDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionStatsDto>.SuccessResponse(stats));
    }

    /// <summary>
    /// Gets lightweight status (identity, stage, voter/ballot counts) for a joined teller.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <returns>The election status information.</returns>
    [HttpGet("{guid}/status")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<ActionResult<ApiResponse<ElectionStatusDto>>> GetElectionStatus(Guid guid)
    {
        var status = await _electionService.GetElectionStatusAsync(guid);

        if (status == null)
        {
            return NotFound(ApiResponse<ElectionStatusDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionStatusDto>.SuccessResponse(status));
    }

    /// <summary>
    /// Gets a summary of a specific election by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <returns>The election summary information.</returns>
    [HttpGet("{guid}/electionSummary")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> GetElectionSummary(Guid guid)
    {
        var election = await _electionService.GetElectionSummaryAsync(guid);

        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election));
    }

    /// <summary>
    /// Creates a new election.
    /// </summary>
    /// <param name="createDto">The election creation data.</param>
    /// <returns>The created election information.</returns>
    [HttpPost("createElection")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> CreateElection(CreateElectionDto createDto)
    {
        ElectionDto election;
        try
        {
            election = await _electionService.CreateElectionAsync(createDto);
        }
        catch (OwnerRestrictedException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OnlineVotingUnavailableException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }

        return CreatedAtAction(
            nameof(GetElection),
            new { guid = election.ElectionGuid },
            ApiResponse<ElectionDto>.SuccessResponse(election, "Election created successfully"));
    }

    /// <summary>
    /// Duplicates an owned election into a new test copy (people, locations, settings).
    /// </summary>
    /// <param name="guid">The GUID of the election to copy.</param>
    /// <param name="dto">Optional name for the copy.</param>
    /// <returns>The new test election.</returns>
    [HttpPost("{guid}/duplicateElection")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> DuplicateElection(
        Guid guid,
        [FromBody] DuplicateElectionDto? dto)
    {
        var result = await _electionService.DuplicateElectionAsync(guid, dto ?? new DuplicateElectionDto());

        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        if (result.IsForbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<ElectionDto>.ErrorResponse("Not authorized to duplicate this election"));
        }

        var message = result.Warning ?? "Election duplicated successfully";
        return CreatedAtAction(
            nameof(GetElection),
            new { guid = result.Election!.ElectionGuid },
            ApiResponse<ElectionDto>.SuccessResponse(result.Election, message));
    }

    /// <summary>
    /// Clears the shared-passcode guest teller lockout. Owners and admins only.
    /// </summary>
    /// <param name="guid">The election whose lockout is cleared.</param>
    /// <returns>The election, with no active lockout.</returns>
    [HttpPost("{guid}/teller-login-unlock")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> UnlockTellerLogin(Guid guid)
    {
        var election = await _electionService.UnlockTellerLoginAsync(guid);
        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election, "Guest teller login unlocked"));
    }

    /// <summary>
    /// Resets runtime data on a ShowAsTest election. Refuses live elections.
    /// </summary>
    /// <param name="guid">The GUID of the election to reset.</param>
    /// <returns>The election after reset, or not found / forbidden / bad request.</returns>
    [HttpPost("{guid}/resetElection")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> ResetElection(Guid guid)
    {
        var result = await _electionService.ResetElectionAsync(guid);

        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        if (result.IsForbidden)
        {
            return StatusCode(StatusCodes.Status403Forbidden,
                ApiResponse<ElectionDto>.ErrorResponse("Not authorized to reset this election"));
        }

        if (result.IsNotTest)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse("Only test elections can be reset"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(result.Election!, "Election reset successfully"));
    }

    /// <summary>
    /// Updates an existing election.
    /// </summary>
    /// <param name="guid">The GUID of the election to update.</param>
    /// <param name="updateDto">The updated election data.</param>
    /// <returns>The updated election information.</returns>
    [HttpPut("{guid}/updateElection")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> UpdateElection(Guid guid, UpdateElectionDto updateDto)
    {
        ElectionDto? election;
        try
        {
            election = await _electionService.UpdateElectionAsync(guid, updateDto);
        }
        catch (OnlineVotingSuspendedException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OwnerRestrictedException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OnlineVotingUnavailableException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }

        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election, "Election updated successfully"));
    }

    /// <summary>
    /// Changes the stage of an existing election.
    /// </summary>
    /// <param name="guid">The GUID of the election to update.</param>
    /// <param name="dto">The new election stage.</param>
    /// <returns>The updated election information.</returns>
    [HttpPut("{guid}/stage")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> ChangeElectionStage(Guid guid, ChangeElectionStageDto dto)
    {
        if (!Enum.IsDefined(typeof(ElectionStage), dto.ElectionStage))
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(
                ElectionStageMessageKeys.InvalidStage));
        }

        var result = await _electionService.ChangeElectionStageAsync(guid, dto);

        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse(
                ElectionStageMessageKeys.NotFound));
        }

        if (result.RequiresConfirmation)
        {
            return Conflict(ApiResponse<ElectionDto>.ErrorResponse(
                result.ConfirmationReason ?? ElectionStageMessageKeys.ConfirmLeaveFinalized));
        }

        if (result.ErrorMessage != null)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(result.ErrorMessage));
        }

        _logger.LogInformation(
            "Election {ElectionGuid} stage changed to {Stage} via API",
            guid,
            dto.ElectionStage);

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(result.Election!, "Election stage changed successfully"));
    }

    /// <summary>
    /// Toggles teller access for an election.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <param name="dto">The toggle request containing the desired open/closed state.</param>
    /// <returns>The updated election information.</returns>
    [HttpPut("{guid}/teller-access")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> ToggleTellerAccess(Guid guid, ToggleTellerAccessDto dto)
    {
        var election = await _electionService.ToggleTellerAccessAsync(guid, dto.IsOpen);

        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election, dto.IsOpen ? "Teller access opened" : "Teller access closed"));
    }

    /// <summary>
    /// Updates only the online voting open/close window for an election.
    /// </summary>
    /// <param name="guid">The GUID of the election.</param>
    /// <param name="dto">The open and close times.</param>
    /// <returns>The updated election information.</returns>
    [HttpPut("{guid}/online-voting-window")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<ApiResponse<ElectionDto>>> UpdateOnlineVotingWindow(
        Guid guid,
        UpdateOnlineVotingWindowDto dto)
    {
        ElectionDto? election;
        try
        {
            election = await _electionService.UpdateOnlineVotingWindowAsync(guid, dto);
        }
        catch (OnlineVotingSuspendedException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OwnerRestrictedException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OnlineVotingUnavailableException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }
        catch (OnlineVotingDisabledException ex)
        {
            return BadRequest(ApiResponse<ElectionDto>.ErrorResponse(ex.Message));
        }

        if (election == null)
        {
            return NotFound(ApiResponse<ElectionDto>.ErrorResponse("Election not found"));
        }

        return Ok(ApiResponse<ElectionDto>.SuccessResponse(election, "Online voting window updated"));
    }

    /// <summary>
    /// Counts of pending vs already processed online ballots, for the Accept-all confirmation.
    /// The online voting window may stay open. This does not accept anything.
    /// </summary>
    [HttpGet("{guid}/online-ballots/accept-all-summary")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<AcceptAllOnlineBallotsSummaryDto>> GetAcceptAllOnlineBallotsSummary(Guid guid)
    {
        var summary = await _onlineVotingService.GetAcceptAllSummaryAsync(guid);
        if (summary == null)
        {
            return NotFound(new { message = "Election not found" });
        }

        return Ok(summary);
    }

    /// <summary>
    /// Accepts current pending (<c>Submitted</c> and already-<c>Processing</c>)
    /// online ballots into regular ballots. The online voting window may stay
    /// open. Each run only accepts what is pending at that moment. Concurrent
    /// Accept-all for the same election is rejected. Acceptance is not
    /// reversible: online vote content is wiped and is not linked to the
    /// regular ballot.
    /// </summary>
    [HttpPost("{guid}/online-ballots/accept-all")]
    [Authorize(Policy = "FullTellerAccess")]
    public async Task<ActionResult<AcceptAllOnlineBallotsResultDto>> AcceptAllOnlineBallots(Guid guid)
    {
        var acceptedByUserId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value;
        var result = await _onlineVotingService.AcceptAllPendingAsync(guid, acceptedByUserId);
        if (result.AlreadyInProgress)
        {
            return Conflict(result);
        }

        if (!result.Success)
        {
            return BadRequest(result);
        }

        return Ok(result);
    }

    /// <summary>
    /// Deletes an election by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the election to delete.</param>
    /// <returns>No content if successful, or not found if the election doesn't exist.</returns>
    [HttpDelete("{guid}/deleteElection")]
    [Authorize(Policy = "ElectionAccess")]
    public async Task<IActionResult> DeleteElection(Guid guid)
    {
        var success = await _electionService.DeleteElectionAsync(guid);

        if (!success)
        {
            return NotFound(ApiResponse<object>.ErrorResponse("Election not found"));
        }

        return NoContent();
    }

    /// <summary>
    /// Lists the owners and co-admins of an election.
    /// </summary>
    /// <param name="guid">The election.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpGet("{guid}/admins")]
    [Authorize(Policy = ElectionAccessPolicies.FullTellerAccess)]
    public async Task<ActionResult<ApiResponse<List<ElectionAdminDto>>>> ListAdmins(
        Guid guid,
        CancellationToken cancellationToken)
    {
        var result = await _electionAdminService.ListAsync(guid, User, cancellationToken);
        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<List<ElectionAdminDto>>.ErrorResponse("Election not found"));
        }

        if (result.IsForbidden)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponse<List<ElectionAdminDto>>.ErrorResponse(ElectionAdminMessages.Forbidden));
        }

        return Ok(ApiResponse<List<ElectionAdminDto>>.SuccessResponse(result.Admins.ToList()));
    }

    /// <summary>
    /// Adds a co-admin by the email of an existing officer account whose email is confirmed.
    /// Adding someone who is already an owner or admin does not create a second row.
    /// </summary>
    /// <param name="guid">The election.</param>
    /// <param name="dto">The account email.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpPost("{guid}/admins")]
    [Authorize(Policy = ElectionAccessPolicies.FullTellerAccess)]
    public async Task<ActionResult<ApiResponse<ElectionAdminDto>>> AddAdmin(
        Guid guid,
        AddElectionAdminDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _electionAdminService.AddAsync(guid, dto.Email, User, cancellationToken);
        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<ElectionAdminDto>.ErrorResponse("Election not found"));
        }

        if (result.IsForbidden)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponse<ElectionAdminDto>.ErrorResponse(ElectionAdminMessages.Forbidden));
        }

        if (result.IsNoAccount)
        {
            return BadRequest(ApiResponse<ElectionAdminDto>.ErrorResponse(ElectionAdminMessages.NoAccount));
        }

        if (result.IsEmailNotConfirmed)
        {
            return BadRequest(ApiResponse<ElectionAdminDto>.ErrorResponse(
                ElectionAdminMessages.EmailNotConfirmed));
        }

        var message = result.AlreadyAdmin
            ? ElectionAdminMessages.AlreadyAdmin
            : ElectionAdminMessages.Added;
        return Ok(ApiResponse<ElectionAdminDto>.SuccessResponse(result.Admin!, message));
    }

    /// <summary>
    /// Removes a co-admin. An owner row cannot be removed, and the last owner or admin stays.
    /// </summary>
    /// <param name="guid">The election.</param>
    /// <param name="userId">The officer account to remove.</param>
    /// <param name="cancellationToken">Request cancellation.</param>
    [HttpDelete("{guid}/admins/{userId}")]
    [Authorize(Policy = ElectionAccessPolicies.FullTellerAccess)]
    public async Task<ActionResult<ApiResponse<object>>> RemoveAdmin(
        Guid guid,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var result = await _electionAdminService.RemoveAsync(guid, userId, User, cancellationToken);
        if (result.IsNotFound)
        {
            return NotFound(ApiResponse<object>.ErrorResponse("Election not found"));
        }

        if (result.IsForbidden)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                ApiResponse<object>.ErrorResponse(ElectionAdminMessages.Forbidden));
        }

        if (result.IsOwner)
        {
            return BadRequest(ApiResponse<object>.ErrorResponse(ElectionAdminMessages.OwnerCannotBeRemoved));
        }

        if (result.IsLastOwner)
        {
            return BadRequest(ApiResponse<object>.ErrorResponse(ElectionAdminMessages.LastOwner));
        }

        if (result.IsNotAnAdmin)
        {
            return BadRequest(ApiResponse<object>.ErrorResponse(ElectionAdminMessages.NotAnAdmin));
        }

        return Ok(ApiResponse<object>.SuccessResponse(new { }, ElectionAdminMessages.Removed));
    }
}



