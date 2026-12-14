using System.Diagnostics;
using System.Security.Claims;
using Backend.Configuration;
using Backend.Context;
using Backend.Helpers;
using Backend.Entities;
using Backend.Enumerations;
using Backend.DTOs.Elections;
using Backend.DTOs.Security;
using Backend.DTOs.SignalR;
using Backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace Backend.Services;

/// <summary>
/// Service for managing election operations including creation, retrieval, updates, and deletion.
/// Provides functionality to handle elections and their associated data.
/// </summary>
public class ElectionService : IElectionService
{
    private readonly MainDbContext _context;
    private readonly ILogger<ElectionService> _logger;
    private readonly ISignalRNotificationService _signalRNotificationService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ITellerLoginLockoutService? _tellerLoginLockoutService;
    private readonly ISecurityAuditService? _securityAuditService;
    private readonly IPaidChannelStatusService? _paidChannelStatus;
    private readonly IVoterContactReviewer? _voterContactReviewer;
    private readonly IOnlineVotingHost? _onlineVotingHost;
    private readonly int _minimumPasscodeLength;

    /// <summary>
    /// Initializes a new instance of the ElectionService.
    /// </summary>
    public ElectionService(
        MainDbContext context,
        ILogger<ElectionService> logger,
        ISignalRNotificationService signalRNotificationService,
        IHttpContextAccessor httpContextAccessor,
        ITellerLoginLockoutService? tellerLoginLockoutService = null,
        ISecurityAuditService? securityAuditService = null,
        IOptions<TellerLoginProtectionOptions>? tellerLoginProtection = null,
        IPaidChannelStatusService? paidChannelStatus = null,
        IVoterContactReviewer? voterContactReviewer = null,
        IOnlineVotingHost? onlineVotingHost = null)
    {
        _context = context;
        _logger = logger;
        _signalRNotificationService = signalRNotificationService;
        _httpContextAccessor = httpContextAccessor;
        _tellerLoginLockoutService = tellerLoginLockoutService;
        _securityAuditService = securityAuditService;
        _paidChannelStatus = paidChannelStatus;
        _voterContactReviewer = voterContactReviewer;
        _onlineVotingHost = onlineVotingHost;
        _minimumPasscodeLength = tellerLoginProtection?.Value.ResolvedMinimumPasscodeLength
            ?? TellerLoginProtectionOptions.DefaultMinimumPasscodeLength;
    }

    /// <summary>
    /// Retrieves a paginated list of elections the current user belongs to.
    /// </summary>
    /// <param name="pageNumber">The page number to retrieve (1-based). Default is 1.</param>
    /// <param name="pageSize">The number of elections per page. Default is 10.</param>
    /// <param name="status">Optional election stage name. Any other text returns an empty page.</param>
    /// <returns>A paginated response containing election summary DTOs.</returns>
    public async Task<PaginatedResponse<ElectionSummaryDto>> GetElectionsAsync(int pageNumber = 1, int pageSize = 10, string? status = null)
    {
        var userIdString = _httpContextAccessor.HttpContext?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                         ?? _httpContextAccessor.HttpContext?.User.FindFirst("sub")?.Value;

        if (string.IsNullOrEmpty(userIdString) || !Guid.TryParse(userIdString, out var userId))
        {
            _logger.LogWarning("GetElectionsAsync: Could not parse user ID from claims");
            return PaginatedResponse<ElectionSummaryDto>.Create(new List<ElectionSummaryDto>(), pageNumber, pageSize, 0);
        }

        var query = _context.Elections
            .Where(e => _context.JoinElectionUsers.Any(jeu => jeu.ElectionGuid == e.ElectionGuid && jeu.UserId == userId));

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (Enum.TryParse<ElectionStage>(status, out var stageFilter))
            {
                query = query.Where(e => e.ElectionStage == stageFilter);
            }
            else
            {
                // Only ElectionStage names parse. Draft, Voting, and Tallying do not.
                _logger.LogWarning("GetElectionsAsync: Invalid status filter '{Status}' provided", status);
                return PaginatedResponse<ElectionSummaryDto>.Create([], pageNumber, pageSize, 0);
            }
        }

        var totalCount = await query.CountAsync();

        var elections = await query
            .OrderByDescending(e => e.DateOfElection)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var electionGuids = elections.Select(e => e.ElectionGuid).ToList();
        var voterCounts = await GetVoterCountsByElectionAsync(electionGuids);
        var ballotCounts = await GetBallotCountsByElectionAsync(electionGuids);

        var electionDtos = elections.Select(e => new ElectionSummaryDto
        {
            ElectionGuid = e.ElectionGuid,
            Name = e.Name,
            DateOfElection = e.DateOfElection,
            ElectionStage = e.ElectionStage,
            VoterCount = voterCounts.TryGetValue(e.ElectionGuid, out var voterCount) ? voterCount : 0,
            BallotCount = ballotCounts.TryGetValue(e.ElectionGuid, out var ballotCount) ? ballotCount : 0,
            ElectionType = ElectionTypeEnum.ParseCode(e.ElectionType),
            IsTellerAccessOpen = ElectionTellerAccessHelper.IsGuestTellerAccessOpen(e.ListedForPublicAsOf),
            IsOnlineVotingEnabled = OnlineVotingWindow.IsCurrentlyOpen(
                e.UseOnlineVoting,
                e.OnlineWhenOpen,
                e.OnlineWhenClose),
            UseOnlineVoting = e.UseOnlineVoting,
            OnlineWhenOpen = e.OnlineWhenOpen,
            OnlineWhenClose = e.OnlineWhenClose,
            ShowAsTest = e.ShowAsTest,
            ToElect = e.NumberToElect,
        }).ToList();

