using Backend;
using Backend.Configuration;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Context;
using Backend.Helpers;
using Backend.DTOs.Import;
using Backend.DTOs.Elections;
using Backend.Models;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;

namespace Backend.Services;

public class TallyJv3ElectionImportService : ElectionImportExportBase
{
    private const string LocationGuidAttribute = "LocationGuid";
    private const string PersonGuidAttribute = "PersonGuid";

    private readonly ISignalRNotificationService _signalRNotificationService;
    private readonly IVoterContactReviewer? _voterContactReviewer;
    private readonly IOnlineVotingHost? _onlineVotingHost;
    private Dictionary<Guid, int>? _importRowNumbers;

    public TallyJv3ElectionImportService(
        MainDbContext context,
        IElectionService electionService,
        ISignalRNotificationService signalRNotificationService,
        IVoterContactReviewer? voterContactReviewer = null,
        IOnlineVotingHost? onlineVotingHost = null)
        : base(context, electionService)
    {
        _signalRNotificationService = signalRNotificationService;
        _voterContactReviewer = voterContactReviewer;
        _onlineVotingHost = onlineVotingHost;
    }

    private Task ReportStatusAsync(Guid? userId, string message, bool isTemporary = false)
    {
        if (!userId.HasValue)
        {
            return Task.CompletedTask;
        }

        return _signalRNotificationService.SendElectionPackageLoaderStatusAsync(
            userId.Value,
            message,
            isTemporary);
    }

    private static async Task<XmlDocument> ValidateAndLoadTallyJv3XmlDocumentAsync(Stream xmlStream)
    {
        var schemaPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Schemas", "TallyJv2-Export.xsd");
        var xmlDoc = new XmlDocument();

        using (var reader = new StreamReader(xmlStream, System.Text.Encoding.UTF8, true, 1024, leaveOpen: true))
        {
            var xmlContent = await reader.ReadToEndAsync();
            xmlDoc.LoadXml(xmlContent);
        }

        // Reset stream position if seekable, so caller can read it again if needed
        if (xmlStream.CanSeek)
        {
            xmlStream.Position = 0;
        }

        // Validate against schema
        xmlDoc.Schemas.Add("urn:tallyj.bahai:v2", schemaPath);
        var validationErrors = new List<string>();
        xmlDoc.Validate((sender, args) =>
        {
            if (args.Severity == XmlSeverityType.Error)
                validationErrors.Add(args.Message);
        });

        if (validationErrors.Any())
        {
            throw new InvalidOperationException("XML validation failed: " + string.Join("; ", validationErrors));
        }

        return xmlDoc;
    }

