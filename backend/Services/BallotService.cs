using System.Diagnostics;
using Backend.Context;
using Backend.Entities;
using Backend.Enumerations;
using Backend.DTOs.Ballots;
using Backend.DTOs.Votes;
using Backend.Helpers;
using Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

/// <summary>
/// Teller paper ballots. A ballot is stored on a location; the election is
/// that location's election. The Online and Imported locations are reserved
/// and reject a teller-created ballot. Those ballots also cannot be deleted.
/// <see cref="BallotStatus.Review"/> stays until the teller clears it.
/// </summary>
public class BallotService : IBallotService
{
    private readonly MainDbContext _context;
    private readonly ILogger<BallotService> _logger;

    public BallotService(MainDbContext context, ILogger<BallotService> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Ballots for one election, ordered by computer code then number at that computer.
    /// Repairs legacy online codes (<c>WW</c>, number 0) before the list is read.
    /// </summary>
    public async Task<PaginatedResponse<BallotDto>> GetBallotsByElectionAsync(Guid electionGuid, int pageNumber = 1, int pageSize = 50)
    {
        await SpecialBallotNumbering.RepairOnlineForElectionAsync(_context, electionGuid);

        // The teller list only shows code, location, status, and a count.
        // Loading every vote and person (single-query join) held locks long
        // enough to stall the next createBallot on the same election.
        var query = _context.Ballots
            .AsNoTracking()
            .Where(b => b.Location.ElectionGuid == electionGuid);

        var totalCount = await query.CountAsync();

        var rows = await query
            .OrderBy(b => b.ComputerCode)
            .ThenBy(b => b.BallotNumAtComputer)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(b => new BallotListRow(
                b.BallotGuid,
                b.BallotCode,
                b.LocationGuid,
                b.Location.Name,
                b.BallotNumAtComputer,
                b.ComputerCode,
                b.StatusCode,
                b.Teller1,
                b.Teller2,
                b.DateCreated,
                b.DateUpdated,
                b.Votes.Count))
            .ToListAsync();

        var ballotDtos = rows.Select(MapListRow).ToList();

        return PaginatedResponse<BallotDto>.Create(ballotDtos, pageNumber, pageSize, totalCount);
    }

    /// <summary>
    /// One ballot with its votes. An online ballot still numbered 0, or still
    /// on the legacy <c>WW</c> code, is renumbered onto <c>OL</c> first.
    /// </summary>
    public async Task<BallotDto?> GetBallotByGuidAsync(Guid ballotGuid)
    {
        var ballot = await _context.Ballots
            .Include(b => b.Location)
            .Include(b => b.Votes)
                .ThenInclude(v => v.Person)
            .FirstOrDefaultAsync(b => b.BallotGuid == ballotGuid);

        if (ballot == null)
        {
            return null;
        }

        if (ComputerCodeHelper.IsOnlineCode(ballot.ComputerCode)
            && (ballot.BallotNumAtComputer <= 0 || ballot.ComputerCode == ComputerCodeHelper.LegacyOnline))
        {
            await SpecialBallotNumbering.RepairOnlineAndGetNextAsync(_context, ballot.LocationGuid);
            ballot = await _context.Ballots
                .Include(b => b.Location)
                .Include(b => b.Votes)
                    .ThenInclude(v => v.Person)
                .FirstAsync(b => b.BallotGuid == ballotGuid);
        }

        return MapToBallotDto(ballot);
    }

    /// <summary>
    /// Next paper ballot at this computer and location. The number is one past
    /// the highest <c>BallotNumAtComputer</c> already stored for that pair.
    /// Refused when the election is Finalized, or when the location is missing,
    /// in another election, or the reserved Online / Imported location.
    /// </summary>
    public async Task<BallotDto> CreateBallotAsync(CreateBallotDto createDto)
    {
        var readStarted = Stopwatch.GetTimestamp();
        // One round trip: stage (finalized lock), location, and the next
        // number at this computer. The number stays the max already stored
        // for that location and computer, then one. Other computers and
        // online rows are not renumbered.
        var placement = await _context.Locations
            .Where(l => l.LocationGuid == createDto.LocationGuid
                && l.ElectionGuid == createDto.ElectionGuid)
            .Select(l => new
            {
                Location = l,
                Stage = l.Election.ElectionStage,
                MaxNum = l.Ballots
                    .Where(b => b.ComputerCode == createDto.ComputerCode)
                    .Max(b => (int?)b.BallotNumAtComputer)
            })
            .FirstOrDefaultAsync();

        if (placement == null)
        {
            // A missing location still checks the lock first, so a finalized
            // election is not reported as "location not found".
            await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, createDto.ElectionGuid);
            throw new InvalidOperationException("Location not found");
        }

        ElectionFinalizedWriteGuard.ThrowIfLocked(placement.Stage);

        var location = placement.Location;
        if (location.LocationTypeEnum == LocationType.Online)
        {
            throw new InvalidOperationException(
                "Ballots cannot be created at the Online location");
        }

        if (location.LocationTypeEnum == LocationType.Imported)
        {
            throw new InvalidOperationException(
                "Ballots cannot be created at the Imported location");
        }

        var nextBallotNum = (placement.MaxNum ?? 0) + 1;
        var readMs = ElapsedMilliseconds(readStarted);

        var now = DateTimeOffset.UtcNow;
        var ballot = new Ballot
        {
            BallotGuid = Guid.NewGuid(),
            LocationGuid = location.LocationGuid,
            ComputerCode = createDto.ComputerCode,
            BallotNumAtComputer = nextBallotNum,
            BallotCode = $"{createDto.ComputerCode}{nextBallotNum}",
            StatusCode = BallotStatus.Empty,
            Teller1 = NormalizeTellerName(createDto.Teller1),
            Teller2 = NormalizeTellerName(createDto.Teller2),
            DateCreated = now,
            DateUpdated = now,
            RowVersion = new byte[8],
        };

        ballot.Location = location;
        _context.Ballots.Add(ballot);
        var saveStarted = Stopwatch.GetTimestamp();
        await _context.SaveChangesAsync();
        var saveMs = ElapsedMilliseconds(saveStarted);

        _logger.LogInformation(
            "Created ballot {BallotGuid} at location {LocationGuid} for election {ElectionGuid} (read {ReadMs} ms, save {SaveMs} ms)",
            ballot.BallotGuid,
            ballot.LocationGuid,
            createDto.ElectionGuid,
            readMs,
            saveMs);

        // A new paper ballot has no votes. Map the row already in hand
        // instead of reloading it with vote and person includes.
        return MapToBallotDto(ballot);
    }

