using Backend.Configuration;
using Backend.DTOs.OnlineVoting;
using Backend.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public partial class OnlineVotingService
{
    /// <inheritdoc/>
    public async Task<bool> ElectionOffersOnlineVotingAsync(Guid electionGuid)
    {
        if (!SignInCapabilities.Evaluate(_configuration, _hostEnvironment).OnlineVotingSupported)
        {
            return false;
        }

        var enabled = await _context.Elections
            .AsNoTracking()
            .Where(election => election.ElectionGuid == electionGuid)
            .Select(election => (bool?)election.UseOnlineVoting)
            .FirstOrDefaultAsync();
        if (enabled != true)
        {
            return false;
        }

        return !await OwnerRestrictionQueries.ElectionBlocksOnlineVotingAsync(_context, electionGuid);
    }

    /// <inheritdoc/>
    public async Task<bool> ElectionAllowsKioskBallotAsync(Guid electionGuid)
    {
        if (!SignInCapabilities.Evaluate(_configuration, _hostEnvironment).OnlineVotingSupported)
        {
            return false;
        }

        var enabled = await _context.Elections
            .AsNoTracking()
            .Where(election => election.ElectionGuid == electionGuid)
            .Select(election => (bool?)election.UseOnlineVoting)
            .FirstOrDefaultAsync();
        return enabled == true;
    }

    /// <inheritdoc/>
    public async Task<OnlineElectionInfoDto?> GetElectionInfoAsync(Guid electionGuid)
    {
        var election = await _context.Elections
            .Where(e => e.ElectionGuid == electionGuid)
            .FirstOrDefaultAsync();

        if (election == null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var isOpen = OnlineVotingWindow.IsCurrentlyOpen(
            election.UseOnlineVoting,
            election.OnlineWhenOpen,
            election.OnlineWhenClose,
            now);

        return new OnlineElectionInfoDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            Convenor = election.Convenor,
            DateOfElection = election.DateOfElection,
            NumberToElect = election.NumberToElect,
            OnlineWhenOpen = election.OnlineWhenOpen,
            OnlineWhenClose = election.OnlineWhenClose,
            IsOpen = isOpen,
            Instructions = $"voting.election.instructions:{election.NumberToElect ?? 9}",
            OnlineSelectionProcess = election.OnlineSelectionProcess
        };
    }

    /// <inheritdoc/>
    public async Task<List<OnlinePersonDto>> GetPeopleAsync(Guid electionGuid)
    {
        var people = await _context.People
            .Where(p => p.ElectionGuid == electionGuid && p.CanReceiveVotes == true)
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .ToListAsync();

        return people.Select(p => new OnlinePersonDto
        {
            PersonGuid = p.PersonGuid,
            FullName = p.FullName ?? "",
            Area = p.Area,
            OtherInfo = p.OtherInfo
        }).ToList();
    }

    /// <inheritdoc/>
    public async Task<List<AvailableElectionDto>> GetAvailableElectionsAsync(string voterId)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;

            var parsedKiosk = KioskCodeLifetime.TryParseVoterId(
                voterId, out var kioskElection, out var kioskCode);

            // Find all elections where this voter is registered (by email, phone, or kiosk code)
            var personElections = await _context.People
                .Where(p => p.Email == voterId || p.Phone == voterId || p.KioskCode == voterId
                    || (parsedKiosk && p.ElectionGuid == kioskElection && p.KioskCode == kioskCode))
                .Join(_context.Elections,
                    person => person.ElectionGuid,
                    election => election.ElectionGuid,
                    (person, election) => new { Person = person, Election = election })
                .GroupBy(x => x.Election.ElectionGuid)
                .Select(g => g.First())
                .ToListAsync();

            // Look up OnlineVotingInfo for each person
            var personGuids = personElections.Select(x => x.Person.PersonGuid).ToList();
            var electionGuids = personElections.Select(x => x.Election.ElectionGuid).ToList();

            var flaggedElections = await OwnerRestrictionQueries.OnlineVotingBlockedElectionIdsAsync(
                _context,
                electionGuids);

            var votingInfos = await _context.OnlineVotingInfos
                .Where(ovi => personGuids.Contains(ovi.PersonGuid) && electionGuids.Contains(ovi.ElectionGuid))
                .ToListAsync();

            var result = personElections.Select(x =>
            {
                var hasOnlineVoting = x.Election.UseOnlineVoting;
                var matchedByKiosk = parsedKiosk
                    && x.Person.ElectionGuid == kioskElection
                    && string.Equals(x.Person.KioskCode, kioskCode, StringComparison.OrdinalIgnoreCase);
                var isOpen = (matchedByKiosk || !flaggedElections.Contains(x.Election.ElectionGuid))
                             && OnlineVotingWindow.IsCurrentlyOpen(
                                 hasOnlineVoting,
                                 x.Election.OnlineWhenOpen,
                                 x.Election.OnlineWhenClose,
                                 now);

                var votingInfo = votingInfos
                    .Where(ovi => ovi.ElectionGuid == x.Election.ElectionGuid && ovi.PersonGuid == x.Person.PersonGuid)
                    .OrderByDescending(ovi => ovi.WhenBallotCreated)
                    .FirstOrDefault();

                return new AvailableElectionDto
                {
                    ElectionGuid = x.Election.ElectionGuid,
                    Name = x.Election.Name,
                    Convenor = x.Election.Convenor,
                    OnlineWhenOpen = x.Election.OnlineWhenOpen,
                    OnlineWhenClose = x.Election.OnlineWhenClose,
                    OnlineCloseIsEstimate = x.Election.OnlineCloseIsEstimate,
                    DateOfElection = x.Election.DateOfElection,
                    IsOpen = isOpen,
                    HasOnlineVoting = hasOnlineVoting,
                    HasVoted = x.Person.HasOnlineBallot == true
                               || VotingMethodCodes.IsRecordedOtherThanOnline(x.Person.VotingMethod),
                    VoterName = x.Person.FullName,
                    BallotStatus = votingInfo?.Status,
                    WhenBallotStatus = votingInfo?.WhenStatus,
                    CanChangeVote = (votingInfo == null || !CannotChangeOnlineVote(votingInfo))
                                    && !VotingMethodCodes.IsRecordedOtherThanOnline(x.Person.VotingMethod)
                };
            })
            .OrderBy(e => !e.IsOpen)
            .ThenBy(e => e.Name)
            .ToList();

            result = result.Where(e => e.IsOpen).ToList();

            _logger.LogInformation("Found {Count} available elections", result.Count);

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting available elections");
            return new List<AvailableElectionDto>();
        }
    }
}
