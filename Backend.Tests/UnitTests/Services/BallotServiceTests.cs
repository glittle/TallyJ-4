using Microsoft.Extensions.Logging;
using Moq;
using Backend.DTOs.Ballots;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Services;

namespace Backend.Tests.UnitTests.Services;

public class BallotServiceTests : ServiceTestBase
{
    private readonly BallotService _service;
    private readonly Mock<ILogger<BallotService>> _loggerMock;

    private static readonly Guid ElectionGuid = Guid.NewGuid();
    private static readonly Guid LocationGuid = Guid.NewGuid();
    private static readonly Guid BallotGuid = Guid.NewGuid();

    public BallotServiceTests()
    {
        _loggerMock = new Mock<ILogger<BallotService>>();
        _service = new BallotService(Context, _loggerMock.Object);
        SeedElectionGraph();
    }

    private void SeedElectionGraph(BallotStatus status = BallotStatus.Review)
    {
        var election = new Election
        {
            RowId = 1,
            ElectionGuid = ElectionGuid,
            Name = "Test Election",
            NumberToElect = 3,
            ElectionType = "Loc",
            RowVersion = new byte[8]
        };
        var location = new Location
        {
            RowId = 1,
            LocationGuid = LocationGuid,
            ElectionGuid = ElectionGuid,
            Name = "Test Location"
        };
        var ballot = new Ballot
        {
            RowId = 1,
            BallotGuid = BallotGuid,
            LocationGuid = LocationGuid,
            StatusCode = status,
            ComputerCode = "A",
            BallotNumAtComputer = 1,
            RowVersion = new byte[8]
        };

        Context.Elections.Add(election);
        Context.Locations.Add(location);
        Context.Ballots.Add(ballot);
        Context.SaveChanges();
    }

    [Fact]
    public async Task CreateBallotAsync_UsesRequestedLocation_WhenOnlineLocationExistsFirst()
    {
        var onlineLocationGuid = Guid.NewGuid();
        var hallLocationGuid = Guid.NewGuid();
        Context.Locations.Add(new Location
        {
            RowId = 2,
            LocationGuid = onlineLocationGuid,
            ElectionGuid = ElectionGuid,
            Name = "Online",
            LocationTypeCode = nameof(LocationType.Online),
            SortOrder = 999
        });
        Context.Locations.Add(new Location
        {
            RowId = 3,
            LocationGuid = hallLocationGuid,
            ElectionGuid = ElectionGuid,
            Name = "Main Hall"
        });
        await Context.SaveChangesAsync();

        var result = await _service.CreateBallotAsync(new CreateBallotDto
        {
            ElectionGuid = ElectionGuid,
            LocationGuid = hallLocationGuid,
            ComputerCode = "A",
            Teller1 = "Alice"
        });

        Assert.Equal(hallLocationGuid, result.LocationGuid);
        Assert.Equal("Main Hall", result.LocationName);
        Assert.Equal("A", result.ComputerCode);
        Assert.Equal(0, result.VoteCount);
        Assert.Empty(result.Votes);
        Assert.Equal(hallLocationGuid, Context.Ballots.Single(b => b.BallotGuid == result.BallotGuid).LocationGuid);
    }

