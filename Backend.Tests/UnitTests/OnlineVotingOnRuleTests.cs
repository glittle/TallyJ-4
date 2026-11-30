using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Moq;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Services;

namespace Backend.Tests.UnitTests;

/// <summary>
/// Monitor, dashboard live stats, and the election list share
/// <see cref="Backend.Helpers.OnlineVotingWindow.IsCurrentlyOpen"/>.
/// </summary>
public class OnlineVotingOnRuleTests : ServiceTestBase
{
    private readonly Guid _userId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private readonly TallyService _tally;
    private readonly DashboardService _dashboard;
    private readonly ElectionService _elections;

    public OnlineVotingOnRuleTests()
    {
        var localizer = new Mock<IStringLocalizer<TallyService>>();
        localizer
            .Setup(l => l[It.IsAny<string>()])
            .Returns((string key) => new LocalizedString(key, key));
        var computers = new Mock<IComputerAssignmentService>();
        computers
            .Setup(s => s.GetActiveComputers(It.IsAny<Guid>()))
            .Returns(Array.Empty<Backend.DTOs.Computers.ActiveComputerDto>());
        var presence = new Mock<IOnlineVoterPresenceService>();
        presence.Setup(s => s.CountSessions(It.IsAny<Guid>())).Returns(0);

        _tally = new TallyService(
            Context,
            new Mock<ILogger<TallyService>>().Object,
            new Mock<ISignalRNotificationService>().Object,
            computers.Object,
            presence.Object,
            localizer.Object);

        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, _userId.ToString())
            ], "test"))
        };
        var accessor = new Mock<IHttpContextAccessor>();
        accessor.Setup(a => a.HttpContext).Returns(http);

        _dashboard = new DashboardService(
            Context,
            new Mock<ILogger<DashboardService>>().Object,
            accessor.Object);
        _elections = new ElectionService(
            Context,
            new Mock<ILogger<ElectionService>>().Object,
            new Mock<ISignalRNotificationService>().Object,
            accessor.Object);
    }

    [Fact]
    public async Task OpenWindow_IsOn_ForMonitorDashboardAndElectionList()
    {
        var guid = await AddElection(useOnlineVoting: true, openHoursFromNow: -1, closeHoursFromNow: 1);

        Assert.True((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.True(await LiveStatsOn(guid));
        Assert.True((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    [Fact]
    public async Task SetupFlagWithoutAReachedOpenTime_IsOffEverywhere()
    {
        var guid = await AddElection(useOnlineVoting: true, openHoursFromNow: null, closeHoursFromNow: null);

        Assert.False((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.False(await LiveStatsOn(guid));
        Assert.False((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    [Fact]
    public async Task StoredOpenTimeWithTheFlagOff_IsOffEverywhere()
    {
        var guid = await AddElection(useOnlineVoting: false, openHoursFromNow: -2, closeHoursFromNow: 2);

        Assert.False((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.False(await LiveStatsOn(guid));
        Assert.False((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    [Fact]
    public async Task OpenTimeStillAhead_IsOffEverywhere()
    {
        var guid = await AddElection(useOnlineVoting: true, openHoursFromNow: 2, closeHoursFromNow: 4);

        Assert.False((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.False(await LiveStatsOn(guid));
        Assert.False((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    [Fact]
    public async Task CloseTimeAlreadyReached_IsOffEverywhere()
    {
        var guid = await AddElection(useOnlineVoting: true, openHoursFromNow: -4, closeHoursFromNow: -1);

        Assert.False((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.False(await LiveStatsOn(guid));
        Assert.False((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    [Fact]
    public async Task OpenTimeReachedAndCloseUnset_IsOnEverywhere()
    {
        var guid = await AddElection(useOnlineVoting: true, openHoursFromNow: -1, closeHoursFromNow: null);

        Assert.True((await _tally.GetMonitorInfoAsync(guid)).OnlineVotingInfo.OnlineVotingEnabled);
        Assert.True(await LiveStatsOn(guid));
        Assert.True((await _elections.GetElectionsAsync()).Items.Single().IsOnlineVotingEnabled);
    }

    private async Task<bool> LiveStatsOn(Guid electionGuid)
    {
        var stats = await _dashboard.GetElectionLiveStatsAsync(electionGuid);
        var prop = stats.GetType().GetProperty("onlineVotingActive");
        Assert.NotNull(prop);
        return Assert.IsType<bool>(prop!.GetValue(stats));
    }

    private async Task<Guid> AddElection(bool useOnlineVoting, double? openHoursFromNow, double? closeHoursFromNow)
    {
        var guid = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Context.Elections.Add(new Election
        {
            ElectionGuid = guid,
            Name = guid.ToString(),
            ElectionStage = ElectionStage.GatheringBallots,
            UseOnlineVoting = useOnlineVoting,
            OnlineWhenOpen = openHoursFromNow == null ? null : now.AddHours(openHoursFromNow.Value),
            OnlineWhenClose = closeHoursFromNow == null ? null : now.AddHours(closeHoursFromNow.Value),
            RowVersion = new byte[8]
        });
        Context.JoinElectionUsers.Add(new JoinElectionUser
        {
            ElectionGuid = guid,
            UserId = _userId,
            Role = "Owner"
        });
        await Context.SaveChangesAsync();
        return guid;
    }
}
