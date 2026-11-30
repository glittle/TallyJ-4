using Backend;
using Backend.DTOs.Results;
using Backend.Enumerations;
using Backend.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public partial class TallyService
{
    /// <summary>
    /// Retrieves monitoring information for an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>A MonitorInfoDto containing monitoring information for the election.</returns>
    /// <exception cref="ArgumentException">Thrown when the election is not found.</exception>
    public async Task<MonitorInfoDto> GetMonitorInfoAsync(Guid electionGuid)
    {
        var election = await _context.Elections
            .FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            throw new ArgumentException($"Election {electionGuid} not found");
        }

        var ballotRows = await _context.Ballots
            .AsNoTracking()
            .Where(b => b.Location.ElectionGuid == electionGuid && b.ComputerCode != null)
            .Select(b => new
            {
                b.ComputerCode,
                b.DateUpdated,
                b.DateCreated,
                LocationName = b.Location.Name,
                LocationTypeCode = b.Location.LocationTypeCode,
            })
            .ToListAsync();

        var ballotStatsByCode = ballotRows
            .GroupBy(b => b.ComputerCode!)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var latest = g
                        .OrderByDescending(b => b.DateUpdated ?? b.DateCreated ?? DateTimeOffset.MinValue)
                        .First();
                    return (
                        Count: g.Count(),
                        LastKnownLocationName: FormatLocationName(latest.LocationName, latest.LocationTypeCode));
                });

        var assignedLocationRows = await _context.Computers
            .AsNoTracking()
            .Where(c => c.ElectionGuid == electionGuid)
            .Select(c => new
            {
                c.ComputerCode,
                LocationName = c.Location.Name,
                LocationTypeCode = c.Location.LocationTypeCode,
            })
            .ToListAsync();

        var assignedLocationsByCode = assignedLocationRows.ToDictionary(
            c => c.ComputerCode,
            c => FormatLocationName(c.LocationName, c.LocationTypeCode));

        // Current hub connections only. A computer that entered ballots and then left is omitted.
        var computers = _computerAssignmentService.GetActiveComputers(electionGuid)
            .Select(active =>
            {
                var hasBallotStats = ballotStatsByCode.TryGetValue(active.ComputerCode, out var stats);
                var locationName = hasBallotStats
                    ? stats.LastKnownLocationName
                    : assignedLocationsByCode.TryGetValue(active.ComputerCode, out var assigned)
                        ? assigned
                        : string.Empty;

                return new ComputerInfoDto
                {
                    ComputerCode = active.ComputerCode,
                    LocationName = locationName,
                    BallotCount = hasBallotStats ? stats.Count : 0,
                    LastContact = active.ConnectedAt,
                    Status = DetermineComputerStatus(active.ConnectedAt),
                };
            })
            .ToList();

        // Get location information
        var locationRows = await _context.Locations
            .Where(l => l.ElectionGuid == electionGuid)
            .Select(l => new
            {
                l.LocationGuid,
                l.Name,
                l.LocationTypeCode,
                // Entered ballots, including Too Few and other non-Ok statuses.
                // Computer rows count every ballot; counting only Ok here made
                // the location row disagree with the computer row and with VoteCount.
                BallotCount = l.Ballots.Count(),
                VoteCount = l.Ballots.Sum(b => b.Votes.Count),
                VoterCount = _context.People.Count(p => p.ElectionGuid == electionGuid && p.VotingLocationGuid == l.LocationGuid && p.CanVote == true),
                // Any ballot, not the location tally status.
                Status = l.Ballots.Any() ? "Active" : "No Ballots"
            })
            .ToListAsync();

        var locations = locationRows.Select(l => new LocationInfoDto
        {
            LocationGuid = l.LocationGuid,
            LocationName = FormatLocationName(l.Name, l.LocationTypeCode),
            BallotCount = l.BallotCount,
            VoteCount = l.VoteCount,
            VoterCount = l.VoterCount,
            Status = l.Status
        }).ToList();

        var onlineCounts = await CountOnlineBallotStatusesAsync(electionGuid);
        var methodBreakdown = await CountBallotsByMethodAsync(electionGuid, onlineCounts.ProcessedPersonGuids);

        var onlineVotingInfo = new OnlineVotingInfoDto
        {
            // Same window as voter submit and the dashboard. A stored open
            // time alone is not enough, and the setup flag alone is not enough.
            OnlineVotingEnabled = OnlineVotingWindow.IsCurrentlyOpen(
                election.UseOnlineVoting,
                election.OnlineWhenOpen,
                election.OnlineWhenClose),
            OnlineVotingStart = election.OnlineWhenOpen,
            OnlineVotingEnd = election.OnlineWhenClose,
            TotalOnlineBallots = onlineCounts.Total,
            SubmittedOnlineBallots = onlineCounts.Submitted,
            ProcessingOnlineBallots = onlineCounts.Processing,
            PendingOnlineBallots = onlineCounts.Submitted + onlineCounts.Processing,
            PendingOnlineVotedAnotherWay = onlineCounts.VotedAnotherWay,
            ProcessedOnlineBallots = onlineCounts.Processed,
            ConnectedOnlineVoterSessions = _onlineVoterPresenceService.CountSessions(electionGuid),
            AcceptAllRuns = await LoadAcceptAllRunsAsync(electionGuid)
        };

        var totalBallots = await _context.Ballots
            .Where(b => b.Location.ElectionGuid == electionGuid)
            .CountAsync();

        var totalVotes = await _context.Votes
            .Where(v => v.Ballot.Location.ElectionGuid == electionGuid)
            .CountAsync();

        return new MonitorInfoDto
        {
            ElectionGuid = electionGuid,
            Computers = computers,
            Locations = locations,
            OnlineVotingInfo = onlineVotingInfo,
            BallotsByMethod = new VotingMethodBreakdownDto
            {
                InPerson = methodBreakdown.InPerson,
                Mailed = methodBreakdown.Mailed,
                DroppedOff = methodBreakdown.DroppedOff,
                Kiosk = methodBreakdown.Kiosk,
                Online = methodBreakdown.Online
            },
            TotalBallots = totalBallots,
            TotalVotes = totalVotes,
            LastUpdated = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// Refreshes the contact information for a computer in an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="computerCode">The code identifying the computer.</param>
    public async Task RefreshComputerContactAsync(Guid electionGuid, string computerCode)
    {
        // LastContact and Status read ConnectedAt. LastActivity is the stored contact time.
        var now = DateTimeOffset.UtcNow;
        _computerAssignmentService.RecordContact(electionGuid, computerCode);

        if (!string.IsNullOrWhiteSpace(computerCode))
        {
            var code = computerCode.Trim().ToUpperInvariant();
            var computers = await _context.Computers
                .Where(c => c.ElectionGuid == electionGuid && c.ComputerCode.ToUpper() == code)
                .ToListAsync();
            foreach (var computer in computers)
            {
                computer.LastActivity = now;
            }

            if (computers.Count > 0)
            {
                await _context.SaveChangesAsync();
            }
        }

        _logger.LogInformation("Computer {ComputerCode} checked in for election {ElectionGuid}", computerCode, electionGuid);
    }

    /// <summary>
    /// Status counts only from <c>OnlineVotingInfo.Status</c>. No person name,
    /// contact, row id, or WhenStatus — a named or timed list can be paired
    /// with the OL ballots Accept-all creates.
    /// Live rows are people who have not recorded a Front Desk method other
    /// than Online. Total, Submitted, Processing, and Processed (Accepted)
    /// all use that set, so a Processed row for someone who later voted
    /// another way is in none of them. Processed person guids for the method
    /// breakdown still include every Processed row.
    /// </summary>
    private async Task<(
        int Total,
        int Submitted,
        int Processing,
        int Processed,
        int VotedAnotherWay,
        HashSet<Guid> ProcessedPersonGuids)>
        CountOnlineBallotStatusesAsync(Guid electionGuid)
    {
        var rows = await _context.OnlineVotingInfos
            .AsNoTracking()
            .Where(o => o.ElectionGuid == electionGuid)
            .Select(o => new { o.PersonGuid, o.Status })
            .ToListAsync();

        var personGuids = rows.Select(r => r.PersonGuid).Distinct().ToList();
        var votedAnotherWay = (await _context.People
                .AsNoTracking()
                .Where(p => personGuids.Contains(p.PersonGuid))
                .Select(p => new { p.PersonGuid, p.VotingMethod })
                .ToListAsync())
            .Where(p => VotingMethodCodes.IsRecordedOtherThanOnline(p.VotingMethod))
            .Select(p => p.PersonGuid)
            .ToHashSet();

        var live = rows.Where(r => !votedAnotherWay.Contains(r.PersonGuid)).ToList();
        var processedGuids = rows
            .Where(r => OnlineBallotStatus.IsProcessed(r.Status))
            .Select(r => r.PersonGuid)
            .ToHashSet();

        return (
            live.Count(s => !OnlineBallotStatus.IsDraft(s.Status)),
            live.Count(s => OnlineBallotStatus.IsSubmitted(s.Status)),
            live.Count(s => OnlineBallotStatus.IsProcessing(s.Status)),
            live.Count(s => OnlineBallotStatus.IsProcessed(s.Status)),
            rows.Count(s =>
                votedAnotherWay.Contains(s.PersonGuid)
                && (OnlineBallotStatus.IsSubmitted(s.Status)
                    || OnlineBallotStatus.IsProcessing(s.Status))),
            processedGuids);
    }

    private async Task<VotingMethodBreakdown> CountBallotsByMethodAsync(
        Guid electionGuid,
        HashSet<Guid> processedPersonGuids)
    {
        var people = await _context.People
            .AsNoTracking()
            .Where(p => p.ElectionGuid == electionGuid && p.CanVote == true)
            .Select(p => new { p.PersonGuid, p.VotingMethod })
            .ToListAsync();

        return VotingMethodCodes.Count(people.Select(p =>
            (p.VotingMethod, processedPersonGuids.Contains(p.PersonGuid))));
    }

    private async Task<List<AcceptAllOnlineBallotsRunDto>> LoadAcceptAllRunsAsync(Guid electionGuid)
    {
        var logs = await _context.SecurityAuditLogs
            .AsNoTracking()
            .Where(l => l.ElectionGuid == electionGuid
                        && l.EventType == SecurityEventType.OperationalActivity
                        && l.Details != null
                        && l.Details.StartsWith(Backend.Helpers.AcceptAllOnlineBallotsAudit.DetailsPrefix))
            .OrderByDescending(l => l.Timestamp)
            .ToListAsync();

        return logs.Select(Backend.Helpers.AcceptAllOnlineBallotsAudit.ToRunDto).ToList();
    }

    /// <summary>
    /// Active when ConnectedAt is under five minutes old. A connection that
    /// is still open past that is Inactive. Missing means Offline.
    /// </summary>
    private string DetermineComputerStatus(DateTimeOffset? lastContact)
    {
        if (!lastContact.HasValue)
            return "Offline";

        var timeSinceContact = DateTimeOffset.UtcNow - lastContact.Value;
        return timeSinceContact.TotalMinutes < 5 ? "Active" : "Inactive";
    }
}
