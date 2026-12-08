using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Moq;
using Backend.DTOs.Computers;
using Backend.DTOs.FrontDesk;
using Backend.DTOs.Results;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Services;

namespace Backend.Tests.UnitTests;

/// <summary>
/// Issue #505: Front Desk check-in stores the desk location on the voter so
/// the monitor's per-location registered count and turnout are not stuck at 0.
/// Turnout matches MonitoringDashboardPage.calculateTurnout:
/// 0 when registered is 0, otherwise round(ballots / registered * 100).
/// </summary>
public class Issue505FrontDeskLocationMonitorTests : ServiceTestBase
{
    private readonly FrontDeskService _frontDesk;
    private readonly TallyService _tally;

    public Issue505FrontDeskLocationMonitorTests()
    {
        _frontDesk = new FrontDeskService(
            Context,
            new Mock<ILogger<FrontDeskService>>().Object,
            new Mock<ISignalRNotificationService>().Object);

        var localizer = new Mock<IStringLocalizer<TallyService>>();
        localizer
            .Setup(l => l[It.IsAny<string>()])
            .Returns((string key) => new LocalizedString(key, key));
        var computers = new Mock<IComputerAssignmentService>();
        computers
            .Setup(s => s.GetActiveComputers(It.IsAny<Guid>()))
            .Returns(Array.Empty<ActiveComputerDto>());
        var presence = new Mock<IOnlineVoterPresenceService>();
        presence.Setup(s => s.CountSessions(It.IsAny<Guid>())).Returns(0);

        _tally = new TallyService(
            Context,
            new Mock<ILogger<TallyService>>().Object,
            new Mock<ISignalRNotificationService>().Object,
            computers.Object,
            presence.Object,
            localizer.Object);
    }

    [Fact]
    public async Task CheckIn_SelectedLocations_MonitorCountsRegisteredAndTurnoutPerLocation()
    {
        var electionGuid = SeedElection();
        var hall = SeedLocation(electionGuid, "Main Hall");
        var centre = SeedLocation(electionGuid, "Community Centre");
        var atHall = SeedVoter(electionGuid, "Ada");
        var atCentre = SeedVoter(electionGuid, "Bea");
        var notCheckedIn = SeedVoter(electionGuid, "Cam");
        SeedBallot(hall.LocationGuid);
        await Context.SaveChangesAsync();

        await CheckIn(electionGuid, atHall, hall.LocationGuid);
        await CheckIn(electionGuid, atCentre, centre.LocationGuid);

        Assert.Equal(hall.LocationGuid, Reload(atHall).VotingLocationGuid);
        Assert.Equal(centre.LocationGuid, Reload(atCentre).VotingLocationGuid);
        Assert.Null(Reload(notCheckedIn).VotingLocationGuid);

        var monitor = await _tally.GetMonitorInfoAsync(electionGuid);
        var hallRow = Assert.Single(monitor.Locations, l => l.LocationName == "Main Hall");
        var centreRow = Assert.Single(monitor.Locations, l => l.LocationName == "Community Centre");

        Assert.Equal(1, hallRow.VoterCount);
        Assert.Equal(1, hallRow.BallotCount);
        Assert.Equal(100, Turnout(hallRow.VoterCount, hallRow.BallotCount));

        Assert.Equal(1, centreRow.VoterCount);
        Assert.Equal(0, centreRow.BallotCount);
        Assert.Equal(0, Turnout(centreRow.VoterCount, centreRow.BallotCount));
    }

    [Fact]
    public async Task CheckIn_SingleLocation_UsesThatLocationWhenNoneIsSent()
    {
        var electionGuid = SeedElection();
        var hall = SeedLocation(electionGuid, "Main Hall");
        var voter = SeedVoter(electionGuid, "Ada");
        await Context.SaveChangesAsync();

        var result = await CheckIn(electionGuid, voter, votingLocationGuid: null);

        Assert.Equal(hall.LocationGuid, result.VotingLocationGuid);
        Assert.Equal(hall.LocationGuid, Reload(voter).VotingLocationGuid);

        var monitor = await _tally.GetMonitorInfoAsync(electionGuid);
        var row = Assert.Single(monitor.Locations);
        Assert.Equal(1, row.VoterCount);
        Assert.Equal(0, row.BallotCount);
        Assert.Equal(0, Turnout(row.VoterCount, row.BallotCount));
    }

    [Fact]
    public async Task CheckIn_OnlineSelected_IsNotStoredOnTheReservedLocation()
    {
        var electionGuid = SeedElection();
        var hall = SeedLocation(electionGuid, "Main Hall");
        var centre = SeedLocation(electionGuid, "Community Centre");
        var online = SeedLocation(electionGuid, "Online", LocationType.Online);
        var imported = SeedLocation(electionGuid, "Imported", LocationType.Imported);
        var atOnline = SeedVoter(electionGuid, "Ada");
        var atImported = SeedVoter(electionGuid, "Bea");
        await Context.SaveChangesAsync();

        var onlineResult = await CheckIn(electionGuid, atOnline, online.LocationGuid);
        var importedResult = await CheckIn(electionGuid, atImported, imported.LocationGuid);

        Assert.Null(onlineResult.VotingLocationGuid);
        Assert.Null(importedResult.VotingLocationGuid);
        Assert.Null(Reload(atOnline).VotingLocationGuid);
        Assert.Null(Reload(atImported).VotingLocationGuid);

        var monitor = await _tally.GetMonitorInfoAsync(electionGuid);
        Assert.Equal(0, Row(monitor, online.LocationGuid).VoterCount);
        Assert.Equal(0, Row(monitor, imported.LocationGuid).VoterCount);
        Assert.Equal(0, Row(monitor, hall.LocationGuid).VoterCount);
        Assert.Equal(0, Row(monitor, centre.LocationGuid).VoterCount);
    }

