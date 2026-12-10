namespace Backend.Helpers;

/// <summary>
/// This host has no voter login method, so online voting cannot be turned on.
/// </summary>
public class OnlineVotingUnavailableException : InvalidOperationException
{
    /// <summary>
    /// Phrase key shown to the teller.
    /// </summary>
    public const string MessageKey = "elections.onlineVotingUnavailable";

    /// <summary>
    /// Creates the exception with the phrase key as its message.
    /// </summary>
    public OnlineVotingUnavailableException()
        : base(MessageKey)
    {
    }
}

/// <summary>
/// This election does not use online voting.
/// </summary>
public class OnlineVotingDisabledException : InvalidOperationException
{
    /// <summary>
    /// Phrase key shown to the teller.
    /// </summary>
    public const string MessageKey = "elections.onlineVotingDisabled";

    /// <summary>
    /// Creates the exception with the phrase key as its message.
    /// </summary>
    public OnlineVotingDisabledException()
        : base(MessageKey)
    {
    }
}
