using System.Security.Claims;
using Backend.Authorization;
using Backend.Configuration;
using Backend.Entities;
using Backend.Helpers;
using Backend.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Moq;

namespace Backend.Tests.UnitTests;

public class ElectionAccessEvaluatorTests : ServiceTestBase
{
    [Fact]
    public async Task EvaluateAsync_WithoutRowLookup_StillAllowsAMember_AndDoesNotReportExistence()
    {
        var electionId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = electionId,
            Name = "Membership",
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        Context.JoinElectionUsers.Add(new JoinElectionUser
        {
            ElectionGuid = electionId,
            UserId = userId,
            Role = "Teller"
        });
        await Context.SaveChangesAsync();

        var evaluator = CreateEvaluator();
        var user = Principal(userId);

        var lookedUp = await evaluator.EvaluateAsync(
            user,
            electionId,
            ElectionAccessPolicies.ElectionAccess,
            lookupElectionRow: true);
        var skipped = await evaluator.EvaluateAsync(
            user,
            electionId,
            ElectionAccessPolicies.ElectionAccess,
            lookupElectionRow: false);

        Assert.True(lookedUp.Allowed);
        Assert.True(lookedUp.ElectionExists);
        Assert.True(skipped.Allowed);
        Assert.Null(skipped.ElectionExists);
    }

    [Fact]
    public async Task EvaluateAsync_WithoutRowLookup_DeniesAGuestForAnotherElection()
    {
        var tokenElection = Guid.NewGuid();
        var requested = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = tokenElection,
            Name = "Guest election",
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var identity = new ClaimsIdentity(
            [
                new Claim(GuestTellerClaims.GuestTellerFlagClaimType, "true"),
                new Claim(GuestTellerClaims.AuthMethodClaimType, GuestTellerClaims.AccessCodeAuthMethod),
                new Claim("electionGuid", tokenElection.ToString())
            ],
            "TestAuth");
        var outcome = await CreateEvaluator().EvaluateAsync(
            new ClaimsPrincipal(identity),
            requested,
            ElectionAccessPolicies.ElectionAccess,
            lookupElectionRow: false);

        Assert.False(outcome.Allowed);
        Assert.Null(outcome.ElectionExists);
    }

    [Fact]
    public async Task EvaluateAsync_WithoutRowLookup_DeniesATellerOnFullTellerAccess()
    {
        var electionId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = electionId,
            Name = "Teller election",
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        Context.JoinElectionUsers.Add(new JoinElectionUser
        {
            ElectionGuid = electionId,
            UserId = userId,
            Role = "Teller"
        });
        await Context.SaveChangesAsync();

        var outcome = await CreateEvaluator().EvaluateAsync(
            Principal(userId),
            electionId,
            ElectionAccessPolicies.FullTellerAccess,
            lookupElectionRow: false);

        Assert.False(outcome.Allowed);
        Assert.Null(outcome.ElectionExists);
    }

    [Fact]
    public async Task EvaluateAsync_WithoutRowLookup_DeniesAMemberOfAnotherElection()
    {
        var memberOf = Guid.NewGuid();
        var requested = Guid.NewGuid();
        var userId = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = memberOf,
            Name = "Other election",
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        Context.JoinElectionUsers.Add(new JoinElectionUser
        {
            ElectionGuid = memberOf,
            UserId = userId,
            Role = "Owner"
        });
        await Context.SaveChangesAsync();

        var outcome = await CreateEvaluator().EvaluateAsync(
            Principal(userId),
            requested,
            ElectionAccessPolicies.ElectionAccess,
            lookupElectionRow: false);

        Assert.False(outcome.Allowed);
        Assert.Null(outcome.ElectionExists);
    }

    [Fact]
    public async Task EvaluateAsync_WithoutRowLookup_DeniesANonMember()
    {
        var evaluator = CreateEvaluator();
        var outcome = await evaluator.EvaluateAsync(
            Principal(Guid.NewGuid()),
            Guid.NewGuid(),
            ElectionAccessPolicies.ElectionAccess,
            lookupElectionRow: false);

        Assert.False(outcome.Allowed);
        Assert.Null(outcome.ElectionExists);
    }

    private ElectionAccessEvaluator CreateEvaluator()
    {
        var store = new Mock<IUserStore<AppUser>>();
        var users = new Mock<UserManager<AppUser>>(
            store.Object, null!, null!, null!, null!, null!, null!, null!, null!);
        users.Setup(manager => manager.FindByIdAsync(It.IsAny<string>()))
            .ReturnsAsync((string id) => new AppUser { Id = id });
        users.Setup(manager => manager.IsInRoleAsync(It.IsAny<AppUser>(), "Admin"))
            .ReturnsAsync(false);
        return new ElectionAccessEvaluator(
            Context,
            users.Object,
            Options.Create(new SuperAdminSettings { Emails = [] }));
    }

    private static ClaimsPrincipal Principal(Guid userId)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            "TestAuth");
        return new ClaimsPrincipal(identity);
    }
}
