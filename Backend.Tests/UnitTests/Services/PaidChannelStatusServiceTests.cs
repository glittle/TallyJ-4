using Backend.Configuration;
using Backend.DTOs.Elections;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Backend.Tests.UnitTests.Services;

/// <summary>
/// Owner-facing reason when a co-owner is frozen or not approved.
/// </summary>
public class PaidChannelStatusServiceTests : ServiceTestBase
{
    private readonly Guid _electionId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _coOwnerId = Guid.NewGuid();

    public PaidChannelStatusServiceTests()
    {
        Context.Elections.Add(new Election
        {
            ElectionGuid = _electionId,
            Name = "Co-owned election",
            ElectionStage = ElectionStage.SettingUp,
            RowVersion = new byte[8]
        });
        Context.JoinElectionUsers.AddRange(
            new JoinElectionUser { ElectionGuid = _electionId, UserId = _ownerId, Role = "Admin" },
            new JoinElectionUser { ElectionGuid = _electionId, UserId = _coOwnerId, Role = "Owner" });
        Context.SaveChanges();
    }

    [Fact]
    public async Task FrozenCoOwner_ShowsFrozen()
    {
        Context.OwnerSendControls.AddRange(
            new OwnerSendControl { UserId = _ownerId, PaidSendsApproved = true },
            new OwnerSendControl { UserId = _coOwnerId, PaidSendsApproved = true, SendsFrozen = true });
        await Context.SaveChangesAsync();

        var dto = await ApplyAsync();

        Assert.Equal(PaidChannelStatus.Frozen, dto.PaidChannelBlockReason);
    }

    [Fact]
    public async Task UnapprovedCoOwner_DoesNotBlock_WhenAnotherOwnerIsApproved()
    {
        Context.OwnerSendControls.Add(new OwnerSendControl { UserId = _ownerId, PaidSendsApproved = true });
        await Context.SaveChangesAsync();

        var dto = await ApplyAsync();

        Assert.Null(dto.PaidChannelBlockReason);
    }

    [Fact]
    public async Task ApprovedOwner_ClearsOnlineVotingBlock_WhenACoAdminIsStillInReview()
    {
        Context.OwnerSendControls.AddRange(
            new OwnerSendControl
            {
                UserId = _ownerId,
                RestrictionStatus = OwnerRestrictionStatus.Approved,
                PaidSendsApproved = true
            },
            new OwnerSendControl
            {
                UserId = _coOwnerId,
                RestrictionStatus = OwnerRestrictionStatus.ReviewRequested,
                PaidSendsApproved = false
            });
        await Context.SaveChangesAsync();

        var dto = await ApplyAsync();

        Assert.Null(dto.PaidChannelBlockReason);
        Assert.False(dto.OnlineVotingSuspended);
    }

    [Fact]
    public async Task ReviewRequestedOwners_BlockOnlineVoting_UntilOneIsApproved()
    {
        Context.OwnerSendControls.AddRange(
            new OwnerSendControl
            {
                UserId = _ownerId,
                RestrictionStatus = OwnerRestrictionStatus.ReviewRequested,
                PaidSendsApproved = false
            },
            new OwnerSendControl
            {
                UserId = _coOwnerId,
                RestrictionStatus = OwnerRestrictionStatus.Restricted,
                PaidSendsApproved = false
            });
        await Context.SaveChangesAsync();

        var blocked = await ApplyAsync();
        Assert.Equal(PaidChannelStatus.OwnerRestricted, blocked.PaidChannelBlockReason);
        Assert.True(blocked.OnlineVotingSuspended);

        var owner = await Context.OwnerSendControls
            .Where(row => row.UserId == _ownerId)
            .SingleAsync();
        owner.RestrictionStatus = OwnerRestrictionStatus.Approved;
        owner.PaidSendsApproved = true;
        await Context.SaveChangesAsync();

        var opened = await ApplyAsync();
        Assert.Null(opened.PaidChannelBlockReason);
        Assert.False(opened.OnlineVotingSuspended);
    }

    [Fact]
    public async Task EveryCoOwnerApproved_ShowsNoBlock()
    {
        Context.OwnerSendControls.AddRange(
            new OwnerSendControl { UserId = _ownerId, PaidSendsApproved = true },
            new OwnerSendControl { UserId = _coOwnerId, PaidSendsApproved = true });
        await Context.SaveChangesAsync();

        var dto = await ApplyAsync();

        Assert.Null(dto.PaidChannelBlockReason);
    }

    [Fact]
    public async Task ApplyAsync_ReusesCachedStatusUntilTheLifetimeEnds()
    {
        Context.ElectionSendControls.Add(new ElectionSendControl
        {
            ElectionGuid = _electionId,
            SendsFrozen = true
        });
        await Context.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new PaidChannelStatusService(
            Context,
            new FixedClock(),
            Options.Create(new AntiAbuseOptions()),
            cache);

        var first = new ElectionDto { Name = "Co-owned election" };
        await service.ApplyAsync(_electionId, first);
        Assert.Equal(PaidChannelStatus.Frozen, first.PaidChannelBlockReason);

        var control = await Context.ElectionSendControls.SingleAsync();
        control.SendsFrozen = false;
        await Context.SaveChangesAsync();

        var second = new ElectionDto { Name = "Co-owned election" };
        await service.ApplyAsync(_electionId, second);
        Assert.Equal(PaidChannelStatus.Frozen, second.PaidChannelBlockReason);

        var refreshed = new ElectionDto { Name = "Co-owned election" };
        await service.ApplyAsync(_electionId, refreshed, bypassCache: true);
        Assert.Equal(PaidChannelStatus.NotApproved, refreshed.PaidChannelBlockReason);
    }

    [Fact]
    public async Task ApplyAsync_CachesEachElectionSeparately()
    {
        var otherElection = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = otherElection,
            Name = "Second election",
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        Context.ElectionSendControls.Add(new ElectionSendControl
        {
            ElectionGuid = _electionId,
            SendsFrozen = true
        });
        await Context.SaveChangesAsync();

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var service = new PaidChannelStatusService(
            Context,
            new FixedClock(),
            Options.Create(new AntiAbuseOptions()),
            cache);

        var frozen = new ElectionDto { Name = "Co-owned election" };
        await service.ApplyAsync(_electionId, frozen);
        var other = new ElectionDto { Name = "Second election" };
        await service.ApplyAsync(otherElection, other);

        Assert.Equal(PaidChannelStatus.Frozen, frozen.PaidChannelBlockReason);
        Assert.NotEqual(PaidChannelStatus.Frozen, other.PaidChannelBlockReason);
    }

    private async Task<ElectionDto> ApplyAsync()
    {
        var service = new PaidChannelStatusService(
            Context,
            new FixedClock(),
            Options.Create(new AntiAbuseOptions()));
        var dto = new ElectionDto { Name = "Co-owned election" };
        await service.ApplyAsync(_electionId, dto);
        return dto;
    }

    private sealed class FixedClock : ICodeSendClock
    {
        public DateTimeOffset UtcNow { get; } = new(2026, 10, 7, 12, 0, 0, TimeSpan.Zero);

        public DateOnly UtcDate => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }
}
