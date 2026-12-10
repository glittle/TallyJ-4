using Backend.Configuration;
using Backend.DTOs.Elections;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Helpers;
using Backend.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;

namespace Backend.Tests.UnitTests.Services;

public class OnlineVotingHostGateTests : ServiceTestBase
{
    [Fact]
    public async Task Create_WithOnlineVoting_IsRefusedWhenTheHostDoesNotSupportIt()
    {
        var service = CreateService(supported: false);

        var thrown = await Assert.ThrowsAsync<OnlineVotingUnavailableException>(() =>
            service.CreateElectionAsync(new CreateElectionDto
            {
                Name = "Paper only",
                DateOfElection = DateTime.UtcNow.AddDays(7),
                ElectionType = ElectionTypeCode.LSA,
                NumberToElect = 1,
                UseOnlineVoting = true
            }));

        Assert.Equal(OnlineVotingUnavailableException.MessageKey, thrown.Message);
        Assert.Empty(Context.Elections);
    }

    [Fact]
    public async Task Create_WithoutOnlineVoting_SucceedsWhenTheHostDoesNotSupportIt()
    {
        var service = CreateService(supported: false);

        var created = await service.CreateElectionAsync(new CreateElectionDto
        {
            Name = "Paper only",
            DateOfElection = DateTime.UtcNow.AddDays(7),
            ElectionType = ElectionTypeCode.LSA,
            NumberToElect = 1,
            UseOnlineVoting = false
        });

        Assert.False(created.UseOnlineVoting);
    }

    [Fact]
    public async Task OpeningTheWindow_IsRefusedWhenTheElectionIsFrozen()
    {
        var electionGuid = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = electionGuid,
            Name = "Frozen",
            UseOnlineVoting = true,
            RowVersion = new byte[8]
        });
        Context.ElectionSendControls.Add(new ElectionSendControl
        {
            ElectionGuid = electionGuid,
            SendsFrozen = true
        });
        await Context.SaveChangesAsync();

        var service = CreateService(supported: true);

        await Assert.ThrowsAsync<OnlineVotingSuspendedException>(() =>
            service.UpdateOnlineVotingWindowAsync(electionGuid, new UpdateOnlineVotingWindowDto
            {
                OnlineWhenOpen = DateTimeOffset.UtcNow.AddMinutes(-1),
                OnlineWhenClose = DateTimeOffset.UtcNow.AddHours(1),
                OnlineCloseIsEstimate = false
            }));
    }

    private ElectionService CreateService(bool supported)
    {
        return new ElectionService(
            Context,
            Mock.Of<ILogger<ElectionService>>(),
            Mock.Of<ISignalRNotificationService>(),
            Mock.Of<IHttpContextAccessor>(),
            onlineVotingHost: new StubHost(supported));
    }

    private sealed class StubHost(bool supported) : IOnlineVotingHost
    {
        public bool Supported { get; } = supported;
    }
}