        return PaginatedResponse<ElectionSummaryDto>.Create(electionDtos, pageNumber, pageSize, totalCount);
    }

    /// <summary>
    /// Retrieves a specific election by its unique identifier.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>An ElectionDto containing the election information, or null if not found.</returns>
    public Task<ElectionDto?> GetElectionByGuidAsync(Guid electionGuid)
        => GetElectionByGuidAsync(electionGuid, refreshPaidChannels: false);

    /// <inheritdoc />
    public async Task<ElectionDto?> GetElectionByGuidAsync(Guid electionGuid, bool refreshPaidChannels)
    {
        var started = Stopwatch.GetTimestamp();
        var loaded = await _context.Elections
            .AsNoTracking()
            .Where(e => e.ElectionGuid == electionGuid)
            .Select(e => new
            {
                Election = e,
                LockedUntil = _context.TellerLoginLockouts
                    .Where(row => row.ElectionGuid == e.ElectionGuid)
                    .Select(row => (DateTimeOffset?)row.LockedUntil)
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync();

        if (loaded == null)
        {
            return null;
        }

        var dto = MapToElectionDto(loaded.Election);
        dto.TellerLoginLockedUntil = loaded.LockedUntil is DateTimeOffset until && until > DateTimeOffset.UtcNow
            ? until
            : null;
        var paidStarted = Stopwatch.GetTimestamp();
        if (_paidChannelStatus != null)
        {
            await _paidChannelStatus.ApplyAsync(electionGuid, dto, refreshPaidChannels);
        }

        _logger.LogInformation(
            "Loaded election {ElectionGuid} in {ElapsedMs} ms (paid channels {PaidMs} ms)",
            electionGuid,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            (long)Stopwatch.GetElapsedTime(paidStarted).TotalMilliseconds);

        return dto;
    }

    /// <summary>
    /// Retrieves aggregate voter, ballot, and location counts for an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>An ElectionStatsDto, or null if the election was not found.</returns>
    public async Task<ElectionStatsDto?> GetElectionStatsAsync(Guid electionGuid)
    {
        var exists = await _context.Elections
            .AnyAsync(e => e.ElectionGuid == electionGuid);

        if (!exists)
        {
            return null;
        }

        var counts = await GetElectionCountsAsync(electionGuid);
        return new ElectionStatsDto
        {
            VoterCount = counts.VoterCount,
            BallotCount = counts.BallotCount,
            LocationCount = counts.LocationCount,
        };
    }

    /// <summary>
    /// Retrieves lightweight election status (identity, stage, and aggregate counts).
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>An ElectionStatusDto, or null if the election was not found.</returns>
    public async Task<ElectionStatusDto?> GetElectionStatusAsync(Guid electionGuid)
    {
        var election = await _context.Elections
            .AsNoTracking()
            .Where(e => e.ElectionGuid == electionGuid)
            .Select(e => new
            {
                e.ElectionGuid,
                e.Name,
                e.DateOfElection,
                e.ElectionType,
                e.ElectionStage
            })
            .FirstOrDefaultAsync();

        if (election == null)
        {
            _logger.LogWarning("Election {ElectionGuid} not found", electionGuid);
            return null;
        }

        var counts = await GetElectionCountsAsync(electionGuid);

        return new ElectionStatusDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            DateOfElection = election.DateOfElection,
            ElectionType = ElectionTypeEnum.ParseCode(election.ElectionType),
            ElectionStage = election.ElectionStage,
            // True for every stage except ProcessingBallots, including SettingUp and Finalized.
            IsActive = election.ElectionStage != ElectionStage.ProcessingBallots,
            RegisteredVoters = counts.VoterCount,
            BallotsSubmitted = counts.BallotCount
        };
    }

    /// <summary>
    /// Creates a new election.
    /// </summary>
    /// <param name="createDto">The data transfer object containing election creation information.</param>
    /// <returns>An ElectionDto representing the created election.</returns>
    public async Task<ElectionDto> CreateElectionAsync(CreateElectionDto createDto)
    {
        var election = MapFromCreateElectionDto(createDto);
        election.ElectionGuid = Guid.NewGuid();
        election.ElectionStage = ElectionStage.SettingUp;
        election.RowVersion = new byte[8];
        if (election.UseOnlineVoting && _onlineVotingHost is { Supported: false })
        {
            throw new OnlineVotingUnavailableException();
        }

        if (election.UseOnlineVoting && await CurrentUserBlocksOnlineVotingAsync())
        {
            throw new OwnerRestrictedException();
        }

        _context.Elections.Add(election);
        await _context.SaveChangesAsync();

        if (TryGetCurrentUserId(out var userId))
        {
            AddCurrentUserAsAdmin(election.ElectionGuid, userId);
            await _context.SaveChangesAsync();
        }

        await OnlineLocationHelper.SyncAsync(_context, election.ElectionGuid, election.UseOnlineVoting);

        _logger.LogInformation("Created election {ElectionGuid} - {Name}", election.ElectionGuid, election.Name);

        return await GetElectionByGuidAsync(election.ElectionGuid) ?? MapToElectionDto(election);
    }

    /// <summary>
    /// Duplicates an owned election as a new test copy.
    /// Copies election settings, locations, and people (new PersonGuids).
    /// Does not copy ballots, results, computers, tellers, online votes, SMS logs, or analysis.
    /// </summary>
    public async Task<DuplicateElectionResult> DuplicateElectionAsync(
        Guid sourceElectionGuid,
        DuplicateElectionDto dto)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            return DuplicateElectionResult.Forbidden();
        }

        var source = await _context.Elections
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.ElectionGuid == sourceElectionGuid);

        if (source == null)
        {
            return DuplicateElectionResult.NotFound();
        }

        var canDuplicate = await _context.JoinElectionUsers
            .AnyAsync(j =>
                j.ElectionGuid == sourceElectionGuid
                && j.UserId == userId
                && (j.Role == "Owner" || j.Role == "Admin"));

        if (!canDuplicate)
        {
            return DuplicateElectionResult.Forbidden();
        }

        var sourceLocations = await _context.Locations
            .AsNoTracking()
            .Where(l => l.ElectionGuid == sourceElectionGuid)
            .ToListAsync();

        var sourcePeople = await _context.People
            .AsNoTracking()
            .Where(p => p.ElectionGuid == sourceElectionGuid)
            .ToListAsync();

        var copy = CopyElectionSettings(source, _minimumPasscodeLength);
        var passcodeCleared = !string.IsNullOrEmpty(source.ElectionPasscode)
            && string.IsNullOrEmpty(copy.ElectionPasscode);
        copy.ElectionGuid = Guid.NewGuid();
        copy.Name = ResolveDuplicateName(dto.Name, source.Name);
        copy.ShowAsTest = true;
        copy.ElectionStage = ElectionStage.SettingUp;
        copy.LastEnvNum = null;
        copy.ListedForPublicAsOf = null;
        copy.OwnerLoginId = null;
        // An unset open time is not an open window. The copy still turns online
        // voting off so it does not inherit an online-voting election.
        copy.OnlineWhenOpen = null;
        copy.OnlineWhenClose = null;
        copy.UseOnlineVoting = false;
        copy.RowVersion = new byte[8];

        _context.Elections.Add(copy);
        AddCurrentUserAsAdmin(copy.ElectionGuid, userId);

        foreach (var location in sourceLocations)
        {
            if (location.LocationTypeEnum == LocationType.Online)
            {
                continue;
            }

            _context.Locations.Add(CopyLocationForElection(location, copy.ElectionGuid));
        }

        foreach (var person in sourcePeople)
        {
            _context.People.Add(CopyPersonForElection(person, copy.ElectionGuid));
        }

        await OnlineVoterPhoneHelper.EnsureOnlineVotersForPhonesAsync(
            _context,
            sourcePeople.Select(p => p.Phone));

        await _context.SaveChangesAsync();
        if (_voterContactReviewer != null && sourcePeople.Count > 0)
        {
            await _voterContactReviewer.ReviewElectionAsync(copy.ElectionGuid);
        }

        _logger.LogInformation(
            "Duplicated election {SourceElectionGuid} to test copy {ElectionGuid} - {Name}",
            sourceElectionGuid,
            copy.ElectionGuid,
            copy.Name);

        var dtoResult = await GetElectionByGuidAsync(copy.ElectionGuid) ?? MapToElectionDto(copy);
        return DuplicateElectionResult.Success(
            dtoResult,
            passcodeCleared ? TellerPasscodeRules.ClearedShortPasscodeWarningKey : null);
    }

    /// <summary>
    /// Resets runtime data on a ShowAsTest election so it can be practiced again.
    /// Same wipe list as what DuplicateElectionAsync does not copy. Refuses when
    /// ShowAsTest is false or null. People, locations, settings, ShowAsTest, and
    /// ownership stay. Stage returns to SettingUp. Online window is closed the
    /// same way as a new test copy (UseOnlineVoting false and dates cleared).
    /// </summary>
    public async Task<ResetElectionResult> ResetElectionAsync(Guid electionGuid)
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            return ResetElectionResult.Forbidden();
        }

        var election = await _context.Elections
            .FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return ResetElectionResult.NotFound();
        }

        var canReset = await _context.JoinElectionUsers
            .AnyAsync(j =>
                j.ElectionGuid == electionGuid
                && j.UserId == userId
                && (j.Role == "Owner" || j.Role == "Admin"));

        if (!canReset)
        {
            return ResetElectionResult.Forbidden();
        }

        if (election.ShowAsTest != true)
        {
            return ResetElectionResult.NotTest();
        }

        var guestAccessWasOpen = ElectionTellerAccessHelper.IsGuestTellerAccessOpen(election.ListedForPublicAsOf);
        var previousUseOnlineVoting = election.UseOnlineVoting;
        var previousOnlineWhenOpen = election.OnlineWhenOpen;
        var previousOnlineWhenClose = election.OnlineWhenClose;
        var previousOnlineCloseIsEstimate = election.OnlineCloseIsEstimate;
        var previousOnlineSelectionProcess = election.OnlineSelectionProcess;

        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
        IDbContextTransaction? transaction = null;
        if (_context.Database.IsRelational())
        {
            transaction = await _context.Database.BeginTransactionAsync();
        }

        try
        {
            await RemoveRuntimeRowsAsync(electionGuid);
            await ClearPersonRuntimeFieldsAsync(electionGuid);
            await ClearLocationRuntimeFieldsAsync(electionGuid);

            election.LastEnvNum = null;
            election.ListedForPublicAsOf = null;
            // An unset open time is not an open window. The flag is cleared too
            // so the practice election does not keep online voting turned on.
            election.OnlineWhenOpen = null;
            election.OnlineWhenClose = null;
            election.UseOnlineVoting = false;
            election.ElectionStage = ElectionStage.SettingUp;

            await _context.SaveChangesAsync();
            await OnlineLocationHelper.SyncAsync(_context, electionGuid, useOnlineVoting: false);
            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
        });

        _logger.LogInformation("Reset test election {ElectionGuid}", electionGuid);

        await _signalRNotificationService.SendElectionUpdateAsync(new ElectionUpdateDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            ElectionStage = election.ElectionStage,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        // Turning UseOnlineVoting off still notifies voters, including when the
        // dates are already empty.
        var onlineSettingsChanged =
            previousUseOnlineVoting != election.UseOnlineVoting
            || previousOnlineWhenOpen != election.OnlineWhenOpen
            || previousOnlineWhenClose != election.OnlineWhenClose
            || previousOnlineCloseIsEstimate != election.OnlineCloseIsEstimate
            || !string.Equals(previousOnlineSelectionProcess, election.OnlineSelectionProcess, StringComparison.Ordinal);

        if (onlineSettingsChanged)
        {
            await _signalRNotificationService.SendOnlineElectionUpdateAsync(new OnlineElectionUpdateDto
            {
                ElectionGuid = election.ElectionGuid,
                OnlineWhenOpen = election.OnlineWhenOpen,
                OnlineWhenClose = election.OnlineWhenClose,
                OnlineCloseIsEstimate = election.OnlineCloseIsEstimate,
                OnlineSelectionProcess = election.OnlineSelectionProcess
            });
        }

        if (guestAccessWasOpen)
        {
            await _signalRNotificationService.SendPublicElectionListUpdateAsync(electionGuid, false);
            await _signalRNotificationService.CloseOutGuestTellersAsync(electionGuid);
        }

        await _signalRNotificationService.RequestFrontDeskReloadAsync(electionGuid);

        var dtoResult = await GetElectionByGuidAsync(electionGuid) ?? MapToElectionDto(election);
        return ResetElectionResult.Success(dtoResult);
    }

    /// <summary>
    /// Updates an existing election with new information.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to update.</param>
    /// <param name="updateDto">The data transfer object containing updated election information.</param>
    /// <returns>An ElectionDto representing the updated election, or null if the election was not found.</returns>
    public async Task<ElectionDto?> UpdateElectionAsync(Guid electionGuid, UpdateElectionDto updateDto)
    {
        var election = await _context.Elections.FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return null;
        }

        var previousOnlineWhenOpen = election.OnlineWhenOpen;
        var previousOnlineWhenClose = election.OnlineWhenClose;
        var previousOnlineCloseIsEstimate = election.OnlineCloseIsEstimate;
        var previousOnlineSelectionProcess = election.OnlineSelectionProcess;
        var previousPasscode = election.ElectionPasscode;

        await ThrowIfOpeningOnlineVotingWhileFlaggedAsync(election, updateDto);

        var listForPublic = updateDto.ListForPublic;
        updateDto.CopyMatchingPropertiesTo(election, ignoreNulls: true);
        var passcodeChanged = updateDto.ElectionPasscode != null
            && !string.Equals(previousPasscode, election.ElectionPasscode, StringComparison.Ordinal);
        ElectionTellerAccessHelper.ApplyListForPublicFlag(election, listForPublic);
        await _context.SaveChangesAsync();
        if (passcodeChanged)
        {
            await ClearTellerLoginLockoutAsync(
                electionGuid,
                "Guest teller login lockout was cleared because the teller passcode changed.",
                auditWhenNothingToClear: false);
        }

        await OnlineLocationHelper.SyncAsync(_context, electionGuid, election.UseOnlineVoting);

        _logger.LogInformation("Updated election {ElectionGuid}", electionGuid);

        await _signalRNotificationService.SendElectionUpdateAsync(new ElectionUpdateDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            ElectionStage = election.ElectionStage,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        // Operator monitor / front desk need a live push when the online window or process changes
        // (FrontDeskHub updateOnlineElection — v3 ElectionHelper parity).
        var onlineSettingsChanged =
            previousOnlineWhenOpen != election.OnlineWhenOpen
            || previousOnlineWhenClose != election.OnlineWhenClose
            || previousOnlineCloseIsEstimate != election.OnlineCloseIsEstimate
            || !string.Equals(previousOnlineSelectionProcess, election.OnlineSelectionProcess, StringComparison.Ordinal);

        if (onlineSettingsChanged)
        {
            await _signalRNotificationService.SendOnlineElectionUpdateAsync(new OnlineElectionUpdateDto
            {
                ElectionGuid = election.ElectionGuid,
                OnlineWhenOpen = election.OnlineWhenOpen,
                OnlineWhenClose = election.OnlineWhenClose,
                OnlineCloseIsEstimate = election.OnlineCloseIsEstimate,
                OnlineSelectionProcess = election.OnlineSelectionProcess
            });
        }

        return await GetElectionByGuidAsync(electionGuid);
    }

    /// <summary>
    /// Clears the shared-passcode lockout for an election. Account login is unchanged.
    /// </summary>
    public async Task<ElectionDto?> UnlockTellerLoginAsync(Guid electionGuid)
    {
        var exists = await _context.Elections.AnyAsync(election => election.ElectionGuid == electionGuid);
        if (!exists)
        {
            return null;
        }

        await ClearTellerLoginLockoutAsync(
            electionGuid,
            "Guest teller login lockout was cleared by an owner or admin.",
            auditWhenNothingToClear: true);
        return await GetElectionByGuidAsync(electionGuid);
    }

    private async Task ClearTellerLoginLockoutAsync(
        Guid electionGuid,
        string details,
        bool auditWhenNothingToClear)
    {
        var cleared = false;
        if (_tellerLoginLockoutService != null)
        {
            cleared = await _tellerLoginLockoutService.ResetAsync(electionGuid);
        }

        if (_securityAuditService == null || (!cleared && !auditWhenNothingToClear))
        {
            return;
        }

        var http = _httpContextAccessor.HttpContext;
        var userId = http?.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? http?.User.FindFirst("sub")?.Value;
        await _securityAuditService.LogSecurityEventAsync(new CreateSecurityAuditLogDto
        {
            EventType = SecurityEventType.TellerLoginUnlocked,
            ElectionGuid = electionGuid,
            UserId = userId,
            IpAddress = http?.GetClientIpAddress(),
            UserAgent = http?.Request.Headers.UserAgent.ToString(),
            Details = details,
            IsSuspicious = false,
            Severity = SecurityEventSeverity.Info
        });
    }

    /// <summary>
    /// Changes the stage of an existing election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to update.</param>
    /// <param name="dto">The requested stage and optional confirmation flags.</param>
    /// <returns>The stage change result (success, not found, invalid transition, or confirmation required).</returns>
    public async Task<ChangeElectionStageResult> ChangeElectionStageAsync(
        Guid electionGuid,
        ChangeElectionStageDto dto)
    {
        var newStage = dto.ElectionStage;
        var election = await _context.Elections.FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return ChangeElectionStageResult.NotFound();
        }

        var currentStage = election.ElectionStage;

        if (!ElectionStageTransitions.CanTransition(currentStage, newStage, out var reason))
        {
            _logger.LogWarning(
                "Rejected stage change for election {ElectionGuid}: {CurrentStage} -> {NewStage}. {Reason}",
                electionGuid,
                currentStage,
                newStage,
                reason);
            return ChangeElectionStageResult.InvalidTransition(reason);
        }

        if (currentStage == ElectionStage.Finalized && newStage != ElectionStage.Finalized && !dto.ConfirmLeavingFinalized)
        {
            _logger.LogInformation(
                "Stage change for election {ElectionGuid} from Finalized to {NewStage} requires confirmation",
                electionGuid,
                newStage);
            return ChangeElectionStageResult.ConfirmationRequired(
                ElectionStageMessageKeys.ConfirmLeaveFinalized);
        }

        if (newStage == ElectionStage.Finalized && currentStage != ElectionStage.Finalized)
        {
            var readiness = await ElectionStageFinalizationReadiness.EvaluateAsync(_context, electionGuid);
            if (!readiness.IsReady)
            {
                var blockerSummary = string.Join("; ", readiness.Blockers);
                _logger.LogWarning(
                    "Rejected finalization for election {ElectionGuid}: {Blockers}",
                    electionGuid,
                    blockerSummary);
                return ChangeElectionStageResult.InvalidTransition(blockerSummary);
            }
        }

        election.ElectionStage = newStage;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Changed election {ElectionGuid} stage from {PreviousStage} to {NewStage}. ConfirmLeavingFinalized={ConfirmLeavingFinalized}",
            electionGuid,
            currentStage,
            newStage,
            dto.ConfirmLeavingFinalized);

        await _signalRNotificationService.SendElectionUpdateAsync(new ElectionUpdateDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            ElectionStage = election.ElectionStage,
            UpdatedAt = DateTimeOffset.UtcNow
        });

        var updated = await GetElectionByGuidAsync(electionGuid);
        return updated == null
            ? ChangeElectionStageResult.NotFound()
            : ChangeElectionStageResult.Success(updated);
    }

    /// <summary>
    /// Deletes an election by its unique identifier.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to delete.</param>
    /// <returns>True if the election was successfully deleted, false if the election was not found.</returns>
    public async Task<bool> DeleteElectionAsync(Guid electionGuid)
    {
        var election = await _context.Elections.FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return false;
        }

        _context.Elections.Remove(election);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Deleted election {ElectionGuid}", electionGuid);

        return true;
    }

    /// <summary>
    /// Same payload as <see cref="GetElectionByGuidAsync"/>. Not a reduced summary.
    /// </summary>
    public async Task<ElectionDto?> GetElectionSummaryAsync(Guid electionGuid)
    {
        return await GetElectionByGuidAsync(electionGuid);
    }

    /// <summary>
    /// Toggles teller access for an election by setting or clearing the ListedForPublicAsOf timestamp.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="isOpen">Whether to open or close teller access.</param>
    /// <returns>The updated ElectionDto, or null if the election was not found.</returns>
    public async Task<ElectionDto?> ToggleTellerAccessAsync(Guid electionGuid, bool isOpen)
    {
        var election = await _context.Elections.FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return null;
        }

        election.ListedForPublicAsOf = isOpen ? DateTimeOffset.UtcNow : null;
        await _context.SaveChangesAsync();

        _logger.LogInformation("Toggled teller access for election {ElectionGuid} to {IsOpen}", electionGuid, isOpen);

        await _signalRNotificationService.SendPublicElectionListUpdateAsync(electionGuid, isOpen);

        if (!isOpen)
        {
            await _signalRNotificationService.CloseOutGuestTellersAsync(electionGuid);
        }

        return await GetElectionByGuidAsync(electionGuid);
    }

    /// <inheritdoc />
    public async Task<ElectionDto?> UpdateOnlineVotingWindowAsync(
        Guid electionGuid,
        UpdateOnlineVotingWindowDto dto)
    {
        var election = await _context.Elections.FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);
        if (election == null)
        {
            return null;
        }

        var previousOpen = election.OnlineWhenOpen;
        var previousClose = election.OnlineWhenClose;
        var previousCloseIsEstimate = election.OnlineCloseIsEstimate;

        // The requested times decide. Closing or clearing is not gated.
        // Host, switch, and restriction apply only while that window is open.
        if (OnlineVotingWindow.IsCurrentlyOpen(
                useOnlineVoting: true,
                dto.OnlineWhenOpen,
                dto.OnlineWhenClose))
        {
            if (_onlineVotingHost is { Supported: false })
            {
                throw new OnlineVotingUnavailableException();
            }

            if (!election.UseOnlineVoting)
            {
                throw new OnlineVotingDisabledException();
            }

            await ThrowIfOnlineVotingBlockedAsync(electionGuid);
        }

        election.OnlineWhenOpen = dto.OnlineWhenOpen;
        election.OnlineWhenClose = dto.OnlineWhenClose;
        election.OnlineCloseIsEstimate = dto.OnlineCloseIsEstimate;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Updated online voting window for election {ElectionGuid}: open={OnlineWhenOpen}, close={OnlineWhenClose}, closeIsEstimate={OnlineCloseIsEstimate}",
            electionGuid,
            election.OnlineWhenOpen,
            election.OnlineWhenClose,
            election.OnlineCloseIsEstimate);

        if (previousOpen != election.OnlineWhenOpen
            || previousClose != election.OnlineWhenClose
            || previousCloseIsEstimate != election.OnlineCloseIsEstimate)
        {
            await _signalRNotificationService.SendOnlineElectionUpdateAsync(new OnlineElectionUpdateDto
            {
                ElectionGuid = election.ElectionGuid,
                OnlineWhenOpen = election.OnlineWhenOpen,
                OnlineWhenClose = election.OnlineWhenClose,
                OnlineCloseIsEstimate = election.OnlineCloseIsEstimate,
                OnlineSelectionProcess = election.OnlineSelectionProcess
            });
        }

        return await GetElectionByGuidAsync(electionGuid);
    }

    /// <summary>
    /// Bool wrapper around <see cref="ToggleTellerAccessAsync"/>. Both set or clear
    /// ListedForPublicAsOf. Closing also tells joined guests to leave.
    /// </summary>
    public async Task<bool> UpdateElectionListingAsync(Guid electionGuid, bool isListed)
    {
        var updated = await ToggleTellerAccessAsync(electionGuid, isListed);
        return updated != null;
    }

    // =====================================================================
    // Aggregate count helpers — use indexed COUNT/ANY queries instead of
    // eager-loading entire People / Location / Ballot graphs.
    // =====================================================================

    private sealed record ElectionCounts(int VoterCount, int BallotCount, int LocationCount);

    private async Task<ElectionCounts> GetElectionCountsAsync(Guid electionGuid)
    {
        // Voters are people who can vote. Ballots are every ballot row, not only Ok.
        var voterCount = await _context.People
            .CountAsync(p => p.ElectionGuid == electionGuid && p.CanVote == true);
        var locationCount = await _context.Locations
            .CountAsync(l => l.ElectionGuid == electionGuid);
        var ballotCount = await _context.Ballots
            .CountAsync(b => b.Location.ElectionGuid == electionGuid);

        return new ElectionCounts(voterCount, ballotCount, locationCount);
    }

    private async Task<Dictionary<Guid, int>> GetVoterCountsByElectionAsync(IReadOnlyCollection<Guid> electionGuids)
    {
        if (electionGuids.Count == 0)
        {
            return [];
        }

        return await _context.People
            .Where(p => electionGuids.Contains(p.ElectionGuid) && p.CanVote == true)
            .GroupBy(p => p.ElectionGuid)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
    }

    private async Task<Dictionary<Guid, int>> GetBallotCountsByElectionAsync(IReadOnlyCollection<Guid> electionGuids)
    {
        if (electionGuids.Count == 0)
        {
            return [];
        }

        return await _context.Ballots
            .Where(b => electionGuids.Contains(b.Location.ElectionGuid))
            .GroupBy(b => b.Location.ElectionGuid)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count);
    }

    // =====================================================================
    // Explicit mapping helpers (replaces hidden Mapster profile logic).
    // All transformations are now visible and easy to understand.
    // =====================================================================

    private static ElectionDto MapToElectionDto(Election election)
    {
        var dto = election.CopyMatchingPropertiesToNew<ElectionDto>();

        // Enum conversions (were previously hidden in Mapster .Map expressions)
        dto.ElectionType = ElectionTypeEnum.ParseCode(election.ElectionType);
        dto.ElectionMode = ElectionModeEnum.ParseCode(election.ElectionMode);

        // Derived/computed fields
        dto.IsTellerAccessOpen = ElectionTellerAccessHelper.IsGuestTellerAccessOpen(election.ListedForPublicAsOf);
        dto.TellerAccessOpenedAt = election.ListedForPublicAsOf;
        dto.ListForPublic = dto.IsTellerAccessOpen;

        return dto;
    }

    private static Election MapFromCreateElectionDto(CreateElectionDto dto)
    {
        var election = dto.CopyMatchingPropertiesToNew<Election>();

        // Enum conversions on create
        election.ElectionType = ElectionTypeEnum.ToCodeString(dto.ElectionType);
        election.ElectionMode = ElectionModeEnum.ToCodeString(dto.ElectionMode);
        ElectionTellerAccessHelper.ApplyListForPublicFlag(election, dto.ListForPublic);

        return election;
    }

    private bool TryGetCurrentUserId(out Guid userId)
    {
        userId = Guid.Empty;
        var userIdString = _httpContextAccessor.HttpContext?.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                         ?? _httpContextAccessor.HttpContext?.User?.FindFirst("sub")?.Value;
        return !string.IsNullOrEmpty(userIdString) && Guid.TryParse(userIdString, out userId);
    }

    /// <summary>
    /// Same ownership row CreateElectionAsync writes for the current user.
    /// </summary>
    private void AddCurrentUserAsAdmin(Guid electionGuid, Guid userId)
    {
        _context.JoinElectionUsers.Add(new JoinElectionUser
        {
            ElectionGuid = electionGuid,
            UserId = userId,
            Role = "Admin"
        });
    }

    internal static string ResolveDuplicateName(string? requestedName, string sourceName)
    {
        if (!string.IsNullOrWhiteSpace(requestedName))
        {
            return requestedName.Trim();
        }

        const string prefix = "Copy of ";
        var candidate = prefix + sourceName;
        return candidate.Length <= 150 ? candidate : candidate[..150];
    }

    /// <summary>
    /// Copies persisted election settings only. Identity, stage, teller-access,
    /// online window, UseOnlineVoting, envelope numbering, and ownership are set
    /// by the caller.
    /// </summary>
    private static Election CopyElectionSettings(Election source, int minimumPasscodeLength)
    {
        var passcode = TellerPasscodeRules.IsAcceptableValue(
            source.ElectionPasscode,
            stored: null,
            minimumPasscodeLength,
            isCreate: true)
            ? source.ElectionPasscode
            : null;

        return new Election
        {
            Convenor = source.Convenor,
            DateOfElection = source.DateOfElection,
            ElectionType = source.ElectionType,
            ElectionMode = source.ElectionMode,
            NumberToElect = source.NumberToElect,
            NumberExtra = source.NumberExtra,
            ShowFullReport = source.ShowFullReport,
            LinkedElectionGuid = source.LinkedElectionGuid,
            LinkedElectionKind = source.LinkedElectionKind,
            ElectionPasscode = passcode,
            UseCallInButton = source.UseCallInButton,
            HidePreBallotPages = source.HidePreBallotPages,
            MaskVotingMethod = source.MaskVotingMethod,
            GuestTellersCanAddPeople = source.GuestTellersCanAddPeople,
            OnlineCloseIsEstimate = source.OnlineCloseIsEstimate,
            OnlineSelectionProcess = source.OnlineSelectionProcess,
            EmailFromAddress = source.EmailFromAddress,
            EmailFromName = source.EmailFromName,
            EmailText = source.EmailText,
            SmsText = source.SmsText,
            EmailSubject = source.EmailSubject,
            CustomMethods = source.CustomMethods,
            VotingMethods = source.VotingMethods,
            Flags = source.Flags,
            ExpectedPhoneRegions = source.ExpectedPhoneRegions
        };
    }

    /// <summary>
    /// Copies location setup fields. Tally status and ballots-collected stay unset.
    /// </summary>
    private static Location CopyLocationForElection(Location source, Guid newElectionGuid)
    {
        return new Location
        {
            LocationGuid = Guid.NewGuid(),
            ElectionGuid = newElectionGuid,
            Name = source.Name,
            ContactInfo = source.ContactInfo,
            Long = source.Long,
            Lat = source.Lat,
            SortOrder = source.SortOrder,
            LocationTypeCode = source.LocationTypeCode
        };
    }

    /// <summary>
    /// Deletes the same runtime rows DuplicateElectionAsync does not copy:
    /// votes, ballots, results, result summaries, result ties, computers,
    /// tellers, online votes, and SMS logs. Relational providers use
    /// ExecuteDelete so a large practice election is not loaded into memory.
    /// InMemory (unit tests) does not support ExecuteDelete.
    /// </summary>
    private async Task RemoveRuntimeRowsAsync(Guid electionGuid)
    {
        if (_context.Database.IsRelational())
        {
            await _context.Votes
                .Where(v => _context.Ballots.Any(b =>
                    b.BallotGuid == v.BallotGuid
                    && _context.Locations.Any(l =>
                        l.ElectionGuid == electionGuid && l.LocationGuid == b.LocationGuid)))
                .ExecuteDeleteAsync();

            await _context.Ballots
                .Where(b => _context.Locations.Any(l =>
                    l.ElectionGuid == electionGuid && l.LocationGuid == b.LocationGuid))
                .ExecuteDeleteAsync();

            await _context.Results.Where(r => r.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.ResultSummaries.Where(r => r.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.ResultTies.Where(r => r.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.Computers.Where(c => c.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.Tellers.Where(t => t.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.OnlineVotingInfos.Where(o => o.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            await _context.SmsLogs.Where(s => s.ElectionGuid == electionGuid).ExecuteDeleteAsync();
            return;
        }

        var locationGuids = await _context.Locations
            .Where(l => l.ElectionGuid == electionGuid)
            .Select(l => l.LocationGuid)
            .ToListAsync();

        var ballotGuids = await _context.Ballots
            .Where(b => locationGuids.Contains(b.LocationGuid))
            .Select(b => b.BallotGuid)
            .ToListAsync();

        _context.Votes.RemoveRange(
            await _context.Votes.Where(v => ballotGuids.Contains(v.BallotGuid)).ToListAsync());
        _context.Ballots.RemoveRange(
            await _context.Ballots.Where(b => locationGuids.Contains(b.LocationGuid)).ToListAsync());
        _context.Results.RemoveRange(
            await _context.Results.Where(r => r.ElectionGuid == electionGuid).ToListAsync());
        _context.ResultSummaries.RemoveRange(
            await _context.ResultSummaries.Where(r => r.ElectionGuid == electionGuid).ToListAsync());
        _context.ResultTies.RemoveRange(
            await _context.ResultTies.Where(r => r.ElectionGuid == electionGuid).ToListAsync());
        _context.Computers.RemoveRange(
            await _context.Computers.Where(c => c.ElectionGuid == electionGuid).ToListAsync());
        _context.Tellers.RemoveRange(
            await _context.Tellers.Where(t => t.ElectionGuid == electionGuid).ToListAsync());
        _context.OnlineVotingInfos.RemoveRange(
            await _context.OnlineVotingInfos.Where(o => o.ElectionGuid == electionGuid).ToListAsync());
        _context.SmsLogs.RemoveRange(
            await _context.SmsLogs.Where(s => s.ElectionGuid == electionGuid).ToListAsync());
    }

    /// <summary>
    /// Clears the same person runtime fields DuplicateElectionAsync does not copy.
    /// </summary>
    private async Task ClearPersonRuntimeFieldsAsync(Guid electionGuid)
    {
        if (_context.Database.IsRelational())
        {
            await _context.People
                .Where(p => p.ElectionGuid == electionGuid)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.RegistrationTime, (DateTimeOffset?)null)
                    .SetProperty(p => p.VotingLocationGuid, (Guid?)null)
                    .SetProperty(p => p.VotingMethod, (string?)null)
                    .SetProperty(p => p.EnvNum, (int?)null)
                    .SetProperty(p => p.Teller1, (string?)null)
                    .SetProperty(p => p.Teller2, (string?)null)
                    .SetProperty(p => p.HasOnlineBallot, (bool?)null)
                    .SetProperty(p => p.RegistrationHistory, (string?)null));
            return;
        }

        var people = await _context.People.Where(p => p.ElectionGuid == electionGuid).ToListAsync();
        foreach (var person in people)
        {
            person.RegistrationTime = null;
            person.VotingLocationGuid = null;
            person.VotingMethod = null;
            person.EnvNum = null;
            person.Teller1 = null;
            person.Teller2 = null;
            person.HasOnlineBallot = null;
            person.RegistrationHistory = null;
        }
    }

    /// <summary>
    /// Clears location tally status and ballots-collected (not copied by duplicate).
    /// </summary>
    private async Task ClearLocationRuntimeFieldsAsync(Guid electionGuid)
    {
        if (_context.Database.IsRelational())
        {
            await _context.Locations
                .Where(l => l.ElectionGuid == electionGuid)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(l => l.LocationTallyStatus, (LocationTallyStatus?)null)
                    .SetProperty(l => l.BallotsCollected, (int?)null));
            return;
        }

        var locations = await _context.Locations.Where(l => l.ElectionGuid == electionGuid).ToListAsync();
        foreach (var location in locations)
        {
            location.LocationTallyStatus = null;
            location.BallotsCollected = null;
        }
    }

    /// <summary>
    /// Copies person identity and eligibility. Check-in, voting method, envelope,
    /// teller names, online-ballot flag, and registration history are not copied.
    /// </summary>
    private static Person CopyPersonForElection(Person source, Guid newElectionGuid)
    {
        return new Person
        {
            PersonGuid = Guid.NewGuid(),
            ElectionGuid = newElectionGuid,
            LastName = source.LastName,
            FirstName = source.FirstName,
            OtherLastNames = source.OtherLastNames,
            OtherNames = source.OtherNames,
            OtherInfo = source.OtherInfo,
            Area = source.Area,
            BahaiId = source.BahaiId,
            CombinedInfo = source.CombinedInfo,
            CombinedSoundCodes = source.CombinedSoundCodes,
            CombinedInfoAtStart = source.CombinedInfoAtStart,
            CanVote = source.CanVote,
            CanReceiveVotes = source.CanReceiveVotes,
            IneligibleReasonCode = source.IneligibleReasonCode,
            Email = source.Email,
            Phone = source.Phone,
            Flags = source.Flags,
            UnitName = source.UnitName,
            KioskCode = source.KioskCode,
            RowVersion = new byte[8]
        };
    }

    private async Task ThrowIfOpeningOnlineVotingWhileFlaggedAsync(Election election, UpdateElectionDto updateDto)
    {
        var requestedEnabled = updateDto.UseOnlineVoting ?? election.UseOnlineVoting;
        if (!OnlineVotingWindow.OpensOrExtends(
                election.UseOnlineVoting,
                election.OnlineWhenOpen,
                election.OnlineWhenClose,
                requestedEnabled,
                updateDto.OnlineWhenOpen,
                updateDto.OnlineWhenClose,
                updateDto.OnlineWhenOpen != null,
                updateDto.OnlineWhenClose != null))
        {
            return;
        }

        if (_onlineVotingHost is { Supported: false })
        {
            throw new OnlineVotingUnavailableException();
        }

        // Turning kiosk on also turns UseOnlineVoting on. That save is allowed
        // while the election is restricted. Changing the window times is not.
        var openProvided = updateDto.OnlineWhenOpen != null;
        var closeProvided = updateDto.OnlineWhenClose != null;
        var timesChangeTheWindow = OnlineVotingWindow.OpensOrExtends(
            election.UseOnlineVoting,
            election.OnlineWhenOpen,
            election.OnlineWhenClose,
            election.UseOnlineVoting,
            updateDto.OnlineWhenOpen,
            updateDto.OnlineWhenClose,
            openProvided,
            closeProvided);
        var votingMethods = updateDto.VotingMethods ?? election.VotingMethods;
        if (!timesChangeTheWindow && VotingMethodCodes.ElectionSupportsKiosk(votingMethods))
        {
            return;
        }

        await ThrowIfOnlineVotingBlockedAsync(election.ElectionGuid);
    }

    /// <summary>
    /// Flagged and frozen elections use the suspended phrase. An owner
    /// restriction uses its own phrase. A send cap is not a block.
    /// </summary>
    private async Task ThrowIfOnlineVotingBlockedAsync(Guid electionGuid)
    {
        if (await IsElectionFlaggedAsync(electionGuid) || await IsElectionOrOwnerFrozenAsync(electionGuid))
        {
            throw new OnlineVotingSuspendedException();
        }

        if (await ElectionOwnersBlockOnlineVotingAsync(electionGuid))
        {
            throw new OwnerRestrictedException();
        }
    }

    private async Task<bool> IsElectionOrOwnerFrozenAsync(Guid electionGuid)
    {
        var electionFrozen = await _context.ElectionSendControls
            .AsNoTracking()
            .AnyAsync(row => row.ElectionGuid == electionGuid && row.SendsFrozen);
        if (electionFrozen)
        {
            return true;
        }

        var owners = await OwnerRestrictionQueries.LoadOwnersAsync(_context, electionGuid);
        return owners.Exists(owner => owner.SendsFrozen);
    }

    private async Task<bool> CurrentUserBlocksOnlineVotingAsync()
    {
        if (!TryGetCurrentUserId(out var userId))
        {
            return false;
        }

        var status = await _context.OwnerSendControls
            .AsNoTracking()
            .Where(row => row.UserId == userId)
            .Select(row => row.RestrictionStatus)
            .FirstOrDefaultAsync();
        return OwnerRestrictionStatus.BlocksSends(status);
    }

    private async Task<bool> ElectionOwnersBlockOnlineVotingAsync(Guid electionGuid)
    {
        var ownerIds = await _context.JoinElectionUsers
            .AsNoTracking()
            .Where(link =>
                link.ElectionGuid == electionGuid
                && (link.Role == "Owner" || link.Role == "Admin"))
            .Select(link => link.UserId)
            .Distinct()
            .ToListAsync();
        if (ownerIds.Count == 0)
        {
            return await CurrentUserBlocksOnlineVotingAsync();
        }

        var rows = await _context.OwnerSendControls
            .AsNoTracking()
            .Where(row => ownerIds.Contains(row.UserId))
            .Select(row => new OwnerRestrictionQueries.OwnerTrust(
                row.UserId,
                row.RestrictionStatus,
                row.PaidSendsApproved,
                row.SendsFrozen))
            .ToListAsync();
        var byId = rows.ToDictionary(row => row.UserId);
        var trusts = ownerIds
            .Select(id => byId.TryGetValue(id, out var row)
                ? row
                : new OwnerRestrictionQueries.OwnerTrust(id, null, false, false))
            .ToList();
        return OwnerRestrictionQueries.ElectionIsOwnerRestricted(trusts);
    }

    private Task<bool> IsElectionFlaggedAsync(Guid electionGuid)
    {
        return _context.ElectionSendControls
            .AnyAsync(row => row.ElectionGuid == electionGuid && row.Flagged);
    }
}



