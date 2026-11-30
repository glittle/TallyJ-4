using Backend.Context;
using Backend.Entities;
using Backend.Enumerations;
using Backend.DTOs.Elections;
using Backend.DTOs.Setup;
using Backend.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

/// <summary>
/// Service for managing election setup operations including multi-step election configuration.
/// Provides functionality to create and configure elections through a step-by-step process.
/// </summary>
public class SetupService : ISetupService
{
    private readonly MainDbContext _context;
    private readonly ILogger<SetupService> _logger;

    /// <summary>
    /// Initializes a new instance of the SetupService.
    /// </summary>
    public SetupService(MainDbContext context, ILogger<SetupService> logger)
    {
        _context = context;
        _logger = logger;
    }

    /// <summary>
    /// Creates an election in SettingUp with the name and date only.
    /// Number to elect, type, and mode stay unset so step 2 is not complete
    /// until the owner chooses them. No owner row is written.
    /// </summary>
    /// <param name="step1Dto">The data transfer object containing basic election information.</param>
    /// <returns>An ElectionDto representing the newly created election.</returns>
    public async Task<ElectionDto> CreateElectionStep1Async(ElectionStep1Dto step1Dto)
    {
        var election = new Election
        {
            ElectionGuid = Guid.NewGuid(),
            Name = step1Dto.Name,
            DateOfElection = step1Dto.DateOfElection,
            ElectionStage = ElectionStage.SettingUp,
            RowVersion = new byte[8]
        };

        _context.Elections.Add(election);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Created election (Step 1) {ElectionGuid} - {Name}", election.ElectionGuid, election.Name);

        return election.CopyMatchingPropertiesToNew<ElectionDto>();
    }

    /// <summary>
    /// Configures election parameters (Step 2 of setup process).
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to configure.</param>
    /// <param name="step2Dto">The data transfer object containing election configuration parameters.</param>
    /// <returns>An ElectionDto representing the configured election, or null if the election was not found.</returns>
    public async Task<ElectionDto?> ConfigureElectionStep2Async(Guid electionGuid, ElectionStep2Dto step2Dto)
    {
        var election = await _context.Elections
            .FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return null;
        }

        election.NumberToElect = step2Dto.NumberToElect;
        election.ElectionType = ElectionTypeEnum.ToCodeString(step2Dto.ElectionType);
        election.ElectionMode = ElectionModeEnum.ToCodeString(step2Dto.ElectionMode);

        await _context.SaveChangesAsync();

        _logger.LogInformation("Configured election (Step 2) {ElectionGuid}", electionGuid);

        return election.CopyMatchingPropertiesToNew<ElectionDto>();
    }

    /// <summary>
    /// Retrieves the current setup status and progress for an election.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>An ElectionSetupStatusDto containing setup progress information, or null if the election was not found.</returns>
    public async Task<ElectionSetupStatusDto?> GetSetupStatusAsync(Guid electionGuid)
    {
        var election = await _context.Elections
            .FirstOrDefaultAsync(e => e.ElectionGuid == electionGuid);

        if (election == null)
        {
            return null;
        }

        var step1Complete = !string.IsNullOrWhiteSpace(election.Name);
        // Blank step-1 rows have no number, type, or mode. A stored string that
        // is not a known code is not a choice the owner made.
        var step2Complete = election.NumberToElect is > 0 &&
                           ElectionTypeEnum.ParseCode(election.ElectionType) != null &&
                           ElectionModeEnum.ParseCode(election.ElectionMode) != null;

        var progressPercent = 0;
        if (step1Complete) progressPercent += 50;
        if (step2Complete) progressPercent += 50;

        return new ElectionSetupStatusDto
        {
            ElectionGuid = election.ElectionGuid,
            Name = election.Name,
            ElectionStage = election.ElectionStage,
            Step1Complete = step1Complete,
            Step2Complete = step2Complete,
            ProgressPercent = progressPercent
        };
    }
}