    [Fact]
    public async Task CheckIn_OnePaperLocationPlusOnline_UsesThePaperLocationWhenNoneIsSelected()
    {
        var electionGuid = SeedElection();
        var hall = SeedLocation(electionGuid, "Online");
        var online = SeedLocation(electionGuid, "Reserved online", LocationType.Online);
        var omitted = SeedVoter(electionGuid, "Ada");
        var selectedOnline = SeedVoter(electionGuid, "Bea");
        await Context.SaveChangesAsync();

        var omittedResult = await CheckIn(electionGuid, omitted, votingLocationGuid: null);
        var selectedResult = await CheckIn(electionGuid, selectedOnline, online.LocationGuid);

        Assert.Equal(hall.LocationGuid, omittedResult.VotingLocationGuid);
        Assert.Equal(hall.LocationGuid, selectedResult.VotingLocationGuid);
        Assert.NotEqual(online.LocationGuid, Reload(selectedOnline).VotingLocationGuid);

        var monitor = await _tally.GetMonitorInfoAsync(electionGuid);
        Assert.Equal(2, Row(monitor, hall.LocationGuid).VoterCount);
        Assert.Equal(0, Row(monitor, online.LocationGuid).VoterCount);
    }

    [Fact]
    public async Task CheckIn_SeveralLocations_LeavesLocationEmptyWhenNoneIsSelected()
    {
        var electionGuid = SeedElection();
        SeedLocation(electionGuid, "Main Hall");
        SeedLocation(electionGuid, "Community Centre");
        var omitted = SeedVoter(electionGuid, "Ada");
        var foreign = SeedVoter(electionGuid, "Bea");
        await Context.SaveChangesAsync();

        var omittedResult = await CheckIn(electionGuid, omitted, votingLocationGuid: null);
        var foreignResult = await CheckIn(electionGuid, foreign, Guid.NewGuid());

        Assert.Null(omittedResult.VotingLocationGuid);
        Assert.Null(foreignResult.VotingLocationGuid);
        Assert.Null(Reload(omitted).VotingLocationGuid);
        Assert.Null(Reload(foreign).VotingLocationGuid);

        var monitor = await _tally.GetMonitorInfoAsync(electionGuid);
        Assert.All(monitor.Locations, row =>
        {
            Assert.Equal(0, row.VoterCount);
            Assert.Equal(0, Turnout(row.VoterCount, row.BallotCount));
        });
    }

    private static int Turnout(int registered, int ballots) =>
        registered == 0 ? 0 : (int)Math.Round(ballots * 100.0 / registered);

    private Guid SeedElection()
    {
        var electionGuid = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = electionGuid,
            Name = "Location check-in",
            NumberToElect = 1,
            ElectionType = "LSA",
            ElectionStage = ElectionStage.GatheringBallots,
            RowVersion = new byte[8]
        });
        return electionGuid;
    }

    private Location SeedLocation(Guid electionGuid, string name, LocationType? type = null)
    {
        var location = new Location
        {
            ElectionGuid = electionGuid,
            LocationGuid = Guid.NewGuid(),
            Name = name,
            LocationTypeCode = type?.ToString()
        };
        Context.Locations.Add(location);
        return location;
    }

    private static LocationInfoDto Row(MonitorInfoDto monitor, Guid locationGuid) =>
        Assert.Single(monitor.Locations, l => l.LocationGuid == locationGuid);

    private Person SeedVoter(Guid electionGuid, string firstName)
    {
        var person = new Person
        {
            PersonGuid = Guid.NewGuid(),
            ElectionGuid = electionGuid,
            FirstName = firstName,
            LastName = "Voter",
            CanVote = true,
            RowVersion = new byte[8]
        };
        Context.People.Add(person);
        return person;
    }

    private void SeedBallot(Guid locationGuid)
    {
        Context.Ballots.Add(new Ballot
        {
            LocationGuid = locationGuid,
            BallotGuid = Guid.NewGuid(),
            StatusCode = BallotStatus.Ok,
            ComputerCode = "A",
            BallotNumAtComputer = 1,
            RowVersion = new byte[8]
        });
    }

    private Task<FrontDeskVoterDto> CheckIn(Guid electionGuid, Person person, Guid? votingLocationGuid)
    {
        return _frontDesk.CheckInVoterAsync(electionGuid, new CheckInVoterDto
        {
            PersonGuid = person.PersonGuid,
            VotingMethod = "P",
            Teller1 = "Ada",
            VotingLocationGuid = votingLocationGuid
        });
    }

    private Person Reload(Person person) =>
        Context.People.Single(p => p.PersonGuid == person.PersonGuid);
}
