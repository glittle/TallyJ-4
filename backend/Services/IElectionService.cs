using Backend.Enumerations;
using Backend.DTOs.Elections;
using Backend.Models;

namespace Backend.Services;

/// <summary>
/// Service interface for managing election operations including creation, retrieval, updates, and deletion.
/// Provides functionality to handle elections with pagination and status filtering.
/// </summary>
public interface IElectionService
{
    /// <summary>
    /// Retrieves elections with pagination and optional status filtering.
    /// </summary>
    /// <param name="pageNumber">The page number to retrieve (1-based).</param>
    /// <param name="pageSize">The number of elections per page.</param>
    /// <param name="status">Optional status filter for elections.</param>
    /// <returns>A paginated response containing election summary data.</returns>
    Task<PaginatedResponse<ElectionSummaryDto>> GetElectionsAsync(int pageNumber = 1, int pageSize = 10, string? status = null);

    /// <summary>
    /// Retrieves a specific election by its unique identifier.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>The election data, or null if not found.</returns>
    Task<ElectionDto?> GetElectionByGuidAsync(Guid electionGuid);

    /// <summary>
    /// Same election as <see cref="GetElectionByGuidAsync(Guid)"/>.
    /// When <paramref name="refreshPaidChannels"/> is true, paid-channel fields
    /// are loaded again instead of the few-second cache.
    /// </summary>
    Task<ElectionDto?> GetElectionByGuidAsync(Guid electionGuid, bool refreshPaidChannels);

    /// <summary>
    /// Retrieves aggregate voter, ballot, and location counts for an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>The election stats, or null if the election was not found.</returns>
    Task<ElectionStatsDto?> GetElectionStatsAsync(Guid electionGuid);

    /// <summary>
    /// Retrieves lightweight election status (identity, stage, and aggregate counts)
    /// for joined full or guest tellers.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>The election status, or null if the election was not found.</returns>
    Task<ElectionStatusDto?> GetElectionStatusAsync(Guid electionGuid);

    /// <summary>
    /// Creates a new election with the provided data.
    /// </summary>
    /// <param name="createDto">The election creation data.</param>
    /// <returns>The created election data.</returns>
    Task<ElectionDto> CreateElectionAsync(CreateElectionDto createDto);

    /// <summary>
    /// Duplicates an owned election into a new test copy (people, locations, and settings).
    /// Does not copy ballots, results, computers, tellers, online votes, SMS logs, or analysis.
    /// </summary>
    /// <param name="sourceElectionGuid">The election to copy.</param>
    /// <param name="dto">Optional name for the copy.</param>
    /// <returns>The new election, or not-found / forbidden.</returns>
    Task<DuplicateElectionResult> DuplicateElectionAsync(Guid sourceElectionGuid, DuplicateElectionDto dto);

    /// <summary>
    /// Resets runtime data on a ShowAsTest election so it can be practiced again.
    /// Refuses when ShowAsTest is false or null. Does not delete people, locations,
    /// settings, ShowAsTest, or ownership.
    /// </summary>
    /// <param name="electionGuid">The election to reset.</param>
    /// <returns>The updated election, or not-found / forbidden / not-test.</returns>
    Task<ResetElectionResult> ResetElectionAsync(Guid electionGuid);

    /// <summary>
    /// Updates an existing election with the provided data.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to update.</param>
    /// <param name="updateDto">The updated election data.</param>
    /// <returns>The updated election data, or null if the election was not found.</returns>
    Task<ElectionDto?> UpdateElectionAsync(Guid electionGuid, UpdateElectionDto updateDto);

    /// <summary>
    /// Clears the shared-passcode guest teller lockout for an election.
    /// </summary>
    /// <param name="electionGuid">The election whose lockout row is reset.</param>
    /// <returns>The election, or null if it does not exist.</returns>
    Task<ElectionDto?> UnlockTellerLoginAsync(Guid electionGuid);

    /// <summary>
    /// Changes the stage of an existing election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to update.</param>
    /// <param name="dto">The requested stage and optional confirmation flags.</param>
    /// <returns>The stage change result (success, not found, invalid transition, or confirmation required).</returns>
    Task<ChangeElectionStageResult> ChangeElectionStageAsync(Guid electionGuid, ChangeElectionStageDto dto);

    /// <summary>
    /// Deletes an election by its unique identifier.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to delete.</param>
    /// <returns>True if the election was successfully deleted, false otherwise.</returns>
    Task<bool> DeleteElectionAsync(Guid electionGuid);

    /// <summary>
    /// Same payload as <see cref="GetElectionByGuidAsync"/>. Not a reduced summary.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>The election, or null if not found.</returns>
    Task<ElectionDto?> GetElectionSummaryAsync(Guid electionGuid);

    /// <summary>
    /// Toggles teller access for an election by setting or clearing the ListedForPublicAsOf timestamp.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="isOpen">Whether to open or close teller access.</param>
    /// <returns>The updated election data, or null if the election was not found.</returns>
    Task<ElectionDto?> ToggleTellerAccessAsync(Guid electionGuid, bool isOpen);

    /// <summary>
    /// Updates only the online voting open/close window for an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="dto">The open and close times (null clears a bound).</param>
    /// <returns>The updated election data, or null if the election was not found.</returns>
    Task<ElectionDto?> UpdateOnlineVotingWindowAsync(Guid electionGuid, UpdateOnlineVotingWindowDto dto);

    /// <summary>
    /// Bool wrapper around <see cref="ToggleTellerAccessAsync"/>. Both set or clear
    /// ListedForPublicAsOf. Closing also tells joined guests to leave.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="isListed">Whether guest tellers may discover and join the election.</param>
    /// <returns>True if the election was found, false otherwise.</returns>
    Task<bool> UpdateElectionListingAsync(Guid electionGuid, bool isListed);
}



