using Backend.Configuration;
using Backend.Entities;

namespace Backend.Helpers;

/// <summary>
/// Package import keeps online ballots that are already in the file.
/// The setup switch is turned off when this host cannot offer new online voting.
/// </summary>
public static class OnlineVotingImport
{
    public const string HostDoesNotOfferNote =
        "Online voting was turned off on import because this server does not offer online voting.";

    /// <summary>
    /// Sets <see cref="Election.UseOnlineVoting"/> false when the host does not
    /// offer it. Returns true when the package had it on, so the import log
    /// records that, even if an owner restriction already cleared the switch.
    /// </summary>
    public static bool TurnOffWhenHostDoesNotOffer(
        Election election,
        IOnlineVotingHost? host,
        bool packageHadOnlineVoting)
    {
        if (host is not { Supported: false })
        {
            return false;
        }

        election.UseOnlineVoting = false;
        return packageHadOnlineVoting;
    }
}
