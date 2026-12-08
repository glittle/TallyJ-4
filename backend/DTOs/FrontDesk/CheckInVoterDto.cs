using System.ComponentModel.DataAnnotations;

namespace Backend.DTOs.FrontDesk;

/// <summary>
/// Data transfer object for checking in a voter at the front desk.
/// </summary>
public class CheckInVoterDto
{
    /// <summary>
    /// The unique identifier of the person being checked in.
    /// </summary>
    [Required]
    public Guid PersonGuid { get; set; }

    /// <summary>
    /// The voting method (e.g., 'P' for paper, 'O' for online).
    /// </summary>
    [Required]
    [StringLength(1)]
    public string VotingMethod { get; set; } = null!;

    /// <summary>
    /// The name of the primary teller checking in the voter.
    /// </summary>
    [StringLength(25)]
    public string? Teller1 { get; set; }

    /// <summary>
    /// The name of the second teller, if any.
    /// </summary>
    [StringLength(25)]
    public string? Teller2 { get; set; }

    /// <summary>
    /// The Front Desk's selected paper location (type code null or Manual).
    /// Online and Imported are not check-in locations. Omitted when the
    /// election has one paper location: check-in uses that location. Ignored
    /// when it is not a paper location of this election.
    /// </summary>
    public Guid? VotingLocationGuid { get; set; }
}