using System.Diagnostics;
using Backend.Authorization;
using Backend.DTOs.Ballots;
using Backend.Models;
using Backend.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Backend.Controllers;

/// <summary>
/// Controller for managing ballot operations including creation, retrieval, updates, and deletion.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class BallotsController : ControllerBase
{
    private readonly IBallotService _ballotService;
    private readonly ILogger<BallotsController> _logger;

    /// <summary>
    /// Initializes a new instance of the BallotsController.
    /// </summary>
    /// <param name="ballotService">The ballot service for ballot operations.</param>
    /// <param name="logger">The logger for recording operations.</param>
    public BallotsController(IBallotService ballotService, ILogger<BallotsController> logger)
    {
        _ballotService = ballotService;
        _logger = logger;
    }

    /// <summary>
    /// Gets a paginated list of ballots for the specified election.
    /// </summary>
    /// <param name="electionGuid">The GUID of the election.</param>
    /// <param name="pageNumber">The page number (starting from 1).</param>
    /// <param name="pageSize">The number of items per page (1-200).</param>
    /// <returns>A paginated response containing the ballots.</returns>
    [Authorize(Policy = ElectionAccessPolicies.ElectionAccess)]
    [HttpGet("{electionGuid}/ballots")]
    public async Task<ActionResult<PaginatedResponse<BallotDto>>> GetBallotsByElection(
        Guid electionGuid,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 50)
    {
        if (pageNumber < 1 || pageSize < 1 || pageSize > 200)
        {
            return BadRequest(new { message = "Invalid pagination parameters. PageNumber must be >= 1, PageSize must be between 1 and 200." });
        }

        var result = await _ballotService.GetBallotsByElectionAsync(electionGuid, pageNumber, pageSize);
        return Ok(result);
    }

    /// <summary>
    /// Gets a specific ballot by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the ballot.</param>
    /// <returns>The ballot information.</returns>
    [RequireElectionAccess(ElectionResourceKind.BallotGuid)]
    [HttpGet("{guid}/ballot")]
    public async Task<ActionResult<ApiResponse<BallotDto>>> GetBallot(Guid guid)
    {
        var ballot = await _ballotService.GetBallotByGuidAsync(guid);

        if (ballot == null)
        {
            return NotFound(ApiResponse<BallotDto>.ErrorResponse("Ballot not found"));
        }

        return Ok(ApiResponse<BallotDto>.SuccessResponse(ballot));
    }

    /// <summary>
    /// Creates a new ballot.
    /// </summary>
    /// <param name="createDto">The ballot creation data.</param>
    /// <returns>The created ballot information.</returns>
    [RequireElectionAccess(ElectionResourceKind.BodyElectionGuid, GuestPaperEntry = true)]
    [HttpPost("createBallot")]
    public async Task<ActionResult<ApiResponse<BallotDto>>> CreateBallot(CreateBallotDto createDto)
    {
        try
        {
            var started = Stopwatch.GetTimestamp();
            var ballot = await _ballotService.CreateBallotAsync(createDto);
            var accessMs = HttpContext.Items[RequireElectionAccessFilter.ElapsedMillisecondsItemKey];
            _logger.LogInformation(
                "createBallot election {ElectionGuid} ballot {BallotGuid} action {ActionMs} ms, access {AccessMs} ms",
                createDto.ElectionGuid,
                ballot.BallotGuid,
                (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                accessMs ?? -1);

            return CreatedAtAction(
                nameof(GetBallot),
                new { guid = ballot.BallotGuid },
                ApiResponse<BallotDto>.SuccessResponse(ballot, "Ballot created successfully"));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<BallotDto>.ErrorResponse(ex.Message));
        }
    }

    /// <summary>
    /// Updates an existing ballot.
    /// </summary>
    /// <param name="guid">The GUID of the ballot to update.</param>
    /// <param name="updateDto">The updated ballot data.</param>
    /// <returns>The updated ballot information.</returns>
    [RequireElectionAccess(ElectionResourceKind.BallotGuid, GuestPaperEntry = true)]
    [HttpPut("{guid}/updateBallot")]
    public async Task<ActionResult<ApiResponse<BallotDto>>> UpdateBallot(Guid guid, UpdateBallotDto updateDto)
    {
        try
        {
            var ballot = await _ballotService.UpdateBallotAsync(guid, updateDto);

            if (ballot == null)
            {
                return NotFound(ApiResponse<BallotDto>.ErrorResponse("Ballot not found"));
            }

            return Ok(ApiResponse<BallotDto>.SuccessResponse(ballot, "Ballot updated successfully"));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<BallotDto>.ErrorResponse(ex.Message));
        }
    }

    /// <summary>
    /// Deletes a ballot by its GUID.
    /// </summary>
    /// <param name="guid">The GUID of the ballot to delete.</param>
    /// <returns>No content if successful, or not found if the ballot doesn't exist.</returns>
    [RequireElectionAccess(ElectionResourceKind.BallotGuid, GuestPaperEntry = true)]
    [HttpDelete("{guid}/deleteBallot")]
    public async Task<IActionResult> DeleteBallot(Guid guid)
    {
        try
        {
            var success = await _ballotService.DeleteBallotAsync(guid);

            if (!success)
            {
                return NotFound(ApiResponse<object>.ErrorResponse("Ballot not found"));
            }

            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ApiResponse<object>.ErrorResponse(ex.Message));
        }
    }
}