    private static long ElapsedMilliseconds(long started) =>
        (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;

    /// <summary>
    /// Teller names, and status when Review is not holding the ballot.
    /// Clearing Review reseeds <see cref="BallotStatus.Empty"/> and then
    /// re-evaluates from the votes. A teller cannot move a ballot out of
    /// Review by sending another status.
    /// </summary>
    public async Task<BallotDto?> UpdateBallotAsync(Guid ballotGuid, UpdateBallotDto updateDto)
    {
        var ballot = await _context.Ballots.FirstOrDefaultAsync(b => b.BallotGuid == ballotGuid);

        if (ballot == null)
        {
            return null;
        }

        await ThrowIfBallotElectionLockedAsync(ballot.LocationGuid);

        ballot.Teller1 = NormalizeTellerName(updateDto.Teller1);
        ballot.Teller2 = NormalizeTellerName(updateDto.Teller2);

        if (updateDto.ClearNeedsReview)
        {
            if (ballot.StatusCode != BallotStatus.Review)
            {
                throw new InvalidOperationException(
                    "Needs Review can only be cleared for ballots currently in Review status.");
            }

            // Review is sticky in BallotAnalyzer; seed a neutral status before re-evaluating.
            ballot.StatusCode = BallotStatus.Empty;
            await BallotStatusRefresher.RefreshAsync(_context, ballot, _logger);
        }
        else if (ballot.StatusCode == BallotStatus.Review)
        {
            // Review is manual and sticky — teller updates cannot change it.
        }
        else if (updateDto.StatusCode == BallotStatus.Review)
        {
            ballot.StatusCode = BallotStatus.Review;
        }
        else
        {
            ballot.StatusCode = updateDto.StatusCode;
        }

        ballot.DateUpdated = DateTimeOffset.UtcNow;
        await _context.SaveChangesAsync();

        _logger.LogInformation("Updated ballot {BallotGuid}", ballotGuid);

        return await GetBallotByGuidAsync(ballotGuid);
    }

    private async Task ThrowIfBallotElectionLockedAsync(Guid locationGuid)
    {
        var electionGuid = await _context.Locations
            .AsNoTracking()
            .Where(l => l.LocationGuid == locationGuid)
            .Select(l => (Guid?)l.ElectionGuid)
            .FirstOrDefaultAsync();

        if (electionGuid.HasValue)
        {
            await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, electionGuid.Value);
        }
    }

