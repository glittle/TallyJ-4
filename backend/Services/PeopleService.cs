using System.Linq.Expressions;
using Backend.Configuration;
using Backend.Context;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Helpers;
using Backend.DTOs.People;
using Backend.DTOs.SignalR;
using Backend.Models;
using Backend.Services.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Backend.Services;

/// <summary>
/// Service for managing people operations including creation, retrieval, updates, and deletion.
/// Provides functionality to handle people within elections and their voting capabilities.
/// </summary>
public class PeopleService : IPeopleService
{
    private readonly MainDbContext _context;
    private readonly ILogger<PeopleService> _logger;
    private readonly ISignalRNotificationService _signalRNotificationService;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly IGreenApiWhatsAppClient? _greenApiWhatsAppClient;
    private readonly IVoterContactReviewer? _voterContactReviewer;
    private readonly IOnlineVotingHost? _onlineVotingHost;
    private readonly Func<CancellationToken, Task> _delayBetweenProviderCalls;

    /// <summary>
    /// Pause between GreenAPI <c>checkWhatsapp</c> calls so a selected list
    /// of ~20 does not burst the provider. Inclusive range.
    /// </summary>
    internal const int ProviderCallDelayMinMs = 200;

    /// <summary>
    /// Upper bound (inclusive) for the pause between GreenAPI checks.
    /// </summary>
    internal const int ProviderCallDelayMaxMs = 400;

    /// <summary>
    /// Initializes a new instance of the PeopleService.
    /// </summary>
    public PeopleService(
        MainDbContext context,
        ILogger<PeopleService> logger,
        ISignalRNotificationService signalRNotificationService,
        IHttpContextAccessor? httpContextAccessor = null,
        IGreenApiWhatsAppClient? greenApiWhatsAppClient = null,
        Func<CancellationToken, Task>? delayBetweenProviderCalls = null,
        IVoterContactReviewer? voterContactReviewer = null,
        IOnlineVotingHost? onlineVotingHost = null)
    {
        _context = context;
        _logger = logger;
        _signalRNotificationService = signalRNotificationService;
        _httpContextAccessor = httpContextAccessor;
        _greenApiWhatsAppClient = greenApiWhatsAppClient;
        _voterContactReviewer = voterContactReviewer;
        _onlineVotingHost = onlineVotingHost;
        _delayBetweenProviderCalls = delayBetweenProviderCalls ?? DefaultDelayBetweenProviderCalls;
    }

    private static Task DefaultDelayBetweenProviderCalls(CancellationToken cancellationToken)
    {
        var ms = Random.Shared.Next(ProviderCallDelayMinMs, ProviderCallDelayMaxMs + 1);
        return Task.Delay(ms, cancellationToken);
    }

    /// <summary>
    /// Retrieves a paginated list of people for a specific election with optional filtering.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <param name="pageNumber">The page number to retrieve (1-based). Default is 1.</param>
    /// <param name="pageSize">The number of people per page. Default is 50.</param>
    /// <param name="search">Optional substring. See <see cref="PersonSearchPredicate"/>.</param>
    /// <param name="canVote">When set, keeps rows whose stored <c>CanVote</c> equals this value. A null stored value matches neither true nor false. This is not <see cref="PersonEligibilityHelper.CanVote"/>.</param>
    /// <param name="canReceiveVotes">When set, keeps rows whose stored <c>CanReceiveVotes</c> equals this value. A null stored value matches neither true nor false. This is not <see cref="PersonEligibilityHelper.CanReceiveVotes"/>.</param>
    /// <returns>A paginated response containing person DTOs with their vote counts.</returns>
    public async Task<PaginatedResponse<PersonDto>> GetPeopleByElectionAsync(
        Guid electionGuid,
        int pageNumber = 1,
        int pageSize = 50,
        string? search = null,
        bool? canVote = null,
        bool? canReceiveVotes = null)
    {
        var query = _context.People
            .Where(p => p.ElectionGuid == electionGuid)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var searchLower = search.ToLower();
            query = query.Where(PersonSearchPredicate(searchLower));
        }

        if (canVote.HasValue)
        {
            query = query.Where(p => p.CanVote == canVote.Value);
        }

        if (canReceiveVotes.HasValue)
        {
            query = query.Where(p => p.CanReceiveVotes == canReceiveVotes.Value);
        }

        var totalCount = await query.CountAsync();

        var people = await query
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Include(p => p.Results)
            .ToListAsync();

        var peopleDtos = people.Select(p =>
        {
            var dto = MapToPersonDto(p);
            dto.VoteCount = p.Results.FirstOrDefault()?.VoteCount ?? 0;
            return dto;
        }).ToList();

        await ApplyPhoneSmsHintsAsync(peopleDtos, people);

