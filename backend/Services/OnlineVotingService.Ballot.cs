using System.Collections.Generic;
using System.Text.Json;
using Backend.Entities;
using Backend.DTOs.OnlineVoting;
using Backend.Enumerations;
using Backend.Helpers;
using Backend.Models;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

public partial class OnlineVotingService
{
    private static readonly JsonSerializerOptions PendingPayloadJson = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <inheritdoc/>
    public async Task<(bool Success, string? Error)> SubmitBallotAsync(SubmitOnlineBallotDto dto)
    {
        var attempt = 0;
        try
        {
            return await _context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
            {
                // The first attempt must not detach entities the caller still holds.
                // A retry drops Added rows from the failed attempt; the loads below read them again.
                var retry = ++attempt > 1;
                return SubmitBallotCoreAsync(dto, retry);
            });
        }
        catch (Exception ex) when (DbTransientFailure.IsTransient(ex))
        {
            // Retries are exhausted. The voter still gets the same submit error, once.
            _logger.LogError(ex, "Error submitting online ballot for election {ElectionGuid}", dto.ElectionGuid);
            return (false, "voting.submit.error");
        }
    }

    private async Task<(bool Success, string? Error)> SubmitBallotCoreAsync(SubmitOnlineBallotDto dto, bool clearTracker)
    {
        if (clearTracker)
        {
            _context.ChangeTracker.Clear();
        }

        using var transaction = await _context.Database.BeginTransactionAsync();
        var now = DateTimeOffset.UtcNow;

        try
        {
            // dto.VoterId is the authenticated session id. The controller overwrites
            // any client value before this call. A person who is not on this election
            // is refused for every id type — do not insert a row under a new PersonGuid.
            var election = await _context.Elections
                .FirstOrDefaultAsync(e => e.ElectionGuid == dto.ElectionGuid);

            if (election == null)
            {
                return (false, "voting.submit.electionNotFound");
            }

            var kioskBallot = KioskCodeLifetime.TryParseVoterId(
                    dto.VoterId, out var kioskElection, out _)
                && kioskElection == election.ElectionGuid;
            if (!election.UseOnlineVoting
                || (!kioskBallot
                    && await OwnerRestrictionQueries.ElectionBlocksOnlineVotingAsync(
                        _context,
                        election.ElectionGuid)))
            {
                await transaction.RollbackAsync();
                return (false, "voting.submit.notOpen");
            }

            var onlineVoter = await FindOnlineVoterForBallotAsync(dto.ElectionGuid, dto.VoterId);

            if (onlineVoter == null)
            {
                return (false, "voting.submit.voterNotFound");
            }

            var person = await FindPersonForVoterAsync(dto.ElectionGuid, dto.VoterId);
            if (person == null)
            {
                await transaction.RollbackAsync();
                return (false, "voting.submit.voterNotFound");
            }

            if (ElectionFinalizedWriteGuard.IsLocked(election.ElectionStage))
            {
                return (false, ElectionStageMessageKeys.FinalizedOnlineSubmit);
            }

            if (!OnlineVotingWindow.IsCurrentlyOpen(
                    election.UseOnlineVoting,
                    election.OnlineWhenOpen,
                    election.OnlineWhenClose,
                    now))
            {
                return (false, "voting.submit.notOpen");
            }

            var existingVotingInfo = await _context.OnlineVotingInfos
                .Where(ovi => ovi.ElectionGuid == dto.ElectionGuid && ovi.PersonGuid == person.PersonGuid)
                .OrderByDescending(ovi => ovi.WhenStatus ?? ovi.WhenBallotCreated)
                .FirstOrDefaultAsync();

            if (existingVotingInfo != null && CannotChangeOnlineVote(existingVotingInfo))
            {
                await transaction.RollbackAsync();
                return (false, "voting.submit.alreadyProcessed");
            }

            if (VotingMethodCodes.IsRecordedOtherThanOnline(person.VotingMethod))
            {
                await transaction.RollbackAsync();
                return (false, "voting.submit.alreadyVotedAnotherWay");
            }

            // Draft autosave may be short. A real submit must name exactly
            // Number to Elect, or Accept-all would later spoil it as Too Few.
            if (!dto.IsDraft)
            {
                var required = election.NumberToElect ?? 0;
                var eligible = await LoadEligibleOnlineNamesAsync(election.ElectionGuid);
                var chosen = OnlineBallotNameCount.CountDistinctValidNames(
                    dto.Votes,
                    election.OnlineSelectionProcess,
                    eligible);
                if (required < 1 || chosen != required)
                {
                    await transaction.RollbackAsync();
                    return (false, OnlineBallotNameCount.ExactCountError);
                }
            }

            var payloadJson = SerializePendingPayload(dto.Votes, dto.ListPool);

            if (existingVotingInfo != null)
            {
                var wrote = await TryWritePendingPayloadIfEditableAsync(
                    existingVotingInfo, payloadJson, now, dto.IsDraft);
                if (!wrote)
                {
                    await transaction.RollbackAsync();
                    return (false, "voting.submit.alreadyProcessed");
                }
            }
            else
            {
                _context.OnlineVotingInfos.Add(new OnlineVotingInfo
                {
                    ElectionGuid = dto.ElectionGuid,
                    PersonGuid = person.PersonGuid,
                    WhenBallotCreated = now,
                    Status = OnlineBallotStatus.StatusAfterWrite(null, dto.IsDraft),
                    WhenStatus = now,
                    ListPool = payloadJson,
                    PoolLocked = true
                });
            }

            person.HasOnlineBallot = true;

            if (!dto.IsDraft && onlineVoter.VoterIdType == KioskCodeLifetime.VoterIdType)
            {
                // End the 15-minute login window so the same code cannot open a new
                // session. Person.KioskCode stays so this JWT can still look up the row.
                onlineVoter.VerifyCode = null;
                onlineVoter.VerifyCodeDate = null;
            }

            await ApplyNotifyPreferenceAsync(onlineVoter, dto.NotifyWhenProcessed);

            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            _logger.LogInformation("Online ballot submitted for election {ElectionGuid}", dto.ElectionGuid);

            // Draft autosave does not change monitor totals. A real submit does.
            // Notify after commit so a hub failure cannot turn a saved ballot into an error.
            if (!dto.IsDraft)
            {
                try
                {
                    await _signalRNotificationService.NotifyOnlineBallotsChangedAsync(dto.ElectionGuid);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Online ballot saved but monitor notify failed for election {ElectionGuid}",
                        dto.ElectionGuid);
                }
            }

            return (true, null);
        }
        catch (Exception ex) when (DbTransientFailure.IsTransient(ex))
        {
            await transaction.RollbackAsync();
            throw;
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Error submitting online ballot for election {ElectionGuid}",
                dto.ElectionGuid);
            return (false, "voting.submit.error");
        }
    }

    /// <inheritdoc/>
    public async Task<OnlineVoteStatusDto> GetVoteStatusAsync(Guid electionGuid, string voterId)
    {
        var person = await FindPersonForVoterAsync(electionGuid, voterId);

        if (person == null)
        {
            return new OnlineVoteStatusDto
            {
                HasVoted = false,
                Message = "voting.status.voterNotFound"
            };
        }

        var votingInfo = await _context.OnlineVotingInfos
            .Where(ov => ov.ElectionGuid == electionGuid && ov.PersonGuid == person.PersonGuid)
            .OrderByDescending(ov => ov.WhenBallotCreated)
            .FirstOrDefaultAsync();

        var votedAnotherWay = VotingMethodCodes.IsRecordedOtherThanOnline(person.VotingMethod);
        var cannotChange = (votingInfo != null && CannotChangeOnlineVote(votingInfo))
                           || votedAnotherWay;
        var isProcessed = votingInfo != null && OnlineBallotStatus.IsProcessed(votingInfo.Status);
        var isProcessing = votingInfo != null && OnlineBallotStatus.IsProcessing(votingInfo.Status);
        var isDraft = votingInfo != null && OnlineBallotStatus.IsDraft(votingInfo.Status);
        var hasPending = votingInfo != null && OnlineBallotStatus.IsSubmitted(votingInfo.Status);

        var priorVotes = new List<OnlineVoteDto>();
        var listPool = new List<OnlinePoolEntryDto>();

        if ((isDraft || hasPending || isProcessing) && TryReadPendingPayload(votingInfo!.ListPool, out var payload))
        {
            priorVotes = payload.Votes;
            listPool = payload.Pool;
        }
        else if (hasPending && votingInfo!.BallotGuid != null)
        {
            listPool = ParseLegacyPoolArray(votingInfo.ListPool);
            var storedVotes = await _context.Votes
                .Where(v => v.BallotGuid == votingInfo.BallotGuid)
                .OrderBy(v => v.PositionOnBallot)
                .Select(v => new
                {
                    v.PersonGuid,
                    v.OnlineVoteRaw,
                    v.PersonCombinedInfo,
                    v.PositionOnBallot
                })
                .ToListAsync();

            priorVotes = storedVotes.Select(v =>
            {
                var displayName = OnlineRawVote.Parse(v.OnlineVoteRaw).ToDisplayName();
                return new OnlineVoteDto
                {
                    PersonGuid = v.PersonGuid,
                    VoteName = !string.IsNullOrEmpty(displayName)
                        ? displayName
                        : v.PersonCombinedInfo,
                    PositionOnBallot = v.PositionOnBallot
                };
            }).ToList();
        }

        var onlineVoter = await _context.OnlineVoters
            .FirstOrDefaultAsync(ov => ov.VoterId == voterId);

        var hasVoted = person.HasOnlineBallot == true
                       || isDraft
                       || hasPending
                       || isProcessing
                       || isProcessed
                       || votedAnotherWay;
        return new OnlineVoteStatusDto
        {
            HasVoted = hasVoted,
            WhenSubmitted = hasPending || isProcessing || isProcessed
                ? votingInfo?.WhenBallotCreated
                : null,
            Message = votedAnotherWay
                ? "voting.status.alreadyVotedAnotherWay"
                : cannotChange
                    ? "voting.status.alreadyProcessed"
                    : hasVoted
                        ? "voting.status.alreadyVoted"
                        : "voting.status.notVoted",
            PriorVotes = priorVotes,
            ListPool = listPool,
            NotifyWhenProcessed = HasNotifyProcessedPreference(onlineVoter?.EmailCodes),
            CanChangeVote = !cannotChange
        };
    }

    /// <summary>
    /// True when the voter cannot change the vote: Accept-all has claimed the row
    /// (Processing), finished it (Processed), or a legacy submit-creates-ballot row
    /// still has BallotGuid. Draft and Submitted remain editable.
    /// </summary>
    internal static bool CannotChangeOnlineVote(OnlineVotingInfo votingInfo)
    {
        return votingInfo.BallotGuid != null
               || OnlineBallotStatus.IsProcessed(votingInfo.Status)
               || OnlineBallotStatus.IsProcessing(votingInfo.Status);
    }

    /// <summary>
    /// Writes a pending payload while the row is still Draft or Submitted and has
    /// no BallotGuid. Draft autosave stays Draft; explicit submit promotes to
    /// Submitted. Already-Submitted rows stay Submitted even when
    /// <paramref name="isDraft"/> is true (payload only — never demote).
    /// Relational providers use a filtered UPDATE so a concurrent Accept-all
    /// that already set Processing or Processed cannot be clobbered. Does not
    /// touch BallotGuid.
    /// </summary>
    internal async Task<bool> TryWritePendingPayloadIfEditableAsync(
        OnlineVotingInfo existingVotingInfo,
        string payloadJson,
        DateTimeOffset now,
        bool isDraft)
    {
        if (_context.Database.IsRelational())
        {
            var updated = await _context.OnlineVotingInfos
                .Where(o => o.RowId == existingVotingInfo.RowId
                            && o.BallotGuid == null
                            && (o.Status == OnlineBallotStatus.Draft
                                || o.Status == OnlineBallotStatus.Submitted))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(o => o.WhenBallotCreated, now)
                    .SetProperty(o => o.WhenStatus, now)
                    .SetProperty(o => o.Status, o =>
                        o.Status == OnlineBallotStatus.Submitted
                            ? OnlineBallotStatus.Submitted
                            : isDraft
                                ? OnlineBallotStatus.Draft
                                : OnlineBallotStatus.Submitted)
                    .SetProperty(o => o.ListPool, payloadJson)
                    .SetProperty(o => o.PoolLocked, true));
            return updated == 1;
        }

        if (CannotChangeOnlineVote(existingVotingInfo)
            || !OnlineBallotStatus.IsEditable(existingVotingInfo.Status))
        {
            return false;
        }

        existingVotingInfo.WhenBallotCreated = now;
        existingVotingInfo.WhenStatus = now;
        existingVotingInfo.Status = OnlineBallotStatus.StatusAfterWrite(
            existingVotingInfo.Status, isDraft);
        existingVotingInfo.ListPool = payloadJson;
        existingVotingInfo.PoolLocked = true;
        return true;
    }

    private async Task ApplyNotifyPreferenceAsync(OnlineVoter? onlineVoter, bool notifyWhenProcessed)
    {
        if (onlineVoter == null)
        {
            return;
        }

        var codes = ParseEmailCodes(onlineVoter.EmailCodes);
        if (notifyWhenProcessed)
        {
            codes.Add(NotifyProcessedCode);
        }
        else
        {
            codes.Remove(NotifyProcessedCode);
        }

        onlineVoter.EmailCodes = codes.Count == 0 ? null : string.Join("|", codes);
        await Task.CompletedTask;
    }

    private static bool HasNotifyProcessedPreference(string? emailCodes)
    {
        return ParseEmailCodes(emailCodes).Contains(NotifyProcessedCode);
    }

    private static HashSet<string> ParseEmailCodes(string? emailCodes)
    {
        if (string.IsNullOrWhiteSpace(emailCodes))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        return emailCodes
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string SerializePendingPayload(
        List<OnlineVoteDto> votes,
        List<OnlinePoolEntryDto> pool)
    {
        return JsonSerializer.Serialize(new PendingOnlineBallotPayload
        {
            Votes = votes ?? new List<OnlineVoteDto>(),
            Pool = pool ?? new List<OnlinePoolEntryDto>()
        }, PendingPayloadJson);
    }

    internal static bool TryReadPendingPayload(string? listPool, out PendingOnlineBallotPayload payload)
    {
        payload = new PendingOnlineBallotPayload();
        if (string.IsNullOrWhiteSpace(listPool))
        {
            return false;
        }

        var trimmed = listPool.TrimStart();
        if (trimmed.StartsWith('['))
        {
            return false;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<PendingOnlineBallotPayload>(listPool, PendingPayloadJson);
            if (parsed == null)
            {
                return false;
            }

            payload = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when ListPool is a pending payload with at least one vote.
    /// Empty overwrite stays Submitted and is not Accept-all fodder.
    /// </summary>
    internal static bool HasVotesToAccept(string? listPool)
    {
        return TryReadPendingPayload(listPool, out var payload) && payload.Votes.Count > 0;
    }

    internal static List<OnlinePoolEntryDto> ParseLegacyPoolArray(string? listPool)
    {
        if (string.IsNullOrWhiteSpace(listPool))
        {
            return new List<OnlinePoolEntryDto>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<OnlinePoolEntryDto>>(listPool, PendingPayloadJson)
                   ?? new List<OnlinePoolEntryDto>();
        }
        catch (JsonException)
        {
            return new List<OnlinePoolEntryDto>();
        }
    }

    private async Task<Dictionary<Guid, string?>> LoadEligibleOnlineNamesAsync(Guid electionGuid)
    {
        var people = await _context.People
            .AsNoTracking()
            .Where(p => p.ElectionGuid == electionGuid && p.CanReceiveVotes == true)
            .Select(p => new
            {
                p.PersonGuid,
                p.FirstName,
                p.LastName,
                p.OtherLastNames,
                p.OtherNames,
                p.OtherInfo
            })
            .ToListAsync();

        var names = new Dictionary<Guid, string?>();
        foreach (var row in people)
        {
            names[row.PersonGuid] = PersonNameHelper.ComputeFullName(new Person
            {
                FirstName = row.FirstName,
                LastName = row.LastName,
                OtherLastNames = row.OtherLastNames,
                OtherNames = row.OtherNames,
                OtherInfo = row.OtherInfo
            });
        }

        return names;
    }

    private async Task<OnlineVoter?> FindOnlineVoterForBallotAsync(Guid electionGuid, string voterId)
    {
        if (KioskCodeLifetime.TryParseVoterId(voterId, out var parsedElection, out var code))
        {
            if (parsedElection != electionGuid)
            {
                return null;
            }

            return await _context.OnlineVoters
                .FirstOrDefaultAsync(ov =>
                    ov.VoterId == KioskCodeLifetime.ToVoterId(electionGuid, code) &&
                    ov.VoterIdType == KioskCodeLifetime.VoterIdType);
        }

        var scopedId = KioskCodeLifetime.ToVoterId(electionGuid, voterId);
        var kioskRow = await _context.OnlineVoters
            .FirstOrDefaultAsync(ov =>
                ov.VoterId == scopedId &&
                ov.VoterIdType == KioskCodeLifetime.VoterIdType);
        if (kioskRow != null)
        {
            return kioskRow;
        }

        return await _context.OnlineVoters
            .FirstOrDefaultAsync(ov => ov.VoterId == voterId);
    }

    private async Task<Person?> FindPersonForVoterAsync(Guid electionGuid, string voterId)
    {
        var parsed = KioskCodeLifetime.TryParseVoterId(voterId, out var kioskElection, out var kioskCode);
        return await _context.People
            .FirstOrDefaultAsync(p => p.ElectionGuid == electionGuid &&
                (p.Email == voterId ||
                 p.Phone == voterId ||
                 p.KioskCode == voterId ||
                 (parsed && p.ElectionGuid == kioskElection && p.KioskCode == kioskCode)));
    }
}