    private static string? NormalizeTellerName(string? tellerName)
    {
        return string.IsNullOrWhiteSpace(tellerName) ? null : tellerName.Trim();
    }

    /// <summary>
    /// Deletes a paper ballot and its votes. Online and imported ballots are refused.
    /// Returns false when the ballot does not exist.
    /// </summary>
    public async Task<bool> DeleteBallotAsync(Guid ballotGuid)
    {
        var ballot = await _context.Ballots.FirstOrDefaultAsync(b => b.BallotGuid == ballotGuid);

        if (ballot == null)
        {
            return false;
        }

        await ThrowIfBallotElectionLockedAsync(ballot.LocationGuid);

        if (ComputerCodeHelper.IsOnlineCode(ballot.ComputerCode)
            || ComputerCodeHelper.IsImportedCode(ballot.ComputerCode))
        {
            throw new InvalidOperationException(
                "Online or imported ballots cannot be deleted");
        }

        _context.Ballots.Remove(ballot);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Deleted ballot {BallotGuid}", ballotGuid);

        return true;
    }

    private sealed record BallotListRow(
        Guid BallotGuid,
        string? BallotCode,
        Guid LocationGuid,
        string LocationName,
        int BallotNumAtComputer,
        string ComputerCode,
        BallotStatus StatusCode,
        string? Teller1,
        string? Teller2,
        DateTimeOffset? DateCreated,
        DateTimeOffset? DateUpdated,
        int VoteCount);

    private static BallotDto MapListRow(BallotListRow row)
    {
        return new BallotDto
        {
            BallotGuid = row.BallotGuid,
            BallotCode = row.BallotCode ?? $"{row.ComputerCode}{row.BallotNumAtComputer}",
            LocationGuid = row.LocationGuid,
            LocationName = row.LocationName,
            BallotNumAtComputer = row.BallotNumAtComputer,
            ComputerCode = row.ComputerCode,
            StatusCode = row.StatusCode,
            Teller1 = row.Teller1,
            Teller2 = row.Teller2,
            DateCreated = row.DateCreated,
            DateUpdated = row.DateUpdated,
            VoteCount = row.VoteCount,
            Votes = []
        };
    }

    private BallotDto MapToBallotDto(Ballot ballot)
    {
        var dto = ballot.CopyMatchingPropertiesToNew<BallotDto>();
        dto.LocationName = ballot.Location.Name;
        dto.BallotCode = ballot.BallotCode ?? $"{ballot.ComputerCode}{ballot.BallotNumAtComputer}";
        dto.VoteCount = ballot.Votes.Count;
        dto.Votes = ballot.Votes.Select(MapToVoteDto).ToList();

        return dto;
    }

    private static VoteDto MapToVoteDto(Vote vote)
    {
        var voteDto = vote.CopyMatchingPropertiesToNew<VoteDto>();
        voteDto.PersonFullName = vote.Person?.FullName;

        if (string.IsNullOrEmpty(voteDto.IneligibleReasonCode)
            && vote.VoteStatus == VoteStatus.Spoiled
            && !PersonEligibilityHelper.CanReceiveVotes(vote.Person))
        {
            voteDto.IneligibleReasonCode = vote.Person?.IneligibleReasonCode;
        }

        return voteDto;
    }
}



