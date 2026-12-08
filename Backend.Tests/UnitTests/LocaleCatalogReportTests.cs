using System.Globalization;
using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Backend.Context;
using Backend.Entities;
using Backend.Enumerations;
using Backend.Localization;
using Backend.Services;

namespace Backend.Tests.UnitTests;

/// <summary>
/// Report and export strings come from the real JSON catalog, not a localizer mock.
/// </summary>
public class LocaleCatalogReportTests : ServiceTestBase
{
    [Fact]
    public async Task ReportsAndExports_English_UseWordsNotKeys()
    {
        using var catalog = Catalog.Open(new CultureInfo("en"));
        var electionGuid = await SeedElectionAsync();
        var reports = new ReportService(Context, catalog.ReportLocalizer);
        var tally = catalog.CreateTally(Context);
        var exports = new ReportExportService(tally, new Mock<ILogger<ReportExportService>>().Object);

        var all = await reports.GetBallotsReportAsync(electionGuid);
        var online = await reports.GetBallotsReportAsync(electionGuid, "Online");
        var summary = await reports.GetBallotsSummaryAsync(electionGuid);
        var byVenue = await reports.GetVotersByLocationAsync(electionGuid);
        var electionReport = await tally.GetElectionReportAsync(electionGuid);
        var csv = Encoding.UTF8.GetString(await exports.GenerateCsvReportAsync(electionGuid));
        var xlsx = SheetText(await exports.GenerateExcelReportAsync(electionGuid));
        var (zipBytes, _) = await reports.GetAllReportsZipAsync(electionGuid);
        var mainCsv = await ReadZipEntryAsync(zipBytes, "Main.csv");
        var votesCsv = await ReadZipEntryAsync(zipBytes, "VotesByNum.csv");

        Assert.Contains("Online", all.Ballots.Select(ballot => ballot.Location));
        Assert.Contains("Imported", all.Ballots.Select(ballot => ballot.Location));
        Assert.Equal("Online", online.Ballots.Single().Location);
        Assert.Contains("Online", summary.Ballots.Select(ballot => ballot.Location));
        Assert.Contains("Imported", summary.Ballots.Select(ballot => ballot.Location));
        Assert.Contains("Online", byVenue.Locations.Select(row => row.LocationName));
        Assert.Contains("Imported", byVenue.Locations.Select(row => row.LocationName));
        Assert.DoesNotContain(all.Ballots, ballot => ballot.Location.Contains("locations.type", StringComparison.Ordinal));
        Assert.DoesNotContain(summary.Ballots, ballot => ballot.Location.Contains("locations.type", StringComparison.Ordinal));
        Assert.DoesNotContain(byVenue.Locations, row => row.LocationName.Contains("locations.type", StringComparison.Ordinal));

        Assert.Equal("Elected", electionReport.Elected.Single().Section);
        Assert.Equal("Extra", electionReport.Extra.Single().Section);
        Assert.Equal("Other", electionReport.Other.Single().Section);
        AssertSectionWords(csv, "Elected", "Extra", "Other");
        AssertSectionWords(xlsx, "Elected", "Extra", "Other");
        AssertSectionWords(mainCsv, "Elected", "Extra", "Other");
        AssertSectionWords(votesCsv, "Elected", "Extra", "Other");
    }

    [Fact]
    public async Task ReportsAndExports_AcceptLanguageFa_UsesPersianSectionText()
    {
        using var catalog = Catalog.Open(new CultureInfo("fa"));
        var electionGuid = await SeedElectionAsync();
        var reports = new ReportService(Context, catalog.ReportLocalizer);
        var tally = catalog.CreateTally(Context);
        var exports = new ReportExportService(tally, new Mock<ILogger<ReportExportService>>().Object);

        var byVenue = await reports.GetVotersByLocationAsync(electionGuid);
        var electionReport = await tally.GetElectionReportAsync(electionGuid);
        var csv = Encoding.UTF8.GetString(await exports.GenerateCsvReportAsync(electionGuid));
        var xlsx = SheetText(await exports.GenerateExcelReportAsync(electionGuid));
        var (zipBytes, _) = await reports.GetAllReportsZipAsync(electionGuid);
        var mainCsv = await ReadZipEntryAsync(zipBytes, "Main.csv");

        Assert.Equal("منتخب", electionReport.Elected.Single().Section);
        Assert.Equal("اضافی", electionReport.Extra.Single().Section);
        Assert.Equal("دیگر", electionReport.Other.Single().Section);
        AssertSectionWords(csv, "منتخب", "اضافی", "دیگر");
        AssertSectionWords(xlsx, "منتخب", "اضافی", "دیگر");
        AssertSectionWords(mainCsv, "منتخب", "اضافی", "دیگر");
        Assert.Contains("Online", byVenue.Locations.Select(row => row.LocationName));
        Assert.Contains("Imported", byVenue.Locations.Select(row => row.LocationName));
        Assert.DoesNotContain(byVenue.Locations, row => row.LocationName.Contains("locations.type", StringComparison.Ordinal));
    }