        return PaginatedResponse<PersonDto>.Create(peopleDtos, pageNumber, pageSize, totalCount);
    }

    /// <summary>
    /// Retrieves a specific person by their unique identifier.
    /// </summary>
    /// <param name="personGuid">The unique identifier of the person.</param>
    /// <returns>A PersonDto containing the person information with vote count, or null if not found.</returns>
    public async Task<PersonDto?> GetPersonByGuidAsync(Guid personGuid)
    {
        var person = await _context.People
            .Include(p => p.Results)
            .FirstOrDefaultAsync(p => p.PersonGuid == personGuid);

        if (person == null)
        {
            return null;
        }

        var dto = MapToPersonDto(person);
        dto.VoteCount = person.Results.FirstOrDefault()?.VoteCount ?? 0;
        dto.PhoneOnlineVoter = await LoadPhoneSmsHintAsync(person.Phone);

        return dto;
    }

    /// <summary>
    /// Creates a new person for an election.
    /// </summary>
    /// <param name="createDto">The data transfer object containing person creation information.</param>
    /// <returns>A PersonDto representing the created person.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a person with the same email or phone already exists.</exception>
    public async Task<PersonDto> CreatePersonAsync(CreatePersonDto createDto)
    {
        await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, createDto.ElectionGuid);
        await ThrowIfGuestCannotAddPeopleAsync(createDto.ElectionGuid);

        await ThrowIfDuplicateContactAsync(createDto.ElectionGuid, createDto.Email, createDto.Phone);

        var person = createDto.CopyMatchingPropertiesToNew<Person>();
        person.PersonGuid = Guid.NewGuid();
        person.RowVersion = new byte[8];

        // Sync eligibility based on IneligibleReasonCode
        SyncEligibility(person);

        _context.People.Add(person);
        await OnlineVoterPhoneHelper.EnsureOnlineVoterForPhoneAsync(_context, person.Phone);
        await _context.SaveChangesAsync();
        if (_voterContactReviewer != null
            && (!string.IsNullOrWhiteSpace(person.Phone) || !string.IsNullOrWhiteSpace(person.Email)))
        {
            await _voterContactReviewer.ReviewElectionAsync(person.ElectionGuid);
        }

        _logger.LogInformation("Created person {PersonGuid} - {FullName}", person.PersonGuid, person.FullName);

        await _signalRNotificationService.SendPersonUpdateAsync(new PersonUpdateDto
        {
            ElectionGuid = person.ElectionGuid,
            PersonGuid = person.PersonGuid,
            Action = "added",
            FirstName = person.FirstName,
            LastName = person.LastName,
            UpdatedAt = DateTime.UtcNow
        });

        return await GetPersonByGuidAsync(person.PersonGuid) ?? MapToPersonDto(person);
    }

    /// <summary>
    /// Updates an existing person with new information.
    /// </summary>
    /// <param name="personGuid">The unique identifier of the person to update.</param>
    /// <param name="updateDto">The data transfer object containing updated person information.</param>
    /// <returns>A PersonDto representing the updated person, or null if the person was not found.</returns>
    /// <exception cref="InvalidOperationException">Thrown when a person with the same email or phone already exists.</exception>
    public async Task<PersonDto?> UpdatePersonAsync(Guid personGuid, UpdatePersonDto updateDto)
    {
        var person = await _context.People.FirstOrDefaultAsync(p => p.PersonGuid == personGuid);

        if (person == null)
        {
            return null;
        }

        await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, person.ElectionGuid);

        var previousIneligibleReasonCode = person.IneligibleReasonCode;

        var onlineStatus = await LoadLatestOnlineBallotStatusAsync(person.ElectionGuid, person.PersonGuid);
        if (PersonEligibilityHelper.HasAcceptedBallot(person, OnlineBallotStatus.IsProcessed(onlineStatus))
            && !string.Equals(previousIneligibleReasonCode, updateDto.IneligibleReasonCode, StringComparison.Ordinal)
            && PersonEligibilityHelper.ReasonRemovesVoteEligibility(updateDto.IneligibleReasonCode))
        {
            throw new InvalidOperationException(PeopleMessageKeys.CannotMarkCannotVoteAfterVoted);
        }

        if (!string.IsNullOrWhiteSpace(updateDto.Email) && updateDto.Email != person.Email)
        {
            await ThrowIfDuplicateContactAsync(person.ElectionGuid, updateDto.Email, phone: null, exceptPersonGuid: personGuid);
        }

        var previousPhone = person.Phone;
        var previousEmail = person.Email;

        if (!string.IsNullOrWhiteSpace(updateDto.Phone) && updateDto.Phone != person.Phone)
        {
            await ThrowIfDuplicateContactAsync(person.ElectionGuid, email: null, updateDto.Phone, exceptPersonGuid: personGuid);
        }

        updateDto.CopyMatchingPropertiesTo(person);

        // Sync eligibility based on IneligibleReasonCode
        SyncEligibility(person);

        if (person.IneligibleReasonCode != previousIneligibleReasonCode)
        {
            await VoteStatusRefresher.RefreshVotesForPersonAsync(_context, person, _logger);
        }

        await OnlineVoterPhoneHelper.EnsureOnlineVoterForPhoneAsync(_context, person.Phone);

        // New number must be re-checked. Do not copy the old number's WhatsAppStatus onto it.
        // A non-P occupant of the new VoterId is not converted and is not written.
        var phoneChanged = !string.Equals(previousPhone, person.Phone, StringComparison.Ordinal);
        if (phoneChanged && !string.IsNullOrWhiteSpace(person.Phone))
        {
            var newPhoneRow = await OnlineVoterPhoneHelper.FindTrackedPhoneOnlineVoterAsync(
                _context, person.Phone);
            if (newPhoneRow != null)
            {
                newPhoneRow.WhatsAppStatus = null;
            }
        }

        await _context.SaveChangesAsync();
        var emailChanged = !string.Equals(previousEmail, person.Email, StringComparison.Ordinal);
        if (_voterContactReviewer != null && (phoneChanged || emailChanged))
        {
            await _voterContactReviewer.ReviewElectionAsync(person.ElectionGuid);
        }

        _logger.LogInformation("Updated person {PersonGuid}", personGuid);

        await _signalRNotificationService.SendPersonUpdateAsync(new PersonUpdateDto
        {
            ElectionGuid = person.ElectionGuid,
            PersonGuid = person.PersonGuid,
            Action = "updated",
            FirstName = person.FirstName,
            LastName = person.LastName,
            UpdatedAt = DateTime.UtcNow
        });

        return await GetPersonByGuidAsync(personGuid);
    }

    /// <summary>
    /// Deletes a person by their unique identifier.
    /// </summary>
    /// <param name="personGuid">The unique identifier of the person to delete.</param>
    /// <returns>True if the person was successfully deleted, false if the person was not found.</returns>
    public async Task<bool> DeletePersonAsync(Guid personGuid)
    {
        var person = await _context.People.FirstOrDefaultAsync(p => p.PersonGuid == personGuid);

        if (person == null)
        {
            return false;
        }

        await ValidateCanDeletePersonAsync(person);

        var electionGuid = person.ElectionGuid;
        var firstName = person.FirstName;
        var lastName = person.LastName;

        _context.People.Remove(person);
        await _context.SaveChangesAsync();

        _logger.LogInformation("Deleted person {PersonGuid}", personGuid);

        await _signalRNotificationService.SendPersonUpdateAsync(new PersonUpdateDto
        {
            ElectionGuid = electionGuid,
            PersonGuid = personGuid,
            Action = "deleted",
            FirstName = firstName,
            LastName = lastName,
            UpdatedAt = DateTime.UtcNow
        });

        return true;
    }

    /// <summary>
    /// Searches people in one election. See <see cref="PersonSearchPredicate"/>. Returns at most 20 rows.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election to search within.</param>
    /// <param name="query">The search query string.</param>
    /// <returns>A list of up to 20 PersonDto objects matching the search criteria.</returns>
    public async Task<List<PersonDto>> SearchPeopleAsync(Guid electionGuid, string query)
    {
        var searchLower = query.ToLower();

        var people = await _context.People
            .Where(p => p.ElectionGuid == electionGuid)
            .Where(PersonSearchPredicate(searchLower))
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .Take(20)
            .Include(p => p.Results)
            .ToListAsync();

        return people.Select(p =>
        {
            var dto = MapToPersonDto(p);
            dto.VoteCount = p.Results.FirstOrDefault()?.VoteCount ?? 0;
            return dto;
        }).ToList();
    }

    /// <summary>
    /// Retrieves all people in an election for ballot entry, including ineligible persons.
    /// VoteCount is computed live from the Vote table rather than the Result (tally) table.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>A list of all people ordered by last name and first name.</returns>
    public async Task<List<PersonDto>> GetAllForBallotEntryAsync(Guid electionGuid)
    {
        var people = await _context.People
            .AsNoTracking()
            .Where(p => p.ElectionGuid == electionGuid)
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .ToListAsync();

        var liveVoteCounts = await _context.Votes
            .AsNoTracking()
            .Where(v => v.PersonGuid != null && v.Ballot.Location.ElectionGuid == electionGuid)
            .GroupBy(v => v.PersonGuid!.Value)
            .Select(g => new { PersonGuid = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PersonGuid, x => x.Count);

        return people.Select(p =>
        {
            var dto = MapToPersonDto(p);
            dto.VoteCount = liveVoteCounts.TryGetValue(p.PersonGuid, out var count) ? count : 0;
            return dto;
        }).ToList();
    }

    /// <summary>
    /// Blank emails and phones are not identities. Two people with no email, or two with no phone,
    /// are not duplicates of each other. A real duplicate names the contact that matched.
    /// </summary>
    private async Task ThrowIfDuplicateContactAsync(
        Guid electionGuid,
        string? email,
        string? phone,
        Guid? exceptPersonGuid = null)
    {
        if (!string.IsNullOrWhiteSpace(email))
        {
            var emailTaken = _context.People.Where(p =>
                p.ElectionGuid == electionGuid && p.Email == email);
            if (exceptPersonGuid.HasValue)
            {
                var id = exceptPersonGuid.Value;
                emailTaken = emailTaken.Where(p => p.PersonGuid != id);
            }

            if (await emailTaken.AnyAsync())
            {
                throw new InvalidOperationException($"A person with email '{email}' already exists in this election");
            }
        }

        if (!string.IsNullOrWhiteSpace(phone))
        {
            var phoneTaken = _context.People.Where(p =>
                p.ElectionGuid == electionGuid && p.Phone == phone);
            if (exceptPersonGuid.HasValue)
            {
                var id = exceptPersonGuid.Value;
                phoneTaken = phoneTaken.Where(p => p.PersonGuid != id);
            }

            if (await phoneTaken.AnyAsync())
            {
                throw new InvalidOperationException($"A person with phone '{phone}' already exists in this election");
            }
        }
    }

    /// <summary>
    /// v3 PeopleModel.SavePerson: guests may add a person only when
    /// <see cref="Election.GuestTellersCanAddPeople"/> is on. No HttpContext
    /// (unit tests) is treated as a full teller.
    /// </summary>
    private async Task ThrowIfGuestCannotAddPeopleAsync(Guid electionGuid)
    {
        if (!GuestTellerClaims.IsGuestTeller(_httpContextAccessor?.HttpContext?.User))
        {
            return;
        }

        var allowed = await _context.Elections
            .AsNoTracking()
            .Where(e => e.ElectionGuid == electionGuid)
            .Select(e => e.GuestTellersCanAddPeople)
            .FirstOrDefaultAsync();

        if (!allowed)
        {
            throw new InvalidOperationException(PeopleMessageKeys.GuestCannotAddPeople);
        }
    }

    /// <summary>
    /// Synchronizes CanVote and CanReceiveVotes from IneligibleReasonCode.
    /// </summary>
    private void SyncEligibility(Person person)
    {
        if (!string.IsNullOrWhiteSpace(person.IneligibleReasonCode))
        {
            var reason = IneligibleReasonEnum.GetByCode(person.IneligibleReasonCode);
            if (reason != null)
            {
                person.CanVote = reason.CanVote;
                person.CanReceiveVotes = reason.CanReceiveVotes;
            }
            else
            {
                person.CanVote = false;
                person.CanReceiveVotes = false;
                _logger.LogWarning("Unknown IneligibleReasonCode {Code} for person {PersonGuid}, setting CanVote=false, CanReceiveVotes=false",
                    person.IneligibleReasonCode, person.PersonGuid);
            }
        }
        else
        {
            person.IneligibleReasonCode = null;
            person.CanVote = true;
            person.CanReceiveVotes = true;
        }
    }

    /// <summary>
    /// Retrieves all people in an election as a lightweight list for display.
    /// Returns only the essential fields needed for the list view.
    /// </summary>
    /// <param name="electionGuid">The unique identifier of the election.</param>
    /// <returns>A list of lightweight person DTOs ordered by last name and first name.</returns>
    public async Task<List<PersonListDto>> GetAllPeopleForListAsync(Guid electionGuid)
    {
        var people = await _context.People
            .Where(p => p.ElectionGuid == electionGuid)
            .OrderBy(p => p.LastName)
            .ThenBy(p => p.FirstName)
            .ToListAsync();

        var dtos = people.Select(MapToPersonListDto).ToList();
        await ApplyPhoneSmsHintsAsync(dtos, people);
        await ApplyLastAnnouncementsAsync(electionGuid, dtos);
        return dtos;
    }

    /// <summary>
    /// Retrieves detailed information about a specific person, including registration history
    /// and phone OnlineVoter SMS/auth status when the person has a phone.
    /// Includes all editable fields.
    /// </summary>
    /// <param name="personGuid">The unique identifier of the person.</param>
    /// <returns>Detailed person data with history, or null if not found.</returns>
    public async Task<PersonDetailDto?> GetPersonDetailsAsync(Guid personGuid)
    {
        var person = await _context.People
            .Include(p => p.Results)
            .FirstOrDefaultAsync(p => p.PersonGuid == personGuid);

        if (person == null)
        {
            return null;
        }

        var dto = MapToPersonDetailDto(person);

        // Get vote count (how many votes this person has received)
        dto.VoteCount = person.Results.FirstOrDefault()?.VoteCount ?? 0;
        dto.CanDelete = await CanDeletePersonAsync(person);
        dto.PhoneOnlineVoter = await MapPhoneOnlineVoterAsync(person.Phone);
        var onlineStatus = await LoadLatestOnlineBallotStatusAsync(
            person.ElectionGuid,
            person.PersonGuid);
        dto.OnlineBallotStatus = onlineStatus;
        dto.HasAcceptedBallot = PersonEligibilityHelper.HasAcceptedBallot(
            person,
            OnlineBallotStatus.IsProcessed(onlineStatus));

        await ApplyKioskCodeDetailAsync(person, dto);

        return dto;
    }

    /// <inheritdoc />
    public async Task<string?> GenerateKioskCodeAsync(Guid personGuid)
    {
        var person = await _context.People.FirstOrDefaultAsync(p => p.PersonGuid == personGuid);
        if (person == null)
        {
            return null;
        }

        await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, person.ElectionGuid);

        if (!string.IsNullOrWhiteSpace(person.VotingMethod))
        {
            throw new InvalidOperationException("Cannot generate a kiosk code for a person who has already registered.");
        }

        if (KioskCodeLifetime.IsConsumed(person.KioskCode))
        {
            throw new InvalidOperationException("This kiosk code has already been used.");
        }

        var onlineStatus = await LoadLatestOnlineBallotStatusAsync(person.ElectionGuid, person.PersonGuid);
        if (OnlineBallotStatus.IsProcessed(onlineStatus))
        {
            throw new InvalidOperationException("Cannot generate a kiosk code for a person who has already voted.");
        }

        if (!await ElectionSupportsKioskAsync(person.ElectionGuid))
        {
            throw new InvalidOperationException("This election does not support kiosk voting.");
        }

        if (_onlineVotingHost is { Supported: false })
        {
            throw new OnlineVotingUnavailableException();
        }

        if (_onlineVotingHost != null)
        {
            var usesOnlineVoting = await _context.Elections
                .AsNoTracking()
                .Where(election => election.ElectionGuid == person.ElectionGuid)
                .Select(election => election.UseOnlineVoting)
                .FirstOrDefaultAsync();
            if (!usesOnlineVoting)
            {
                throw new OnlineVotingDisabledException();
            }

            if (await OwnerRestrictionQueries.ElectionBlocksOnlineVotingAsync(_context, person.ElectionGuid))
            {
                throw new OnlineVotingSuspendedException();
            }
        }

        var code = KioskCodeLifetime.HasLiveCode(person.KioskCode)
            ? person.KioskCode!
            : await EnsureKioskCodeAsync(person);

        await StampKioskLoginWindowAsync(person.ElectionGuid, code);
        return code;
    }

    /// <inheritdoc />
    public async Task<PersonPhoneOnlineVoterDto?> SetPersonPhoneSmsStatusAsync(
        Guid personGuid,
        SetPersonPhoneSmsStatusDto dto)
    {
        var person = await _context.People.FirstOrDefaultAsync(p => p.PersonGuid == personGuid);
        if (person == null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(person.Phone))
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneSmsStatusNoPhone);
        }

        if (!OnlineVoterSmsStatus.TryNormalizeManualValue(dto.SmsStatus, out var status) || status is null)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneSmsStatusInvalid);
        }

        var row = await OnlineVoterPhoneHelper.FindTrackedPhoneOnlineVoterAsync(_context, person.Phone);
        if (row == null)
        {
            await OnlineVoterPhoneHelper.EnsureOnlineVoterForPhoneAsync(_context, person.Phone);
            row = await OnlineVoterPhoneHelper.FindTrackedPhoneOnlineVoterAsync(_context, person.Phone);
        }

        if (row == null)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneSmsStatusNoPhoneRow);
        }

        row.SmsStatus = status;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Set phone SmsStatus for person {PersonGuid} to {SmsStatus}",
            personGuid,
            status);

        return await MapPhoneOnlineVoterAsync(person.Phone);
    }

    /// <inheritdoc />
    public async Task<PersonPhoneOnlineVoterDto?> CheckPersonPhoneWhatsAppAsync(Guid personGuid)
    {
        var person = await _context.People.FirstOrDefaultAsync(p => p.PersonGuid == personGuid);
        if (person == null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(person.Phone))
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNoPhone);
        }

        if (_greenApiWhatsAppClient == null)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNotConfigured);
        }

        await OnlineVoterPhoneHelper.EnsureOnlineVoterForPhoneAsync(_context, person.Phone);
        var row = await OnlineVoterPhoneHelper.FindTrackedPhoneOnlineVoterAsync(_context, person.Phone);
        if (row == null)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNoPhoneRow);
        }

        var check = await _greenApiWhatsAppClient.CheckWhatsAppAsync(person.Phone);
        if (!check.ProviderCalled)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNotConfigured);
        }

        row.WhatsAppStatus = check.Status;
        await _context.SaveChangesAsync();

        _logger.LogInformation(
            "Set phone WhatsAppStatus for person {PersonGuid} to {WhatsAppStatus}",
            personGuid,
            check.Status);

        return await MapPhoneOnlineVoterAsync(person.Phone);
    }

    /// <inheritdoc />
    public async Task<CheckSelectedWhatsAppResultDto> CheckMultipleWhatsAppAsync(
        Guid electionGuid,
        IReadOnlyList<Guid> personGuids,
        CancellationToken cancellationToken = default)
    {
        if (personGuids.Count > CheckSelectedWhatsAppDto.MaxSelectedPeople)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppTooMany);
        }

        if (_greenApiWhatsAppClient == null)
        {
            throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNotConfigured);
        }

        var requested = personGuids.Distinct().ToList();
        var result = new CheckSelectedWhatsAppResultDto();
        if (requested.Count == 0)
        {
            return result;
        }

        var people = await _context.People
            .Where(p => p.ElectionGuid == electionGuid && requested.Contains(p.PersonGuid))
            .ToListAsync(cancellationToken);
        var byGuid = people.ToDictionary(p => p.PersonGuid);

        var providerCalls = 0;
        var remainingCancelled = false;

        foreach (var personGuid in requested)
        {
            if (remainingCancelled || cancellationToken.IsCancellationRequested)
            {
                AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.Cancelled);
                continue;
            }

            if (!byGuid.TryGetValue(personGuid, out var person))
            {
                AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.SkippedOtherElection);
                continue;
            }

            if (string.IsNullOrWhiteSpace(person.Phone))
            {
                AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.SkippedNoPhone);
                continue;
            }

            await OnlineVoterPhoneHelper.EnsureOnlineVoterForPhoneAsync(
                _context, person.Phone, cancellationToken);
            var row = await OnlineVoterPhoneHelper.FindTrackedPhoneOnlineVoterAsync(
                _context, person.Phone, cancellationToken);
            // Identifier gate: persist only on VoterId + VoterIdType == "P". Do not convert.
            if (row == null || row.VoterIdType != "P")
            {
                AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.SkippedNonP);
                continue;
            }

            if (providerCalls > 0)
            {
                try
                {
                    await _delayBetweenProviderCalls(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    remainingCancelled = true;
                    AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.Cancelled);
                    continue;
                }
            }

            GreenApiWhatsAppCheckResult check;
            try
            {
                check = await _greenApiWhatsAppClient.CheckWhatsAppAsync(person.Phone, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                remainingCancelled = true;
                AddWhatsAppCheckOutcome(result, personGuid, WhatsAppCheckOutcome.Cancelled);
                continue;
            }

            if (!check.ProviderCalled)
            {
                throw new InvalidOperationException(PeopleMessageKeys.PhoneWhatsAppNotConfigured);
            }

            row.WhatsAppStatus = check.Status;
            // Persist a completed provider result even if the request was just cancelled.
            await _context.SaveChangesAsync(CancellationToken.None);
            providerCalls++;

            _logger.LogInformation(
                "Set phone WhatsAppStatus for person {PersonGuid} to {WhatsAppStatus}",
                personGuid,
                check.Status);

            AddWhatsAppCheckOutcome(result, personGuid, check.Status);
        }

        return result;
    }

    private static void AddWhatsAppCheckOutcome(
        CheckSelectedWhatsAppResultDto result,
        Guid personGuid,
        string outcome)
    {
        result.Results.Add(new CheckSelectedWhatsAppPersonResultDto
        {
            PersonGuid = personGuid,
            Outcome = outcome
        });

        switch (outcome)
        {
            case WhatsAppCheckOutcome.Ok:
                result.Checked++;
                result.Ok++;
                break;
            case WhatsAppCheckOutcome.NoWa:
                result.Checked++;
                result.NoWa++;
                break;
            case WhatsAppCheckOutcome.CheckFailed:
                result.Checked++;
                result.Failed++;
                break;
            case WhatsAppCheckOutcome.Cancelled:
                result.Cancelled = true;
                break;
            default:
                result.Skipped++;
                break;
        }
    }

    // =====================================================================
    // Explicit mapping helpers (replaces logic previously hidden in Mapster profiles).
    // =====================================================================

    /// <summary>
    /// EF-translatable substring match on first name, last name, other names,
    /// other last names, other info, combined info, email, and Bahá'í ID.
    /// <see cref="Person.FullName"/> is not mapped and is not compared.
    /// Phone is not compared.
    /// </summary>
    private static Expression<Func<Person, bool>> PersonSearchPredicate(string searchLower) =>
        p => (p.FirstName != null && p.FirstName.ToLower().Contains(searchLower)) ||
             p.LastName.ToLower().Contains(searchLower) ||
             (p.OtherNames != null && p.OtherNames.ToLower().Contains(searchLower)) ||
             (p.OtherLastNames != null && p.OtherLastNames.ToLower().Contains(searchLower)) ||
             (p.OtherInfo != null && p.OtherInfo.ToLower().Contains(searchLower)) ||
             (p.CombinedInfo != null && p.CombinedInfo.ToLower().Contains(searchLower)) ||
             (p.Email != null && p.Email.ToLower().Contains(searchLower)) ||
             (p.BahaiId != null && p.BahaiId.ToLower().Contains(searchLower));

    private static PersonDto MapToPersonDto(Person person)
    {
        var dto = person.CopyMatchingPropertiesToNew<PersonDto>();
        // Expose effective flags so null legacy rows match list UI (eligible unless explicitly false).
        dto.CanVote = PersonEligibilityHelper.CanVote(person);
        dto.CanReceiveVotes = PersonEligibilityHelper.CanReceiveVotes(person);
        return dto;
    }

    private static PersonListDto MapToPersonListDto(Person person)
    {
        var dto = person.CopyMatchingPropertiesToNew<PersonListDto>();
        dto.CanVote = PersonEligibilityHelper.CanVote(person);
        dto.CanReceiveVotes = PersonEligibilityHelper.CanReceiveVotes(person);
        return dto;
    }

    private static PersonDetailDto MapToPersonDetailDto(Person person)
    {
        var dto = person.CopyMatchingPropertiesToNew<PersonDetailDto>();
        dto.CanVote = PersonEligibilityHelper.CanVote(person);
        dto.CanReceiveVotes = PersonEligibilityHelper.CanReceiveVotes(person);
        return dto;
    }

    private async Task<PersonPhoneSmsHintDto?> LoadPhoneSmsHintAsync(string? phone)
    {
        return OnlineVoterPhoneHelper.ToListHint(
            phone,
            await OnlineVoterPhoneHelper.FindPhoneOnlineVoterAsync(_context, phone));
    }

    private async Task ApplyPhoneSmsHintsAsync(
        IReadOnlyList<PersonListDto> dtos,
        IReadOnlyList<Person> people)
    {
        var rows = await OnlineVoterPhoneHelper.FindPhoneOnlineVotersAsync(
            _context,
            people.Select(p => p.Phone));
        for (var i = 0; i < dtos.Count; i++)
        {
            dtos[i].PhoneOnlineVoter = OnlineVoterPhoneHelper.ToListHint(people[i].Phone, rows);
        }
    }

    private async Task ApplyLastAnnouncementsAsync(
        Guid electionGuid,
        IReadOnlyList<PersonListDto> dtos)
    {
        if (dtos.Count == 0)
        {
            return;
        }

        var guids = dtos.Select(dto => dto.PersonGuid).ToList();
        var rows = await _context.PersonLastAnnouncements
            .AsNoTracking()
            .Where(row => row.ElectionGuid == electionGuid && guids.Contains(row.PersonGuid))
            .ToListAsync();
        var byPerson = rows.GroupBy(row => row.PersonGuid)
            .ToDictionary(group => group.Key, group => BulkSendSupport.ChooseListRow(group));
        foreach (var dto in dtos)
        {
            if (!byPerson.TryGetValue(dto.PersonGuid, out var row) || row == null)
            {
                continue;
            }

            dto.LastAnnouncementChannel = row.Channel;
            dto.LastAnnouncementOutcome = row.Outcome;
            dto.LastAnnouncementError = row.Error;
        }
    }

    private async Task ApplyPhoneSmsHintsAsync(
        IReadOnlyList<PersonDto> dtos,
        IReadOnlyList<Person> people)
    {
        var rows = await OnlineVoterPhoneHelper.FindPhoneOnlineVotersAsync(
            _context,
            people.Select(p => p.Phone));
        for (var i = 0; i < dtos.Count; i++)
        {
            dtos[i].PhoneOnlineVoter = OnlineVoterPhoneHelper.ToListHint(people[i].Phone, rows);
        }
    }

    /// <summary>
    /// Phone OnlineVoter SMS/WhatsApp/auth for person detail. Null when there is no phone (UI hides the block).
    /// Lookup is VoterId == phone and VoterIdType == P; a non-P occupant is treated as no phone row.
    /// Recent SmsLog is by phone (+/- variant), not by P-row presence.
    /// </summary>
    private async Task<PersonPhoneOnlineVoterDto?> MapPhoneOnlineVoterAsync(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return null;
        }

        var row = await OnlineVoterPhoneHelper.FindPhoneOnlineVoterAsync(_context, phone);
        var recentSmsLogs = await LoadRecentSmsLogsAsync(phone);
        if (row == null)
        {
            return new PersonPhoneOnlineVoterDto
            {
                HasPhoneRow = false,
                RecentSmsLogs = recentSmsLogs
            };
        }

        return new PersonPhoneOnlineVoterDto
        {
            HasPhoneRow = true,
            WhenRegistered = row.WhenRegistered,
            WhenLastLogin = row.WhenLastLogin,
            SmsStatus = row.SmsStatus,
            WhatsAppStatus = row.WhatsAppStatus,
            RecentSmsLogs = recentSmsLogs
        };
    }

    private async Task<List<PersonSmsLogDto>> LoadRecentSmsLogsAsync(string phone)
    {
        var logs = await SmsLogPhoneHelper.FindRecentForPhoneAsync(_context, phone);
        return logs.Select(log => new PersonSmsLogDto
        {
            SentDate = log.SentDate,
            LastDate = log.LastDate,
            LastStatus = log.LastStatus,
            ErrorCode = log.ErrorCode
        }).ToList();
    }

    /// <summary>
    /// Latest <c>OnlineVotingInfo.Status</c>, or null when this person has no online row.
    /// </summary>
    private async Task<string?> LoadLatestOnlineBallotStatusAsync(Guid electionGuid, Guid personGuid)
    {
        return await _context.OnlineVotingInfos
            .AsNoTracking()
            .Where(o => o.ElectionGuid == electionGuid && o.PersonGuid == personGuid)
            .OrderByDescending(o => o.WhenStatus ?? o.WhenBallotCreated)
            .Select(o => o.Status)
            .FirstOrDefaultAsync();
    }

    private async Task<bool> CanDeletePersonAsync(Person person)
    {
        try
        {
            await ValidateCanDeletePersonAsync(person);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private async Task ValidateCanDeletePersonAsync(Person person)
    {
        await ElectionFinalizedWriteGuard.ThrowIfLockedAsync(_context, person.ElectionGuid);

        if (!string.IsNullOrWhiteSpace(person.VotingMethod))
        {
            throw new InvalidOperationException("Cannot delete a person who has already voted.");
        }

        if (person.HasOnlineBallot == true)
        {
            throw new InvalidOperationException("Cannot delete a person who has voted online.");
        }

        var votedFor = await _context.Votes.AnyAsync(v => v.PersonGuid == person.PersonGuid);
        if (votedFor)
        {
            throw new InvalidOperationException("Cannot delete a person who has been voted for.");
        }
    }

    private async Task ApplyKioskCodeDetailAsync(Person person, PersonDetailDto dto)
    {
        if (KioskCodeLifetime.IsConsumed(person.KioskCode))
        {
            dto.KioskCode = null;
            dto.KioskCodeConsumed = true;
            dto.KioskCodeExpiresAt = null;
            return;
        }

        if (!KioskCodeLifetime.HasLiveCode(person.KioskCode))
        {
            dto.KioskCode = null;
            dto.KioskCodeConsumed = false;
            dto.KioskCodeExpiresAt = null;
            return;
        }

        dto.KioskCode = person.KioskCode;
        dto.KioskCodeConsumed = false;

        var onlineVoter = await _context.OnlineVoters
            .AsNoTracking()
            .FirstOrDefaultAsync(ov =>
                ov.VoterId == KioskCodeLifetime.ToVoterId(person.ElectionGuid, person.KioskCode!) &&
                ov.VoterIdType == KioskCodeLifetime.VoterIdType);
        dto.KioskCodeExpiresAt = KioskCodeLifetime.ExpiresAt(onlineVoter?.VerifyCodeDate);
    }

    private async Task StampKioskLoginWindowAsync(Guid electionGuid, string code)
    {
        var normalized = code.Trim().ToUpperInvariant();
        var voterId = KioskCodeLifetime.ToVoterId(electionGuid, normalized);
        var onlineVoter = await _context.OnlineVoters
            .FirstOrDefaultAsync(ov =>
                ov.VoterId == voterId &&
                ov.VoterIdType == KioskCodeLifetime.VoterIdType);

        if (onlineVoter == null)
        {
            var occupant = await _context.OnlineVoters
                .FirstOrDefaultAsync(ov => ov.VoterId == voterId);
            if (occupant != null)
            {
                throw new InvalidOperationException(
                    "This kiosk code is already used as another voter identity.");
            }

            onlineVoter = new OnlineVoter
            {
                VoterId = voterId,
                VoterIdType = KioskCodeLifetime.VoterIdType,
                WhenRegistered = DateTimeOffset.UtcNow
            };
            _context.OnlineVoters.Add(onlineVoter);
        }

        onlineVoter.VerifyCode = normalized;
        onlineVoter.VerifyCodeDate = DateTimeOffset.UtcNow;
        onlineVoter.VerifyAttempts = 0;
        await _context.SaveChangesAsync();
    }

    private async Task<bool> ElectionSupportsKioskAsync(Guid electionGuid)
    {
        var votingMethods = await _context.Elections
            .Where(e => e.ElectionGuid == electionGuid)
            .Select(e => e.VotingMethods)
            .FirstOrDefaultAsync();

        return VotingMethodCodes.ElectionSupportsKiosk(votingMethods);
    }

    private const int MaxKioskCodeSaveAttempts = 20;

    private async Task<string> EnsureKioskCodeAsync(Person person)
    {
        for (var attempt = 0; attempt < MaxKioskCodeSaveAttempts; attempt++)
        {
            await _context.Entry(person).ReloadAsync();

            if (!string.IsNullOrWhiteSpace(person.KioskCode))
            {
                return person.KioskCode;
            }

            var existingCodes = await _context.People
                .AsNoTracking()
                .Where(p => p.ElectionGuid == person.ElectionGuid && p.KioskCode != null)
                .Select(p => p.KioskCode)
                .ToListAsync();

            person.KioskCode = KioskCodeHelper.GenerateUniqueCode(person.LastName, existingCodes);

            try
            {
                await _context.SaveChangesAsync();

                _logger.LogInformation(
                    "Generated kiosk code for person {PersonGuid} in election {ElectionGuid}",
                    person.PersonGuid,
                    person.ElectionGuid);

                return person.KioskCode;
            }
            catch (DbUpdateException ex) when (DbUpdateExceptionHelper.IsUniqueConstraintViolation(ex))
            {
                _logger.LogDebug(
                    "Kiosk code collision for person {PersonGuid} in election {ElectionGuid} on attempt {Attempt}",
                    person.PersonGuid,
                    person.ElectionGuid,
                    attempt + 1);
            }
        }

        throw new InvalidOperationException("Unable to generate a unique kiosk code for this election.");
    }
}