    private static (Election election, Dictionary<Guid, Guid> guidMap) CreateElectionFromXml(XmlElement root, XmlNamespaceManager nsm)
    {
        var electionNode = root.SelectSingleNode("t:election", nsm) as XmlElement;
        if (electionNode == null) throw new InvalidOperationException("No election element found");

        // Create new election with remapped GUIDs
        var guidMap = new Dictionary<Guid, Guid>();
        var newElectionGuid = Guid.NewGuid();

        var election = new Election
        {
            ElectionGuid = newElectionGuid,
            Name = electionNode.GetAttribute("Name") ?? "Imported Election",
            Convenor = electionNode.GetAttribute("Convenor"),
            DateOfElection = ParseDateTime(electionNode.GetAttribute("DateOfElection")),
            ElectionType = electionNode.GetAttribute("ElectionType"),
            ElectionMode = electionNode.GetAttribute("ElectionMode"),
            NumberToElect = ParseInt(electionNode.GetAttribute("NumberToElect")),
            NumberExtra = ParseInt(electionNode.GetAttribute("NumberExtra")),
            ElectionPasscode = electionNode.GetAttribute("ElectionPasscode"),
            LastEnvNum = ParseInt(electionNode.GetAttribute("LastEnvNum")),
            ShowFullReport = ParseBool(electionNode.GetAttribute("ShowFullReport")),
            OnlineWhenOpen = ParseDateTime(electionNode.GetAttribute("OnlineWhenOpen")),
            OnlineWhenClose = ParseDateTime(electionNode.GetAttribute("OnlineWhenClose")),
            OnlineCloseIsEstimate = ParseBool(electionNode.GetAttribute("OnlineCloseIsEstimate")) ?? true,
            OnlineSelectionProcess = electionNode.GetAttribute("OnlineSelectionProcess"),
            EmailFromAddress = electionNode.GetAttribute("EmailFromAddress"),
            EmailFromName = electionNode.GetAttribute("EmailFromName"),
            EmailText = electionNode.GetAttribute("EmailText"),
            SmsText = electionNode.GetAttribute("SmsText"),
            EmailSubject = electionNode.GetAttribute("EmailSubject"),
            CustomMethods = electionNode.GetAttribute("CustomMethods"),
            VotingMethods = electionNode.GetAttribute("VotingMethods"),
            Flags = electionNode.GetAttribute("Flags"),
            RowVersion = new byte[8]
        };

        election.UseOnlineVoting = ParseBool(electionNode.GetAttribute("UseOnlineVoting"))
            ?? (election.OnlineWhenOpen != null || election.OnlineWhenClose != null);

        ElectionTellerAccessHelper.ApplyImportedGuestAccess(
            election,
            ParseBool(electionNode.GetAttribute("ListForPublic")),
            ParseDateTime(electionNode.GetAttribute("ListedForPublicAsOf")));

        return (election, guidMap);
    }

