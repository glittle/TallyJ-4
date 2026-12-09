using System.Diagnostics;
using Backend.Configuration;
using Backend.Context;
using Backend.DTOs.Elections;
using Backend.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace Backend.Services;

/// <summary>
/// Explains to the election owner why SMS, voice, and WhatsApp cannot send.
/// The result is cached for a few seconds so a second load of the same
/// election (sidebar, then a ballot drawer) does not repeat the lookups.
/// </summary>
public class PaidChannelStatusService : IPaidChannelStatusService
{
    /// <summary>
    /// How long a loaded status is reused. Send enforcement does not read this
    /// cache. The election screen can be this far behind a cap or a freeze.
    /// </summary>
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(5);

    private readonly MainDbContext _context;
    private readonly ICodeSendClock _clock;
    private readonly AntiAbuseOptions _options;
    private readonly IMemoryCache? _cache;
    private readonly ILogger<PaidChannelStatusService>? _logger;

    /// <summary>
    /// Initializes the status reader.
    /// </summary>
    public PaidChannelStatusService(
        MainDbContext context,
        ICodeSendClock clock,
        IOptions<AntiAbuseOptions> options,
        IMemoryCache? cache = null,
        ILogger<PaidChannelStatusService>? logger = null)
    {
        _context = context;
        _clock = clock;
        _options = options.Value;
        _cache = cache;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task ApplyAsync(
        Guid electionGuid,
        ElectionDto dto,
        bool bypassCache = false,
        CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var key = CacheKey(electionGuid);
        if (!bypassCache
            && _cache != null
            && _cache.TryGetValue(key, out PaidChannelSnapshot? cached)
            && cached != null)
        {
            ApplySnapshot(dto, cached);
            LogLoad(electionGuid, started, cacheHit: true);
            return;
        }

        var snapshot = await LoadAsync(electionGuid, cancellationToken);
        ApplySnapshot(dto, snapshot);
        _cache?.Set(key, snapshot, CacheLifetime);
        LogLoad(electionGuid, started, cacheHit: false);
    }

    private void LogLoad(Guid electionGuid, long started, bool cacheHit)
    {
        _logger?.LogInformation(
            "Paid channel status for election {ElectionGuid} took {ElapsedMs} ms (cache hit {CacheHit})",
            electionGuid,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            cacheHit);
    }

    private string CacheKey(Guid electionGuid) =>
        $"paid-channel:{electionGuid:N}:{_clock.UtcDate:yyyyMMdd}:{_options.ResolvedElectionPaidSendAllowance}:{_options.ResolvedOwnerDailyPaidSendCap}";

    private async Task<PaidChannelSnapshot> LoadAsync(Guid electionGuid, CancellationToken cancellationToken)
    {
        var control = await _context.ElectionSendControls
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ElectionGuid == electionGuid, cancellationToken);

        var allowance = control?.AllowanceOverride ?? _options.ResolvedElectionPaidSendAllowance;
        var paidSendsUsed = control?.PaidSendsUsed ?? 0;
        var onlineVotingSuspended = control?.Flagged == true;

        if (control?.Flagged == true)
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, PaidChannelStatus.Flagged);
        }

        var today = _clock.UtcDate;
        var ownerRows = await (
            from link in _context.JoinElectionUsers.AsNoTracking()
            where link.ElectionGuid == electionGuid
                && (link.Role == "Owner" || link.Role == "Admin")
            join owner in _context.OwnerSendControls.AsNoTracking()
                on link.UserId equals owner.UserId into ownerJoin
            from owner in ownerJoin.DefaultIfEmpty()
            join daily in _context.OwnerDailyPaidSends.AsNoTracking().Where(row => row.UtcDate == today)
                on link.UserId equals daily.UserId into dailyJoin
            from daily in dailyJoin.DefaultIfEmpty()
            select new OwnerPaidRow(
                link.UserId,
                owner != null,
                owner != null && owner.PaidSendsApproved,
                owner != null && owner.SendsFrozen,
                owner == null ? null : owner.RestrictionStatus,
                owner == null ? null : owner.DailyCapOverride,
                daily == null ? null : (int?)daily.SendCount)
        ).ToListAsync(cancellationToken);

        var owners = ownerRows
            .GroupBy(row => row.UserId)
            .Select(group => group.First())
            .ToList();

        var trusts = owners
            .Select(row => row.HasControl
                ? new OwnerRestrictionQueries.OwnerTrust(
                    row.UserId,
                    row.RestrictionStatus,
                    row.PaidSendsApproved,
                    row.SendsFrozen)
                : new OwnerRestrictionQueries.OwnerTrust(row.UserId, null, false, false))
            .ToList();

        if (OwnerRestrictionQueries.ElectionIsOwnerRestricted(trusts))
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, true, PaidChannelStatus.OwnerRestricted);
        }

        if (control?.SendsFrozen == true || owners.Exists(row => row.SendsFrozen))
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, PaidChannelStatus.Frozen);
        }

        var approvedIds = trusts
            .Where(owner => owner.IsApproved && owner.PaidSendsApproved)
            .Select(owner => owner.UserId)
            .ToList();
        if (approvedIds.Count == 0)
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, PaidChannelStatus.NotApproved);
        }

        if (paidSendsUsed >= allowance)
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, PaidChannelStatus.ElectionCap);
        }

        var anyUnderCap = approvedIds.Exists(id =>
        {
            var owner = owners.First(row => row.UserId == id);
            var cap = owner.DailyCapOverride ?? _options.ResolvedOwnerDailyPaidSendCap;
            var used = owner.SendCount ?? 0;
            return used < cap;
        });
        if (!anyUnderCap)
        {
            return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, PaidChannelStatus.OwnerDailyCap);
        }

        return new PaidChannelSnapshot(paidSendsUsed, allowance, onlineVotingSuspended, null);
    }

    private static void ApplySnapshot(ElectionDto dto, PaidChannelSnapshot snapshot)
    {
        dto.PaidSendsUsed = snapshot.PaidSendsUsed;
        dto.PaidSendAllowance = snapshot.PaidSendAllowance;
        dto.OnlineVotingSuspended = snapshot.OnlineVotingSuspended;
        dto.PaidChannelBlockReason = snapshot.BlockReason;
    }

    private sealed record PaidChannelSnapshot(
        int PaidSendsUsed,
        int PaidSendAllowance,
        bool OnlineVotingSuspended,
        string? BlockReason);

    private sealed record OwnerPaidRow(
        Guid UserId,
        bool HasControl,
        bool PaidSendsApproved,
        bool SendsFrozen,
        string? RestrictionStatus,
        int? DailyCapOverride,
        int? SendCount);
}
