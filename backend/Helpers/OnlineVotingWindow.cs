using Backend.Entities;
using Microsoft.EntityFrameworkCore;

namespace Backend.Helpers;

/// <summary>
/// The only online-voting window check, and the only "online voting is on"
/// check. Online voting must be on, the open time must be set and already
/// reached, and the close time must be unset or still ahead. The exact close
/// instant is closed. An unset open time is not open. Sign-in, login-code
/// request and verify, kiosk codes, ballot submit, the available-elections
/// list, the monitor, the dashboard live stats, and the election list all
/// use this.
/// </summary>
public static class OnlineVotingWindow
{
    public static bool IsCurrentlyOpen(
        bool useOnlineVoting,
        DateTimeOffset? onlineWhenOpen,
        DateTimeOffset? onlineWhenClose,
        DateTimeOffset? now = null)
    {
        if (!useOnlineVoting || onlineWhenOpen == null)
        {
            return false;
        }

        var at = now ?? DateTimeOffset.UtcNow;
        if (onlineWhenOpen > at)
        {
            return false;
        }

        if (onlineWhenClose != null && onlineWhenClose <= at)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// True when this change turns online voting on, opens a window that was
    /// closed, or keeps it open and moves the close later or the open earlier.
    /// A close, and a save that leaves the window as it is, are false.
    /// Null on an update means "not in this request" when the matching
    /// provided flag is false, and "clear that time" when the flag is true.
    /// </summary>
    public static bool OpensOrExtends(
        bool currentlyEnabled,
        DateTimeOffset? currentOpen,
        DateTimeOffset? currentClose,
        bool requestedEnabled,
        DateTimeOffset? requestedOpen,
        DateTimeOffset? requestedClose,
        bool openProvided,
        bool closeProvided)
    {
        if (requestedEnabled && !currentlyEnabled)
        {
            return true;
        }

        if (!openProvided && !closeProvided)
        {
            return false;
        }

        var open = openProvided ? requestedOpen : currentOpen;
        var close = closeProvided ? requestedClose : currentClose;
        if (!IsCurrentlyOpen(requestedEnabled, open, close))
        {
            return false;
        }

        if (!IsCurrentlyOpen(currentlyEnabled, currentOpen, currentClose))
        {
            return true;
        }

        var closeLater = closeProvided && (
            (requestedClose == null && currentClose != null)
            || (requestedClose != null && (currentClose == null || requestedClose > currentClose)));
        var openEarlier = openProvided
            && requestedOpen != null
            && currentOpen != null
            && requestedOpen < currentOpen;
        return closeLater || openEarlier;
    }

    /// <summary>
    /// Election ids from <paramref name="elections"/> that
    /// <see cref="IsCurrentlyOpen"/> accepts at <paramref name="now"/>.
    /// The predicate is applied after the rows are loaded so every caller
    /// uses that method and not a second copy of the clock.
    /// </summary>
    public static async Task<List<Guid>> SelectOpenElectionIdsAsync(
        IQueryable<Election> elections,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var rows = await elections
            .Select(election => new
            {
                election.ElectionGuid,
                election.UseOnlineVoting,
                election.OnlineWhenOpen,
                election.OnlineWhenClose
            })
            .ToListAsync(cancellationToken);

        return rows
            .Where(row => IsCurrentlyOpen(
                row.UseOnlineVoting,
                row.OnlineWhenOpen,
                row.OnlineWhenClose,
                now))
            .Select(row => row.ElectionGuid)
            .ToList();
    }
}