    private void ImportTellersFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid)
    {
        var tellerNodes = root.SelectNodes("t:teller", nsm);
        if (tellerNodes != null)
        {
            foreach (XmlElement tellerNode in tellerNodes)
            {
                var teller = new Teller
                {
                    ElectionGuid = electionGuid,
                    Name = tellerNode.GetAttribute("Name") ?? "",
                    RowVersion = new byte[8]
                };
                _context.Tellers.Add(teller);
            }
        }
    }

    private void ImportLocationsFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid, Dictionary<Guid, Guid> guidMap)
    {
        var locationNodes = root.SelectNodes("t:location", nsm);
        if (locationNodes != null)
        {
            foreach (XmlElement locationNode in locationNodes)
            {
                var oldGuidAttr = locationNode.GetAttribute(LocationGuidAttribute);
                if (!Guid.TryParse(oldGuidAttr, out var oldGuid))
                {
                    oldGuid = Guid.NewGuid();
                }
                var newGuid = Guid.NewGuid();
                guidMap[oldGuid] = newGuid;

                var location = new Location
                {
                    ElectionGuid = electionGuid,
                    LocationGuid = newGuid,
                    Name = locationNode.GetAttribute("Name") ?? "",
                    ContactInfo = locationNode.GetAttribute("ContactInfo"),
                    Long = locationNode.GetAttribute("Long"),
                    Lat = locationNode.GetAttribute("Lat"),
                    LocationTallyStatus = Enum.TryParse<LocationTallyStatus>(locationNode.GetAttribute("TallyStatus"), out var lts2)
                        ? lts2
                        : LocationTallyStatus.NotStarted,
                    SortOrder = ParseInt(locationNode.GetAttribute("SortOrder")),
                    BallotsCollected = ParseInt(locationNode.GetAttribute("BallotsCollected")),
                    LocationTypeCode = locationNode.GetAttribute("LocationTypeCode") ?? LocationType.Manual.ToString()
                };
                _context.Locations.Add(location);
            }
        }
    }

    private void ImportPeopleFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid, Dictionary<Guid, Guid> guidMap)
    {
        var personNodes = root.SelectNodes("t:person", nsm);
        _importRowNumbers = new Dictionary<Guid, int>();
        var rowNumber = 1;
        if (personNodes != null)
        {
            foreach (XmlElement personNode in personNodes)
            {
                var personGuidAttribute = personNode.GetAttribute(PersonGuidAttribute);
                if (!Guid.TryParse(personGuidAttribute, out var oldGuid))
                {
                    oldGuid = Guid.NewGuid();
                }
                var newGuid = Guid.NewGuid();
                guidMap[oldGuid] = newGuid;
                _importRowNumbers[newGuid] = rowNumber++;

                var person = new Person
                {
                    ElectionGuid = electionGuid,
                    PersonGuid = newGuid,
                    LastName = personNode.GetAttribute("LastName") ?? "",
                    FirstName = personNode.GetAttribute("FirstName"),
                    OtherLastNames = personNode.GetAttribute("OtherLastNames"),
                    OtherNames = personNode.GetAttribute("OtherNames"),
                    OtherInfo = personNode.GetAttribute("OtherInfo"),
                    Area = personNode.GetAttribute("Area"),
                    BahaiId = personNode.GetAttribute("BahaiId"),
                    CombinedInfo = personNode.GetAttribute("CombinedInfo"),
                    CombinedSoundCodes = personNode.GetAttribute("CombinedSoundCodes"),
                    CombinedInfoAtStart = personNode.GetAttribute("CombinedInfoAtStart"),
                    // XML omits these when true; match CSV people import defaults for eligible people.
                    CanVote = ParseBool(personNode.GetAttribute("CanVote")) ?? true,
                    CanReceiveVotes = ParseBool(personNode.GetAttribute("CanReceiveVotes")) ?? true,
                    IneligibleReasonCode = IneligibleReasonEnum.ResolveToCode(
                        ParseGuid(personNode.GetAttribute("IneligibleReasonGuid"))),
                    RegistrationTime = ParseDateTime(personNode.GetAttribute("RegistrationTime")),
                    VotingLocationGuid = guidMap.ContainsKey(ParseGuid(personNode.GetAttribute("VotingLocationGuid")) ?? Guid.Empty)
                        ? guidMap[ParseGuid(personNode.GetAttribute("VotingLocationGuid")) ?? Guid.Empty]
                        : null,
                    VotingMethod = personNode.GetAttribute("VotingMethod"),
                    EnvNum = ParseInt(personNode.GetAttribute("EnvNum")),
                    Teller1 = personNode.GetAttribute("TellerAtKeyboard"),
                    Teller2 = personNode.GetAttribute("TellerAssisting"),
                    Email = personNode.GetAttribute("Email"),
                    Phone = personNode.GetAttribute("Phone"),
                    HasOnlineBallot = ParseBool(personNode.GetAttribute("HasOnlineBallot")),
                    Flags = personNode.GetAttribute("Flags"),
                    UnitName = personNode.GetAttribute("UnitName"),
                    KioskCode = personNode.GetAttribute("KioskCode"),
                    RegistrationHistory = personNode.GetAttribute("RegistrationHistory"),
                    RowVersion = new byte[8]
                };
                _context.People.Add(person);
            }
        }
    }

    private void ImportVotesFromXml(Guid ballotGuid, XmlNodeList voteNodes, Dictionary<Guid, Guid> guidMap)
    {
        if (voteNodes != null)
        {
            var position = 1;
            foreach (XmlElement voteNode in voteNodes)
            {
                var vote = new Vote
                {
                    BallotGuid = ballotGuid,
                    PositionOnBallot = position++,
                    PersonGuid = guidMap.ContainsKey(ParseGuid(voteNode.GetAttribute(PersonGuidAttribute)) ?? Guid.Empty)
                        ? guidMap[ParseGuid(voteNode.GetAttribute(PersonGuidAttribute)) ?? Guid.Empty]
                        : null,
                    VoteStatus = Enum.Parse<VoteStatus>(voteNode.GetAttribute("StatusCode") ?? "Ok"),
                    IneligibleReasonCode = IneligibleReasonEnum.ResolveToCode(
                        voteNode.GetAttribute("InvalidReasonGuid")),
                    SingleNameElectionCount = ParseInt(voteNode.GetAttribute("SingleNameElectionCount")),
                    RowVersion = new byte[8]
                };
                _context.Votes.Add(vote);
            }
        }
    }

    private void ImportBallotFromXml(XmlElement ballotNode, Guid locationGuid, XmlNamespaceManager nsm, Dictionary<Guid, Guid> guidMap)
    {
        var ballotGuid = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var ballot = new Ballot
        {
            BallotGuid = ballotGuid,
            LocationGuid = locationGuid,
            StatusCode = BallotStatusEnum.ParseCode(ballotNode.GetAttribute("StatusCode")) ?? BallotStatus.Ok,
            ComputerCode = ballotNode.GetAttribute("ComputerCode"),
            BallotNumAtComputer = ParseInt(ballotNode.GetAttribute("BallotNumAtComputer")) ?? 0,
            Teller1 = ballotNode.GetAttribute("TellerAtKeyboard"),
            Teller2 = ballotNode.GetAttribute("TellerAssisting"),
            DateCreated = now,
            DateUpdated = now,
            RowVersion = new byte[8]
        };
        _context.Ballots.Add(ballot);

        var voteNodes = ballotNode.SelectNodes("t:vote", nsm);
        ImportVotesFromXml(ballotGuid, voteNodes!, guidMap);
    }

    private void ImportBallotsForLocationFromXml(XmlElement locationNode, XmlNamespaceManager nsm, Dictionary<Guid, Guid> guidMap)
    {
        var attr = locationNode.GetAttribute(LocationGuidAttribute);
        if (string.IsNullOrWhiteSpace(attr))
        {
            throw new InvalidOperationException($"Missing required '{LocationGuidAttribute}' attribute on location node for ballot loading");
        }
        var oldLocationGuid = Guid.Parse(attr);
        if (!guidMap.ContainsKey(oldLocationGuid))
        {
            throw new InvalidOperationException($"Location GUID {oldLocationGuid} not found in map for ballot loading");
        }
        var locationGuid = guidMap[oldLocationGuid];
        var ballotNodes = locationNode.SelectNodes("t:ballot", nsm);

        if (ballotNodes != null)
        {
            foreach (XmlElement ballotNode in ballotNodes)
            {
                ImportBallotFromXml(ballotNode, locationGuid, nsm, guidMap);
            }
        }
    }

    private void ImportBallotsAndVotesFromXml(XmlNodeList locationNodes, XmlNamespaceManager nsm, Dictionary<Guid, Guid> guidMap)
    {
        foreach (XmlElement locationNode in locationNodes)
        {
            ImportBallotsForLocationFromXml(locationNode, nsm, guidMap);
        }
    }

    private void ImportResultsFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid, Dictionary<Guid, Guid> guidMap)
    {
        // Load result summaries
        var resultSummaryNodes = root.SelectNodes("t:resultSummary", nsm);
        if (resultSummaryNodes != null)
        {
            foreach (XmlElement rsNode in resultSummaryNodes)
            {
                var resultSummary = new ResultSummary
                {
                    ElectionGuid = electionGuid,
                    ResultType = rsNode.GetAttribute("ResultType") ?? "M",
                    NumVoters = ParseInt(rsNode.GetAttribute("NumVoters")),
                    NumEligibleToVote = ParseInt(rsNode.GetAttribute("NumEligibleToVote")),
                    BallotsReceived = ParseInt(rsNode.GetAttribute("NumBallotsEntered")) ?? ParseInt(rsNode.GetAttribute("BallotsReceived")),
                    InPersonBallots = ParseInt(rsNode.GetAttribute("EnvelopesInPerson")) ?? ParseInt(rsNode.GetAttribute("InPersonBallots")),
                    DroppedOffBallots = ParseInt(rsNode.GetAttribute("EnvelopesDroppedOff")) ?? ParseInt(rsNode.GetAttribute("DroppedOffBallots")),
                    MailedInBallots = ParseInt(rsNode.GetAttribute("EnvelopesMailedIn")) ?? ParseInt(rsNode.GetAttribute("MailedInBallots")),
                    CalledInBallots = ParseInt(rsNode.GetAttribute("EnvelopesCalledIn")) ?? ParseInt(rsNode.GetAttribute("CalledInBallots")),
                    OnlineBallots = ParseInt(rsNode.GetAttribute("EnvelopesOnline")) ?? ParseInt(rsNode.GetAttribute("OnlineBallots")),
                    ImportedBallots = ParseInt(rsNode.GetAttribute("EnvelopesImported")) ?? ParseInt(rsNode.GetAttribute("ImportedBallots")),
                    Custom1Ballots = ParseInt(rsNode.GetAttribute("EnvelopesCustom1")) ?? ParseInt(rsNode.GetAttribute("Custom1Ballots")),
                    Custom2Ballots = ParseInt(rsNode.GetAttribute("EnvelopesCustom2")) ?? ParseInt(rsNode.GetAttribute("Custom2Ballots")),
                    Custom3Ballots = ParseInt(rsNode.GetAttribute("EnvelopesCustom3")) ?? ParseInt(rsNode.GetAttribute("Custom3Ballots")),
                    BallotsNeedingReview = ParseInt(rsNode.GetAttribute("BallotsNeedingReview")),
                    SpoiledBallots = ParseInt(rsNode.GetAttribute("SpoiledBallots")),
                    SpoiledVotes = ParseInt(rsNode.GetAttribute("SpoiledVotes")),
                    TotalVotes = ParseInt(rsNode.GetAttribute("TotalVotes")),
                    UseOnReports = ParseBool(rsNode.GetAttribute("UseOnReports")),

                    SpoiledManualBallots = ParseInt(rsNode.GetAttribute("SpoiledManualBallots"))
                };
                _context.ResultSummaries.Add(resultSummary);
            }
        }

        // Load results
        var resultNodes = root.SelectNodes("t:result", nsm);
        if (resultNodes != null)
        {
            foreach (XmlElement rNode in resultNodes)
            {
                var result = new Result
                {
                    ElectionGuid = electionGuid,
                    PersonGuid = guidMap[ParseGuid(rNode.GetAttribute(PersonGuidAttribute)) ?? Guid.Empty],
                    VoteCount = ParseInt(rNode.GetAttribute("VoteCount")),
                    Rank = ParseInt(rNode.GetAttribute("Rank")) ?? 0,
                    Section = rNode.GetAttribute("Section") ?? "T",
                    IsTied = ParseBool(rNode.GetAttribute("IsTied")),
                    IsTieResolved = ParseBool(rNode.GetAttribute("IsTieResolved")),
                    TieBreakGroup = ParseInt(rNode.GetAttribute("TieBreakGroup")),
                    CloseToPrev = ParseBool(rNode.GetAttribute("CloseToPrev")),
                    CloseToNext = ParseBool(rNode.GetAttribute("CloseToNext")),
                    RankInExtra = ParseInt(rNode.GetAttribute("RankInExtra")),
                    TieBreakRequired = ParseBool(rNode.GetAttribute("TieBreakRequired")),
                    TieBreakCount = ParseInt(rNode.GetAttribute("TieBreakCount")),
                    ForceShowInOther = ParseBool(rNode.GetAttribute("ForceShowInOther"))
                };
                _context.Results.Add(result);
            }
        }

        // Load result ties
        var resultTieNodes = root.SelectNodes("t:resultTie", nsm);
        if (resultTieNodes != null)
        {
            foreach (XmlElement rtNode in resultTieNodes)
            {
                var resultTie = new ResultTie
                {
                    ElectionGuid = electionGuid,
                    TieBreakGroup = ParseInt(rtNode.GetAttribute("TieBreakGroup")) ?? 0,
                    NumInTie = ParseInt(rtNode.GetAttribute("NumInTie")) ?? 0,
                    IsResolved = ParseBool(rtNode.GetAttribute("IsResolved")),
                    TieBreakRequired = ParseBool(rtNode.GetAttribute("TieBreakRequired")),
                    NumToElect = ParseInt(rtNode.GetAttribute("NumToElect")) ?? 0
                };
                _context.ResultTies.Add(resultTie);
            }
        }
    }

    private void ImportOnlineVotingInfoFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid, Dictionary<Guid, Guid> guidMap)
    {
        var oviNodes = root.SelectNodes("t:onlineVotingInfo", nsm);
        if (oviNodes != null)
        {
            foreach (XmlElement oviNode in oviNodes)
            {
                var ovi = new OnlineVotingInfo
                {
                    ElectionGuid = electionGuid,
                    PersonGuid = guidMap[ParseGuid(oviNode.GetAttribute(PersonGuidAttribute)) ?? Guid.Empty],
                    WhenBallotCreated = ParseDateTime(oviNode.GetAttribute("WhenBallotCreated")),
                    Status = oviNode.GetAttribute("Status") ?? "",
                    WhenStatus = ParseDateTime(oviNode.GetAttribute("WhenStatus")),
                    ListPool = oviNode.GetAttribute("ListPool"),
                    PoolLocked = ParseBool(oviNode.GetAttribute("PoolLocked")),
                    HistoryStatus = oviNode.GetAttribute("HistoryStatus"),
                    NotifiedAboutOpening = ParseBool(oviNode.GetAttribute("NotifiedAboutOpening"))
                };
                _context.OnlineVotingInfos.Add(ovi);
            }
        }
    }

    private void ImportLogsFromXml(XmlElement root, XmlNamespaceManager nsm, Guid electionGuid, Dictionary<Guid, Guid> guidMap)
    {
        var logNodes = root.SelectNodes("t:log", nsm);
        if (logNodes != null)
        {
            foreach (XmlElement logNode in logNodes)
            {
                var locationGuidRaw = ParseGuid(logNode.GetAttribute(LocationGuidAttribute));
                Guid? locationGuid = locationGuidRaw.HasValue && guidMap.ContainsKey(locationGuidRaw.Value)
                    ? guidMap[locationGuidRaw.Value]
                    : null;
                var computerCode = logNode.GetAttribute("ComputerCode");
                var metadata = new Dictionary<string, string>();
                if (locationGuid.HasValue)
                {
                    metadata["locationGuid"] = locationGuid.Value.ToString();
                }

                if (!string.IsNullOrWhiteSpace(computerCode))
                {
                    metadata["computerCode"] = computerCode;
                }

                var log = new SecurityAuditLog
                {
                    ElectionGuid = electionGuid,
                    OnlineVoterId = string.IsNullOrWhiteSpace(logNode.GetAttribute("VoterId"))
                        ? null
                        : logNode.GetAttribute("VoterId"),
                    Details = logNode.GetAttribute("Details"),
                    Timestamp = ParseDateTime(logNode.GetAttribute("AsOf")) ?? DateTimeOffset.UtcNow,
                    EventType = SecurityEventType.OperationalActivity,
                    Severity = SecurityEventSeverity.Info,
                    MetadataJson = metadata.Count > 0
                        ? System.Text.Json.JsonSerializer.Serialize(metadata)
                        : null
                };
                _context.SecurityAuditLogs.Add(log);
            }
        }
    }

    // Job 2: Import from TallyJv3-Export.xsd format
    public Task<ElectionDto> ImportTallyJv3ElectionAsync(Stream xmlStream, Guid? userId = null)
    {
        return _context.Database.CreateExecutionStrategy().ExecuteAsync(() =>
        {
            // Drop Added rows from a failed attempt before this retry inserts them again.
            _context.ChangeTracker.Clear();
            StreamRewind.RewindIfSeekable(xmlStream);
            return ImportTallyJv3ElectionCoreAsync(xmlStream, userId);
        });
    }

    private async Task<ElectionDto> ImportTallyJv3ElectionCoreAsync(Stream xmlStream, Guid? userId = null)
    {
        using var transaction = await _context.Database.BeginTransactionAsync();
        try
        {
            await ReportStatusAsync(userId, "Reading TallyJ v3 package…", isTemporary: true);
            var xmlDoc = await ValidateAndLoadTallyJv3XmlDocumentAsync(xmlStream);
            await ReportStatusAsync(userId, "Package validated (TallyJ v3 XML)");

            // Parse and create new election
            var root = xmlDoc.DocumentElement!;
            var nsm = new XmlNamespaceManager(xmlDoc.NameTable);
            nsm.AddNamespace("t", "urn:tallyj.bahai:v2");

            var (election, guidMap) = CreateElectionFromXml(root, nsm);
            var packageHadOnlineVoting = election.UseOnlineVoting;
            if (await OwnerAccountGate.BlocksOnlineVotingAsync(_context, userId))
            {
                OwnerAccountGate.ClearOnlineVoting(election);
            }

            if (OnlineVotingImport.TurnOffWhenHostDoesNotOffer(
                    election,
                    _onlineVotingHost,
                    packageHadOnlineVoting))
            {
                _context.SecurityAuditLogs.Add(new SecurityAuditLog
                {
                    ElectionGuid = election.ElectionGuid,
                    Timestamp = DateTimeOffset.UtcNow,
                    EventType = SecurityEventType.OperationalActivity,
                    Severity = SecurityEventSeverity.Info,
                    Details = OnlineVotingImport.HostDoesNotOfferNote
                });
                await ReportStatusAsync(userId, OnlineVotingImport.HostDoesNotOfferNote);
            }

            _context.Elections.Add(election);
            await ReportStatusAsync(userId, $"Creating election \"{election.Name}\"…");

            ImportTellersFromXml(root, nsm, election.ElectionGuid);
            await ReportStatusAsync(userId, "Imported tellers");

            ImportLocationsFromXml(root, nsm, election.ElectionGuid, guidMap);
            await ReportStatusAsync(userId, "Imported locations");

            ImportPeopleFromXml(root, nsm, election.ElectionGuid, guidMap);
            await ReportStatusAsync(userId, "Imported people");

            var locationNodes = root.SelectNodes("t:location", nsm);
            ImportBallotsAndVotesFromXml(locationNodes!, nsm, guidMap);
            await ReportStatusAsync(userId, "Imported ballots and votes");

            ImportResultsFromXml(root, nsm, election.ElectionGuid, guidMap);
            await ReportStatusAsync(userId, "Imported results");

            ImportOnlineVotingInfoFromXml(root, nsm, election.ElectionGuid, guidMap);
            ImportLogsFromXml(root, nsm, election.ElectionGuid, guidMap);

            await ReportStatusAsync(userId, "Saving to database…", isTemporary: true);
            await _context.SaveChangesAsync();
            if (_voterContactReviewer != null)
            {
                await _voterContactReviewer.ReviewElectionAsync(election.ElectionGuid, _importRowNumbers);
            }

            if (userId.HasValue)
            {
                await AssociateUserWithElectionAsync(election.ElectionGuid, userId.Value);
            }

            await transaction.CommitAsync();
            await ReportStatusAsync(userId, "Election package loaded successfully");

            return await _electionService.GetElectionByGuidAsync(election.ElectionGuid) ?? throw new InvalidOperationException("Failed to create election");
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            await ReportStatusAsync(userId, $"Import failed: {ex.Message}");
            throw new InvalidOperationException($"Import failed: {ex.Message}", ex);
        }
    }
}