    [Fact]
    public async Task CreateBallotAsync_OnlineLocation_Throws()
    {
        var onlineLocationGuid = Guid.NewGuid();
        Context.Locations.Add(new Location
        {
            RowId = 2,
            LocationGuid = onlineLocationGuid,
            ElectionGuid = ElectionGuid,
            Name = "Online",
            LocationTypeCode = nameof(LocationType.Online)
        });
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = onlineLocationGuid,
                ComputerCode = "A",
                Teller1 = "Alice"
            }));

        Assert.Equal("Ballots cannot be created at the Online location", ex.Message);
        Assert.Equal(1, Context.Ballots.Count());
    }

    [Fact]
    public async Task CreateBallotAsync_ImportedLocation_Throws()
    {
        var importedLocationGuid = Guid.NewGuid();
        Context.Locations.Add(new Location
        {
            RowId = 2,
            LocationGuid = importedLocationGuid,
            ElectionGuid = ElectionGuid,
            Name = "Imported",
            LocationTypeCode = nameof(LocationType.Imported)
        });
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = importedLocationGuid,
                ComputerCode = "A",
                Teller1 = "Alice"
            }));

        Assert.Equal("Ballots cannot be created at the Imported location", ex.Message);
        Assert.Equal(1, Context.Ballots.Count());
    }

    [Fact]
    public async Task CreateBallotAsync_UnknownLocation_Throws()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = Guid.NewGuid(),
                ComputerCode = "A",
                Teller1 = "Alice"
            }));

        Assert.Equal("Location not found", ex.Message);
        Assert.Equal(1, Context.Ballots.Count());
    }

    [Fact]
    public async Task CreateBallotAsync_LocationFromAnotherElection_Throws()
    {
        var otherElectionGuid = Guid.NewGuid();
        var otherLocationGuid = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            RowId = 2,
            ElectionGuid = otherElectionGuid,
            Name = "Other Election",
            NumberToElect = 3,
            ElectionType = "Loc",
            RowVersion = new byte[8]
        });
        Context.Locations.Add(new Location
        {
            RowId = 2,
            LocationGuid = otherLocationGuid,
            ElectionGuid = otherElectionGuid,
            Name = "Other Hall"
        });
        await Context.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = otherLocationGuid,
                ComputerCode = "A",
                Teller1 = "Alice"
            }));

        Assert.Equal("Location not found", ex.Message);
    }

    [Fact]
    public async Task UpdateBallotAsync_ReviewBallotWithoutClearNeedsReview_KeepsReview()
    {
        var result = await _service.UpdateBallotAsync(BallotGuid, new UpdateBallotDto
        {
            StatusCode = BallotStatus.Ok,
            Teller1 = "Alice"
        });

        Assert.NotNull(result);
        Assert.Equal(BallotStatus.Review, result.StatusCode);
        Assert.Equal("Alice", result.Teller1);
        Assert.Equal(BallotStatus.Review, Context.Ballots.Single().StatusCode);
    }

    [Fact]
    public async Task UpdateBallotAsync_ClearNeedsReview_ReEvaluatesStatus()
    {
        var result = await _service.UpdateBallotAsync(BallotGuid, new UpdateBallotDto
        {
            StatusCode = BallotStatus.Review,
            ClearNeedsReview = true
        });

        Assert.NotNull(result);
        Assert.Equal(BallotStatus.Empty, result.StatusCode);
        Assert.Equal(BallotStatus.Empty, Context.Ballots.Single().StatusCode);
    }

    [Fact]
    public async Task UpdateBallotAsync_ClearNeedsReview_OnNonReviewBallot_Throws()
    {
        Context.Ballots.Single().StatusCode = BallotStatus.Ok;
        await Context.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateBallotAsync(BallotGuid, new UpdateBallotDto
            {
                StatusCode = BallotStatus.Review,
                ClearNeedsReview = true
            }));
    }

    [Fact]
    public async Task UpdateBallotAsync_MarkNeedsReview_SetsReview()
    {
        Context.Ballots.Single().StatusCode = BallotStatus.Empty;
        await Context.SaveChangesAsync();

        var result = await _service.UpdateBallotAsync(BallotGuid, new UpdateBallotDto
        {
            StatusCode = BallotStatus.Review
        });

        Assert.NotNull(result);
        Assert.Equal(BallotStatus.Review, result.StatusCode);
    }

    [Fact]
    public async Task CreateBallotAsync_NumbersByComputer_IgnoresOtherComputers()
    {
        Context.Ballots.Add(new Ballot
        {
            RowId = 2,
            BallotGuid = Guid.NewGuid(),
            LocationGuid = LocationGuid,
            StatusCode = BallotStatus.Ok,
            ComputerCode = "OL",
            BallotNumAtComputer = 40,
            BallotCode = "OL40",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var otherComputer = await _service.CreateBallotAsync(new CreateBallotDto
        {
            ElectionGuid = ElectionGuid,
            LocationGuid = LocationGuid,
            ComputerCode = "B",
            Teller1 = "Ada"
        });
        var sameComputer = await _service.CreateBallotAsync(new CreateBallotDto
        {
            ElectionGuid = ElectionGuid,
            LocationGuid = LocationGuid,
            ComputerCode = "A",
            Teller1 = "Ada"
        });

        Assert.Equal(1, otherComputer.BallotNumAtComputer);
        Assert.Equal("B1", otherComputer.BallotCode);
        Assert.Equal(2, sameComputer.BallotNumAtComputer);
        Assert.Equal("A2", sameComputer.BallotCode);
        Assert.Equal(1, Context.Locations.Count(l => l.ElectionGuid == ElectionGuid));
    }

    [Fact]
    public async Task CreateBallotAsync_FinalizedElection_MissingLocation_StillThrowsLocked()
    {
        SetElectionStage(ElectionStage.Finalized);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = Guid.NewGuid(),
                ComputerCode = "B",
                Teller1 = "Ada"
            }));

        Assert.Equal(ElectionStageMessageKeys.FinalizedWriteBlocked, ex.Message);
        Assert.Equal(1, Context.Ballots.Count());
    }

    [Fact]
    public async Task CreateBallotAsync_FinalizedElection_Throws()
    {
        SetElectionStage(ElectionStage.Finalized);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.CreateBallotAsync(new CreateBallotDto
            {
                ElectionGuid = ElectionGuid,
                LocationGuid = LocationGuid,
                ComputerCode = "B",
                Teller1 = "Ada"
            }));

        Assert.Equal(ElectionStageMessageKeys.FinalizedWriteBlocked, ex.Message);
        Assert.Equal(1, Context.Ballots.Count());
    }

    [Fact]
    public async Task CreateBallotAsync_ProcessingBallots_Succeeds()
    {
        SetElectionStage(ElectionStage.ProcessingBallots);

        var result = await _service.CreateBallotAsync(new CreateBallotDto
        {
            ElectionGuid = ElectionGuid,
            LocationGuid = LocationGuid,
            ComputerCode = "B",
            Teller1 = "Ada"
        });

        Assert.Equal("B", result.ComputerCode);
        Assert.Equal(2, Context.Ballots.Count());
    }

    [Fact]
    public async Task UpdateBallotAsync_FinalizedElection_Throws()
    {
        SetElectionStage(ElectionStage.Finalized);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.UpdateBallotAsync(BallotGuid, new UpdateBallotDto
            {
                Teller1 = "Changed"
            }));

        Assert.Equal(ElectionStageMessageKeys.FinalizedWriteBlocked, ex.Message);
    }

    [Fact]
    public async Task DeleteBallotAsync_FinalizedElection_Throws()
    {
        SetElectionStage(ElectionStage.Finalized);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _service.DeleteBallotAsync(BallotGuid));

        Assert.Equal(ElectionStageMessageKeys.FinalizedWriteBlocked, ex.Message);
        Assert.Single(Context.Ballots);
    }

    [Fact]
    public async Task GetBallotsByElectionAsync_FinalizedElection_StillReads()
    {
        SetElectionStage(ElectionStage.Finalized);

        var result = await _service.GetBallotsByElectionAsync(ElectionGuid, pageSize: 50);

        Assert.Single(result.Items);
    }

    [Fact]
    public async Task GetBallotsByElectionAsync_ReturnsVoteCountWithoutVoteRows()
    {
        Context.Votes.Add(new Vote
        {
            BallotGuid = BallotGuid,
            PositionOnBallot = 1,
            VoteStatus = VoteStatus.Ok,
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var result = await _service.GetBallotsByElectionAsync(ElectionGuid);

        var item = Assert.Single(result.Items);
        Assert.Equal(1, item.VoteCount);
        Assert.Empty(item.Votes);
        Assert.Equal("Test Location", item.LocationName);
        Assert.Equal("A1", item.BallotCode);
    }

    private void SetElectionStage(ElectionStage stage)
    {
        Context.Elections.Single().ElectionStage = stage;
        Context.SaveChanges();
    }
}