using Backend.Context;
using Backend.Entities;
using Microsoft.EntityFrameworkCore;

namespace Backend.Helpers;

/// <summary>
/// Shared lookups for whether an election's owners leave it restricted.
/// An election stays unrestricted when any owner or co-admin is approved.
/// It is restricted only when none of them is approved and at least one is
/// explicitly restricted, waiting for review, or rejected.
/// </summary>
public static class OwnerRestrictionQueries
{
    /// <summary>
    /// One owner or admin on an election, including a join with no control row.
    /// </summary>
    public readonly record struct OwnerTrust(
        Guid UserId,
        string? Status,
        bool PaidSendsApproved,
        bool SendsFrozen)
    {
        /// <summary>
        /// This account is trusted. A restricted co-admin does not cancel it.
        /// </summary>
        public bool IsApproved => OwnerRestrictionStatus.IsApproved(Status, PaidSendsApproved);

        /// <summary>
        /// This account is in the review system and is not trusted.
        /// </summary>
        public bool ExplicitlyRestricts => OwnerRestrictionStatus.BlocksSends(Status);
    }

    /// <summary>
    /// True when voter codes, voter messages, and online voting stay closed.
    /// No owner links, or links with no restriction row, do not restrict the election.
    /// </summary>
    public static bool ElectionIsOwnerRestricted(IReadOnlyList<OwnerTrust> owners)
    {
        if (owners.Count == 0 || owners.Any(owner => owner.IsApproved))
        {
            return false;
        }

        return owners.Any(owner => owner.ExplicitlyRestricts);
    }

    /// <summary>
    /// True when online voting must stay closed: the voter list is flagged,
    /// the election or an owner is frozen, or no owner is approved and one
    /// explicitly restricts the account. Caps are not this block.
    /// </summary>
    public static async Task<bool> ElectionBlocksOnlineVotingAsync(
        MainDbContext context,
        Guid electionGuid,
        CancellationToken cancellationToken = default)
    {
        var blocked = await OnlineVotingBlockedElectionIdsAsync(
            context,
            new[] { electionGuid },
            cancellationToken);
        return blocked.Count > 0;
    }

    /// <summary>
    /// Phrase for a new online-voting attempt that a restriction blocks, or null when it is not blocked.
    /// A flag or freeze uses the suspended phrase. An owner restriction uses its own phrase. A send cap does not.
    /// </summary>
    public static async Task<string?> OnlineVotingBlockKeyAsync(
        MainDbContext context,
        Guid electionGuid,
        CancellationToken cancellationToken = default)
    {
        var control = await context.ElectionSendControls
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ElectionGuid == electionGuid, cancellationToken);
        if (control?.Flagged == true || control?.SendsFrozen == true)
        {
            return OnlineVotingSuspendedException.MessageKey;
        }

        var owners = await LoadOwnersAsync(context, electionGuid, cancellationToken);
        if (owners.Exists(owner => owner.SendsFrozen))
        {
            return OnlineVotingSuspendedException.MessageKey;
        }

        if (ElectionIsOwnerRestricted(owners))
        {
            return OwnerRestrictedException.MessageKey;
        }

