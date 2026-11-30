using System.ComponentModel.DataAnnotations;
using Backend.Enumerations;

namespace Backend.DTOs.Elections;

/// <summary>
/// Data transfer object representing a summary of election information.
/// </summary>
public class ElectionSummaryDto
{
    /// <summary>
    /// The unique identifier for the election.
    /// </summary>
    [Required]
    public Guid ElectionGuid { get; set; }

    /// <summary>
    /// The name of the election.
    /// </summary>
    [Required]
    public string Name { get; set; } = null!;

    /// <summary>
    /// The type of the election.
    /// </summary>
    public ElectionTypeCode? ElectionType { get; set; }

    /// <summary>
    /// The date when the election will be held.
    /// </summary>
    public DateTimeOffset? DateOfElection { get; set; }

    /// <summary>
    /// The current stage of the election.
    /// </summary>
    public ElectionStage ElectionStage { get; set; }

    /// <summary>
    /// The total number of registered voters.
    /// </summary>
    public int VoterCount { get; set; }

    /// <summary>
    /// The total number of ballots cast.
    /// </summary>
    public int BallotCount { get; set; }

    /// <summary>
    /// The mode of the election (N=Normal, T=Tie-Break, B=By-election).
    /// </summary>
    public ElectionModeCode? ElectionMode { get; set; }

    /// <summary>
    /// Whether the election is currently open for GuestTellers to join.
    /// </summary>
    public bool IsTellerAccessOpen { get; set; }

    /// <summary>
    /// Whether online voting is on right now. This is
    /// <see cref="Backend.Helpers.OnlineVotingWindow.IsCurrentlyOpen"/>:
    /// the setup flag is on, the open time is set and has been reached, and
    /// the close time is unset or still ahead. The exact close instant is off.
    /// </summary>
    public bool IsOnlineVotingEnabled { get; set; }

    /// <summary>
    /// Setup switch. Dates on <see cref="OnlineWhenOpen"/> and
    /// <see cref="OnlineWhenClose"/> decide whether voting is on.
    /// </summary>
    public bool UseOnlineVoting { get; set; }

    /// <summary>
    /// When online voting opens. Unset is not open.
    /// </summary>
    public DateTimeOffset? OnlineWhenOpen { get; set; }

    /// <summary>
    /// When online voting closes. Unset stays open after the open time.
    /// The exact close instant is closed.
    /// </summary>
    public DateTimeOffset? OnlineWhenClose { get; set; }

    /// <summary>
    /// Whether this election is marked as a test election.
    /// </summary>
    public bool? ShowAsTest { get; set; }
    /// <summary>
    /// The number of positions to be elected in this election.
    /// </summary>
    public int? ToElect { get; internal set; }
}



