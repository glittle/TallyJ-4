using Microsoft.Extensions.Logging;
using Moq;
using Backend.DTOs.Setup;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Services;

namespace Backend.Tests.UnitTests;

public class SetupServiceTests : ServiceTestBase
{
    private readonly SetupService _service;

    public SetupServiceTests()
    {
        _service = new SetupService(Context, new Mock<ILogger<SetupService>>().Object);
    }

    [Fact]
    public async Task CreateElectionStep1_LeavesNumberTypeAndModeBlank_AndStep2Incomplete()
    {
        var created = await _service.CreateElectionStep1Async(new ElectionStep1Dto
        {
            Name = "Unit convention",
            DateOfElection = new DateTimeOffset(2026, 4, 21, 0, 0, 0, TimeSpan.Zero)
        });

        Assert.Null(created.NumberToElect);
        Assert.Null(created.ElectionType);
        Assert.Null(created.ElectionMode);

        var stored = Context.Elections.Single(e => e.ElectionGuid == created.ElectionGuid);
        Assert.NotNull(stored);
        Assert.Null(stored!.NumberToElect);
        Assert.Null(stored.ElectionType);
        Assert.Null(stored.ElectionMode);

        var status = await _service.GetSetupStatusAsync(created.ElectionGuid);
        Assert.NotNull(status);
        Assert.True(status!.Step1Complete);
        Assert.False(status.Step2Complete);
        Assert.Equal(50, status.ProgressPercent);
    }

    [Fact]
    public async Task ConfigureElectionStep2_StoresTheOwnersChoices_AndMarksStep2Complete()
    {
        var created = await _service.CreateElectionStep1Async(new ElectionStep1Dto
        {
            Name = "Assembly"
        });

        var updated = await _service.ConfigureElectionStep2Async(created.ElectionGuid, new ElectionStep2Dto
        {
            ElectionGuid = created.ElectionGuid,
            NumberToElect = 9,
            ElectionType = ElectionTypeCode.LSA,
            ElectionMode = ElectionModeCode.N
        });

        Assert.NotNull(updated);
        Assert.Equal(9, updated!.NumberToElect);
        Assert.Equal(ElectionTypeCode.LSA, updated.ElectionType);
        Assert.Equal(ElectionModeCode.N, updated.ElectionMode);

        var status = await _service.GetSetupStatusAsync(created.ElectionGuid);
        Assert.NotNull(status);
        Assert.True(status!.Step2Complete);
        Assert.Equal(100, status.ProgressPercent);
    }

    [Fact]
    public async Task GetSetupStatus_UnknownTypeOrMode_IsNotComplete()
    {
        var election = new Election
        {
            ElectionGuid = Guid.NewGuid(),
            Name = "Named",
            NumberToElect = 1,
            ElectionType = "nope",
            ElectionMode = "N",
            ElectionStage = ElectionStage.SettingUp,
            RowVersion = new byte[8]
        };
        Context.Elections.Add(election);
        await Context.SaveChangesAsync();

        var status = await _service.GetSetupStatusAsync(election.ElectionGuid);

        Assert.NotNull(status);
        Assert.False(status!.Step2Complete);
    }
}