        return null;
    }

    /// <summary>
    /// Elections in <paramref name="electionIds"/> where new online voting stays
    /// closed. Reuses the flagged, freeze, and owner-restriction rows. It does
    /// not add a flag. Teller views of ballots already cast are not this check.
    /// </summary>
    public static async Task<List<Guid>> OnlineVotingBlockedElectionIdsAsync(
        MainDbContext context,
        IReadOnlyCollection<Guid> electionIds,
        CancellationToken cancellationToken = default)
    {
        if (electionIds.Count == 0)
        {
            return new List<Guid>();
        }

        var blocked = await context.ElectionSendControls
            .AsNoTracking()
            .Where(row =>
                electionIds.Contains(row.ElectionGuid)
                && (row.Flagged || row.SendsFrozen))
            .Select(row => row.ElectionGuid)
            .ToListAsync(cancellationToken);
        var blockedIds = blocked.ToHashSet();

        var links = await context.JoinElectionUsers
            .AsNoTracking()
            .Where(link =>
                electionIds.Contains(link.ElectionGuid)
                && (link.Role == "Owner" || link.Role == "Admin"))
            .Select(link => new { link.ElectionGuid, link.UserId })
            .ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return blockedIds.ToList();
        }

        var userIds = links.Select(link => link.UserId).Distinct().ToList();
        var controls = await context.OwnerSendControls
            .AsNoTracking()
            .Where(row => userIds.Contains(row.UserId))
            .Select(row => new OwnerTrust(
                row.UserId,
                row.RestrictionStatus,
                row.PaidSendsApproved,
                row.SendsFrozen))
            .ToListAsync(cancellationToken);
        var byUser = controls.ToDictionary(row => row.UserId);

        foreach (var group in links.GroupBy(link => link.ElectionGuid))
        {
            if (blockedIds.Contains(group.Key))
            {
                continue;
            }

            var trusts = group
                .Select(link => byUser.TryGetValue(link.UserId, out var row)
                    ? row
                    : new OwnerTrust(link.UserId, null, false, false))
                .ToList();
            if (trusts.Any(owner => owner.SendsFrozen) || ElectionIsOwnerRestricted(trusts))
            {
                blockedIds.Add(group.Key);
            }
        }

        return blockedIds.ToList();
    }

    /// <summary>
    /// Loads every owner and admin. A join with no control row is not approved and is not an explicit restriction.
    /// </summary>
    public static async Task<List<OwnerTrust>> LoadOwnersAsync(
        MainDbContext context,
        Guid electionGuid,
        CancellationToken cancellationToken = default)
    {
        var ownerIds = await context.JoinElectionUsers
            .AsNoTracking()
            .Where(link =>
                link.ElectionGuid == electionGuid
                && (link.Role == "Owner" || link.Role == "Admin"))
            .Select(link => link.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (ownerIds.Count == 0)
        {
            return new List<OwnerTrust>();
        }

        var rows = await context.OwnerSendControls
            .AsNoTracking()
            .Where(row => ownerIds.Contains(row.UserId))
            .Select(row => new OwnerTrust(
                row.UserId,
                row.RestrictionStatus,
                row.PaidSendsApproved,
                row.SendsFrozen))
            .ToListAsync(cancellationToken);
        var byId = rows.ToDictionary(row => row.UserId);
        return ownerIds
            .Select(id => byId.TryGetValue(id, out var row)
                ? row
                : new OwnerTrust(id, null, false, false))
            .ToList();
    }

    /// <summary>
    /// Why a message to voters must not go out, or null when it may.
    /// Freeze wins over restriction. A rejected owner does not set this by themselves
    /// on an election that still has another approved owner.
    /// </summary>
    public static async Task<string?> VoterMessageBlockKeyAsync(
        MainDbContext context,
        Guid electionGuid,
        string frozenKey,
        string restrictedKey,
        CancellationToken cancellationToken = default)
    {
        var control = await context.ElectionSendControls
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ElectionGuid == electionGuid, cancellationToken);
        var owners = await LoadOwnersAsync(context, electionGuid, cancellationToken);
        if (control?.SendsFrozen == true || owners.Any(owner => owner.SendsFrozen))
        {
            return frozenKey;
        }

        if (ElectionIsOwnerRestricted(owners))
        {
            return restrictedKey;
        }

        return null;
    }

    /// <summary>
    /// Elections in <paramref name="electionIds"/> that voters must not see because
    /// no owner or co-admin is approved and at least one is rejected.
    /// An approved owner keeps the election visible. A rejected co-admin alone does not hide it.
    /// </summary>
    public static async Task<List<Guid>> RejectedOwnerElectionIdsAsync(
        MainDbContext context,
        IReadOnlyCollection<Guid> electionIds,
        CancellationToken cancellationToken = default)
    {
        if (electionIds.Count == 0)
        {
            return new List<Guid>();
        }

        var links = await context.JoinElectionUsers
            .AsNoTracking()
            .Where(link =>
                electionIds.Contains(link.ElectionGuid)
                && (link.Role == "Owner" || link.Role == "Admin"))
            .Select(link => new { link.ElectionGuid, link.UserId })
            .ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return new List<Guid>();
        }

        var userIds = links.Select(link => link.UserId).Distinct().ToList();
        var controls = await context.OwnerSendControls
            .AsNoTracking()
            .Where(row => userIds.Contains(row.UserId))
            .Select(row => new OwnerTrust(
                row.UserId,
                row.RestrictionStatus,
                row.PaidSendsApproved,
                row.SendsFrozen))
            .ToListAsync(cancellationToken);
        var byUser = controls.ToDictionary(row => row.UserId);

        var hidden = new List<Guid>();
        foreach (var election in links.GroupBy(link => link.ElectionGuid))
        {
            var owners = election
                .Select(link => link.UserId)
                .Distinct()
                .Select(id => byUser.TryGetValue(id, out var row)
                    ? row
                    : new OwnerTrust(id, null, false, false))
                .ToList();
            var anyRejected = owners.Any(owner =>
                string.Equals(owner.Status, OwnerRestrictionStatus.Rejected, StringComparison.Ordinal));
            if (anyRejected && !owners.Any(owner => owner.IsApproved))
            {
                hidden.Add(election.Key);
            }
        }

        return hidden;
    }
}
