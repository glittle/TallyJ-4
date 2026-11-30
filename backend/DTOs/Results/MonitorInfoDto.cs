namespace Backend.DTOs.Results;

/// <summary>
/// Data transfer object containing real-time monitoring information for an election.
/// </summary>
public class MonitorInfoDto
{
    /// <summary>
    /// The unique identifier of the election being monitored.
    /// </summary>
    public Guid ElectionGuid { get; set; }

    /// <summary>
    /// List of computers participating in the election with their status information.
    /// </summary>
    public List<ComputerInfoDto> Computers { get; set; } = new();

    /// <summary>
    /// List of voting locations with their current statistics.
    /// </summary>
    public List<LocationInfoDto> Locations { get; set; } = new();

    /// <summary>
    /// Information about online voting status and statistics.
    /// </summary>
    public OnlineVotingInfoDto OnlineVotingInfo { get; set; } = new();

    /// <summary>
    /// People counted by voting method. Online includes Processed
    /// <c>OnlineVotingInfo</c> rows that have no Front Desk method other
    /// than Online. Counts only — no person identity.
    /// </summary>
    public VotingMethodBreakdownDto BallotsByMethod { get; set; } = new();

    /// <summary>
    /// Total number of ballots cast across all locations and online voting.
    /// </summary>
    public int TotalBallots { get; set; }

    /// <summary>
    /// Total number of votes recorded across all ballots.
    /// </summary>
    public int TotalVotes { get; set; }

    /// <summary>
    /// Timestamp of the last update to this monitoring information.
    /// </summary>
    public DateTimeOffset LastUpdated { get; set; }
}

/// <summary>
/// Data transfer object containing information about a computer participating in the election.
/// </summary>
public class ComputerInfoDto
{
    /// <summary>
    /// Unique code identifying the computer.
    /// </summary>
    public string ComputerCode { get; set; } = string.Empty;

    /// <summary>
    /// Name of the location where this computer is deployed.
    /// </summary>
    public string LocationName { get; set; } = string.Empty;

    /// <summary>
    /// Number of ballots processed by this computer.
    /// </summary>
    public int BallotCount { get; set; }

    /// <summary>
    /// Timestamp of the last contact from this computer.
    /// </summary>
    public DateTimeOffset LastContact { get; set; }

    /// <summary>
    /// Current status of the computer ("Active", "Inactive", "Offline").
    /// </summary>
    public string Status { get; set; } = string.Empty;
}

/// <summary>
/// Data transfer object containing information about a voting location.
/// </summary>
public class LocationInfoDto
{
    /// <summary>
    /// Unique identifier of the voting location.
    /// </summary>
    public Guid LocationGuid { get; set; }

    /// <summary>
    /// Name of the voting location.
    /// </summary>
    public string LocationName { get; set; } = string.Empty;

    /// <summary>
    /// Number of ballots cast at this location.
    /// </summary>
    public int BallotCount { get; set; }

    /// <summary>
    /// Total number of votes recorded at this location.
    /// </summary>
    public int VoteCount { get; set; }

    /// <summary>
    /// Number of registered voters at this location.
    /// </summary>
    public int VoterCount { get; set; }

    /// <summary>
    /// Current status of the location.
    /// </summary>
    public string Status { get; set; } = string.Empty;
}

/// <summary>
/// Data transfer object containing information about online voting status and statistics.
/// </summary>
public class OnlineVotingInfoDto
{
    /// <summary>
    /// Live non-draft online rows. The person has not recorded a Front Desk
    /// method other than Online. Includes statuses other than Submitted,
    /// Processing, and Processed. Draft autosaves are not included.
    /// </summary>
    public int TotalOnlineBallots { get; set; }

    /// <summary>
    /// Processed rows on the same live set as <see cref="TotalOnlineBallots"/>.
    /// A Processed row whose person later voted another way is not included.
    /// </summary>
    public int ProcessedOnlineBallots { get; set; }

    /// <summary>
    /// Number of online ballots that are still pending processing
    /// (<c>Submitted</c> + <c>Processing</c>) and have no Front Desk method
    /// other than Online. Same set Accept-all will take.
    /// </summary>
    public int PendingOnlineBallots { get; set; }

    /// <summary>
    /// <c>Submitted</c> or <c>Processing</c> rows whose person already has a
    /// Front Desk method other than Online (in person, mailed, dropped off,
    /// kiosk, …). Count only; Accept-all will not create a second ballot.
    /// </summary>
    public int PendingOnlineVotedAnotherWay { get; set; }

    /// <summary>
    /// <c>Submitted</c> rows — voter can still change. Count only; no person identity.
    /// </summary>
    public int SubmittedOnlineBallots { get; set; }

    /// <summary>
    /// <c>Processing</c> rows — claimed by Accept-all; submit is already blocked.
    /// Count only; no person identity.
    /// </summary>
    public int ProcessingOnlineBallots { get; set; }

    /// <summary>
    /// Whether online voting is on right now
    /// (<see cref="Backend.Helpers.OnlineVotingWindow.IsCurrentlyOpen"/>).
    /// A stored open time, or the setup flag alone, is not this value.
    /// </summary>
    public bool OnlineVotingEnabled { get; set; }

    /// <summary>
    /// Start date and time for online voting period.
    /// </summary>
    public DateTimeOffset? OnlineVotingStart { get; set; }

    /// <summary>
    /// End date and time for online voting period.
    /// </summary>
    public DateTimeOffset? OnlineVotingEnd { get; set; }

    /// <summary>
    /// Anonymous count of AllVotersHub sessions currently on this election's
    /// online ballot page. Connection ids only — no person name, email, phone,
    /// kiosk, voter id, or row id. One person with two tabs counts as two.
    /// Not a "building a ballot" count: composing is not stored until submit.
    /// </summary>
    public int ConnectedOnlineVoterSessions { get; set; }

    /// <summary>
    /// Successful Accept-all runs for this election, newest first. Each row is
    /// who / when / pending and accepted counts before and after that run.
    /// </summary>
    public List<AcceptAllOnlineBallotsRunDto> AcceptAllRuns { get; set; } = new();
}

/// <summary>
/// Counts of people by voting method. Online is voter-initiated
/// (Processed or <c>VotingMethod</c> O). Kiosk is Front Desk <c>K</c>.
/// </summary>
public class VotingMethodBreakdownDto
{
    public int InPerson { get; set; }
    public int Mailed { get; set; }
    public int DroppedOff { get; set; }
    public int Kiosk { get; set; }
    public int Online { get; set; }
}