    private async Task<Guid> SeedElectionAsync()
    {
        var electionGuid = Guid.NewGuid();
        Context.Elections.Add(new Election
        {
            ElectionGuid = electionGuid,
            Name = "Catalog Election",
            ElectionType = "LSA",
            NumberToElect = 3,
            NumberExtra = 2,
            DateOfElection = new DateTime(2026, 4, 21, 0, 0, 0, DateTimeKind.Utc),
            RowVersion = new byte[8]
        });

        var hall = AddLocation(electionGuid, "Hall", LocationType.Manual);
        var online = AddLocation(electionGuid, "locations.typeOnline", LocationType.Online);
        var imported = AddLocation(electionGuid, "locations.typeImported", LocationType.Imported);
        AddBallot(hall);
        AddBallot(online);
        AddBallot(imported);

        var elected = AddPerson(electionGuid, "Elect");
        var extra = AddPerson(electionGuid, "Extra");
        var other = AddPerson(electionGuid, "Other");
        AddResult(electionGuid, elected, 1, "E");
        AddResult(electionGuid, extra, 2, "X");
        AddResult(electionGuid, other, 3, "O");
        await Context.SaveChangesAsync();
        return electionGuid;
    }

    private Location AddLocation(Guid electionGuid, string name, LocationType locationType)
    {
        var location = new Location
        {
            ElectionGuid = electionGuid,
            LocationGuid = Guid.NewGuid(),
            Name = name,
            LocationTypeCode = locationType.ToString()
        };
        Context.Locations.Add(location);
        return location;
    }

    private void AddBallot(Location location)
    {
        Context.Ballots.Add(new Ballot
        {
            LocationGuid = location.LocationGuid,
            BallotGuid = Guid.NewGuid(),
            StatusCode = BallotStatus.Ok,
            ComputerCode = "A",
            BallotNumAtComputer = 1,
            RowVersion = new byte[8]
        });
    }

    private Person AddPerson(Guid electionGuid, string lastName)
    {
        var person = new Person
        {
            ElectionGuid = electionGuid,
            PersonGuid = Guid.NewGuid(),
            LastName = lastName,
            FirstName = "Pat",
            CanVote = true,
            RowVersion = new byte[8]
        };
        Context.People.Add(person);
        return person;
    }

    private void AddResult(Guid electionGuid, Person person, int rank, string section)
    {
        Context.Results.Add(new Result
        {
            ElectionGuid = electionGuid,
            PersonGuid = person.PersonGuid,
            Rank = rank,
            VoteCount = 10 - rank,
            Section = section
        });
    }

    private static void AssertSectionWords(string text, string elected, string extra, string other)
    {
        Assert.Contains(elected, text);
        Assert.Contains(extra, text);
        Assert.Contains(other, text);
        Assert.DoesNotContain("tally.section.", text);
    }

    private static string SheetText(byte[] xlsx)
    {
        using var stream = new MemoryStream(xlsx);
        using var workbook = new XLWorkbook(stream);
        return string.Join(
            "\n",
            workbook.Worksheet("Elected People").CellsUsed().Select(cell => cell.GetString()));
    }

    private static async Task<string> ReadZipEntryAsync(byte[] zipBytes, string name)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var entry = zip.GetEntry(name);
        Assert.NotNull(entry);
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private sealed class Catalog : IDisposable
    {
        private readonly IMemoryCache _cache;

        private Catalog(
            IMemoryCache cache,
            IStringLocalizer<ReportService> reportLocalizer,
            IStringLocalizer<TallyService> tallyLocalizer)
        {
            _cache = cache;
            ReportLocalizer = reportLocalizer;
            TallyLocalizer = tallyLocalizer;
        }

        public IStringLocalizer<ReportService> ReportLocalizer { get; }
        public IStringLocalizer<TallyService> TallyLocalizer { get; }

        public static Catalog Open(CultureInfo culture)
        {
            var cache = new MemoryCache(new MemoryCacheOptions());
            var provider = new JsonLocalizationProvider(
                cache,
                Options.Create(new JsonLocalizationOptions
                {
                    ResourcesPath = RepoLocalesPath(),
                    DefaultCulture = "en"
                }),
                new Mock<ILogger<JsonLocalizationProvider>>().Object,
                applicationBaseDirectory: Path.Combine(Path.GetTempPath(), "tallyj-no-published-" + Guid.NewGuid().ToString("N")));

            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = culture;
            try
            {
                return new Catalog(
                    cache,
                    new JsonStringLocalizer<ReportService>(provider),
                    new JsonStringLocalizer<TallyService>(provider));
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        }

        public TallyService CreateTally(MainDbContext context)
        {
            var computers = new Mock<IComputerAssignmentService>();
            computers
                .Setup(service => service.GetActiveComputers(It.IsAny<Guid>()))
                .Returns(Array.Empty<Backend.DTOs.Computers.ActiveComputerDto>());
            var presence = new Mock<IOnlineVoterPresenceService>();
            presence.Setup(service => service.CountSessions(It.IsAny<Guid>())).Returns(0);

            return new TallyService(
                context,
                new Mock<ILogger<TallyService>>().Object,
                new Mock<ISignalRNotificationService>().Object,
                computers.Object,
                presence.Object,
                TallyLocalizer);
        }

        public void Dispose()
        {
            _cache.Dispose();
        }

        private static string RepoLocalesPath()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, "frontend", "src", "locales", "en", "tally.json");
                if (File.Exists(candidate))
                {
                    return Path.GetDirectoryName(Path.GetDirectoryName(candidate))!;
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("frontend/src/locales was not found from the test output.");
        }
    }
}
