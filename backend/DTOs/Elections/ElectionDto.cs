using Backend.Enumerations;

namespace Backend.DTOs.Elections;

/// <summary>
/// Data transfer object representing an election with its configuration and statistics.
/// </summary>
public class ElectionDto
{
    /// <summary>
    /// The unique identifier for the election.
    /// </summary>
    public Guid ElectionGuid { get; set; }

    /// <summary>
    /// The name of the election.
    /// </summary>
    public string Name { get; set; } = null!;

    /// <summary>
    /// The date when the election will be held.
    /// </summary>
    public DateTimeOffset? DateOfElection { get; set; }

    /// <summary>
    /// The type of election (LSA, LSA1, LSA2, NSA, Con, Reg, Oth).
    /// </summary>
    public ElectionTypeCode? ElectionType { get; set; }

    /// <summary>
    /// The number of positions to be elected.
    /// </summary>
    public int? NumberToElect { get; set; }

    /// <summary>
    /// The current stage of the election.
    /// </summary>
    public ElectionStage ElectionStage { get; set; }

    /// <summary>
    /// The name of the election convenor.
    /// </summary>
    public string? Convenor { get; set; }

    /// <summary>
    /// The mode of the election (N=Normal, T=Tie-Break, B=By-election).
    /// </summary>
    public ElectionModeCode? ElectionMode { get; set; }

    /// <summary>
    /// The number of extra positions beyond the required number.
    /// </summary>
    public int? NumberExtra { get; set; }

    /// <summary>
    /// Whether to show the full election report.
    /// </summary>
    public bool? ShowFullReport { get; set; }

    /// <summary>
    /// Whether this election is listed for guest-teller discovery (legacy flag;
    /// prefer <see cref="IsTellerAccessOpen"/>).
    /// </summary>
    public bool? ListForPublic { get; set; }

    /// <summary>
    /// Whether to mark this election as a test election.
    /// </summary>
    public bool? ShowAsTest { get; set; }

    /// <summary>
    /// Whether this election uses online voting (setup flag; dates control the open window).
    /// </summary>
    public bool UseOnlineVoting { get; set; }

    /// <summary>
    /// The date and time when online voting opens.
    /// </summary>
    public DateTimeOffset? OnlineWhenOpen { get; set; }

    /// <summary>
    /// The date and time when online voting closes.
    /// </summary>
    public DateTimeOffset? OnlineWhenClose { get; set; }

    /// <summary>
    /// The passcode required for teller access.
    /// </summary>
    public string? ElectionPasscode { get; set; }

    /// <summary>
    /// Linked election GUID for tie-breaks.
    /// </summary>
    public Guid? LinkedElectionGuid { get; set; }

    /// <summary>
    /// Type of linked election (e.g., "TB" for tie-break).
    /// </summary>
    public string? LinkedElectionKind { get; set; }

    /// <summary>
    /// Whether to use the call-in button feature.
    /// </summary>
    public bool? UseCallInButton { get; set; }

    /// <summary>
    /// Whether to hide pre-ballot pages.
    /// </summary>
    public bool? HidePreBallotPages { get; set; }

    /// <summary>
    /// Whether to mask the voting method in displays.
    /// </summary>
    public bool? MaskVotingMethod { get; set; }

    /// <summary>
    /// When true, guest tellers may add a person for a “Name not in the List” vote.
    /// Full tellers can always add people. Default false (v3 GA).
    /// </summary>
    public bool GuestTellersCanAddPeople { get; set; }

    /// <summary>
    /// Whether the online close time is an estimate.
    /// </summary>
    public bool? OnlineCloseIsEstimate { get; set; }

    /// <summary>
    /// Name selection process for online voters: A = List, B = Random, C = Both.
    /// </summary>
    public string? OnlineSelectionProcess { get; set; }

    /// <summary>
    /// Email from address for voter communications.
    /// </summary>
    public string? EmailFromAddress { get; set; }

    /// <summary>
    /// Email from name for voter communications.
    /// </summary>
    public string? EmailFromName { get; set; }

    /// <summary>
    /// Email template text for voter invitations.
    /// </summary>
    public string? EmailText { get; set; }

    /// <summary>
    /// Email subject line for voter communications.
    /// </summary>
    public string? EmailSubject { get; set; }

    /// <summary>
    /// SMS template text for voter invitations.
    /// </summary>
    public string? SmsText { get; set; }

    /// <summary>
    /// Custom voting methods (comma-separated).
    /// </summary>
    public string? CustomMethods { get; set; }

    /// <summary>
    /// Voting methods available (encoded string).
    /// </summary>
    public string? VotingMethods { get; set; }

    /// <summary>
    /// Additional flags and settings (JSON).
    /// </summary>
    public string? Flags { get; set; }

    /// <summary>
    /// Whether the election is currently open for GuestTellers to join.
    /// </summary>
    public bool IsTellerAccessOpen { get; set; }

    /// <summary>
    /// The date and time when teller access was opened.
    /// </summary>
    public DateTimeOffset? TellerAccessOpenedAt { get; set; }

    /// <summary>
    /// When set and still in the future, shared-passcode guest teller login is locked.
    /// Owners and admins sign in with their accounts and are not locked by this time.
    /// </summary>
    public DateTimeOffset? TellerLoginLockedUntil { get; set; }

    /// <summary>
    /// Why SMS, voice, and WhatsApp codes cannot be sent for this election.
    /// Null when those channels can send. Email codes are not described here.
    /// </summary>
    public string? PaidChannelBlockReason { get; set; }

    /// <summary>
    /// Paid sends already counted against <see cref="PaidSendAllowance"/>.
    /// </summary>
    public int PaidSendsUsed { get; set; }

    /// <summary>
    /// Paid sends this election may make before a super admin raises the allowance.
    /// </summary>
    public int PaidSendAllowance { get; set; }

    /// <summary>
    /// When true, online voting is unavailable until a site administrator clears
    /// it. The election is flagged, an owner or the election is frozen, or no
    /// owner is approved and one explicitly restricts the account. Teller and
    /// in-person entry are unchanged. A send cap does not set this.
    /// </summary>
    public bool OnlineVotingSuspended { get; set; }

    /// <summary>
    /// Comma-separated ISO regions whose phone numbers are expected. Empty uses the configured default.
    /// </summary>
    public string? ExpectedPhoneRegions { get; set; }

}



