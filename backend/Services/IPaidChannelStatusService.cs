namespace Backend.Services;

/// <summary>
/// Read-only paid-channel state shown to the election owner.
/// </summary>
public interface IPaidChannelStatusService
{
    /// <summary>
    /// Fills the paid-channel fields on an election the owner is editing.
    /// <paramref name="bypassCache"/> skips a stored snapshot and replaces it.
    /// </summary>
    Task ApplyAsync(
        Guid electionGuid,
        DTOs.Elections.ElectionDto dto,
        bool bypassCache = false,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Why SMS, voice, and WhatsApp are unavailable for one election.
/// </summary>
public static class PaidChannelStatus
{
    /// <summary>
    /// Header on GET election. When it is <c>1</c>, the paid-channel fields are
    /// read again instead of the few-second cache. The owner-restriction banner
    /// sends it after a restriction stops blocking sends.
    /// </summary>
    public const string RefreshHeaderName = "X-TallyJ-Refresh-Paid-Channels";

    /// <summary>
    /// An owner or admin is not approved for paid sends, or the election has none.
    /// Email codes are still allowed. A restricted account uses <see cref="OwnerRestricted"/> instead.
    /// </summary>
    public const string NotApproved = "not-approved";

    /// <summary>
    /// An owner or admin is restricted, waiting for review, or rejected.
    /// Voter codes and online voting are blocked. A test email to the owner's own address is still allowed.
    /// </summary>
    public const string OwnerRestricted = "owner-restricted";

    /// <summary>
    /// The election allowance is used up.
    /// </summary>
    public const string ElectionCap = "election-cap";

    /// <summary>
    /// Every owner and admin is at today's cap.
    /// </summary>
    public const string OwnerDailyCap = "owner-daily-cap";

    /// <summary>
    /// A super admin froze this election or an owner or admin on it.
    /// </summary>
    public const string Frozen = "frozen";

    /// <summary>
    /// Online voting and every login code are stopped.
    /// </summary>
    public const string Flagged = "flagged";
}
