using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Localization;
using Moq;
using Backend.DTOs.Reports;
using Backend.Entities;
using Backend.Helpers;
using Backend.Services;

namespace Backend.Tests.UnitTests;

public class ReportDownloadAllTests : ServiceTestBase
{
    private readonly ReportService _service;
    private readonly Guid _electionGuid = Guid.NewGuid();

    public ReportDownloadAllTests()
    {
        var localizer = new Mock<IStringLocalizer<ReportService>>();
        localizer
            .Setup(l => l[LocationDisplayHelper.TypeOnlineKey])
            .Returns(new LocalizedString(LocationDisplayHelper.TypeOnlineKey, "Online"));
        _service = new ReportService(Context, localizer.Object);
    }

    [Fact]
    public async Task GetAllReportsZip_ContainsCsvForEachAvailableReport()
    {
        SeedElection();
        Context.Locations.Add(new Location
        {
            ElectionGuid = _electionGuid,
            LocationGuid = Guid.NewGuid(),
            Name = "Hall"
        });
        Context.People.Add(new Person
        {
            ElectionGuid = _electionGuid,
            PersonGuid = Guid.NewGuid(),
            LastName = "Youth",
            FirstName = "Pat",
            CanVote = true,
            CanReceiveVotes = false,
            IneligibleReasonCode = Backend.Enumerations.IneligibleReasonEnum.V01_YouthAged181920.Code,
            VotingMethod = "I",
            Area = "North",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var available = await _service.GetAvailableReportsAsync(_electionGuid);
        var (zipBytes, fileName) = await _service.GetAllReportsZipAsync(_electionGuid);

        Assert.EndsWith("-reports.zip", fileName);
        Assert.Contains("CountCheck", fileName);

        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.Name).ToHashSet();
        foreach (var report in available)
        {
            Assert.Contains($"{report.Code}.csv", names);
        }

        var byArea = zip.GetEntry("VotersByArea.csv");
        Assert.NotNull(byArea);
        using var reader = new StreamReader(byArea!.Open(), Encoding.UTF8);
        var csv = await reader.ReadToEndAsync();
        Assert.Contains("18+", csv);
        Assert.Contains("18-21", csv);
        Assert.Contains("Imported", csv);
    }

    [Fact]
    public async Task GetAllReportsZip_VotersByAreaCsv_IncludesNamedCustomMethodColumn()
    {
        SeedElection(customMethods: "Special1|Special2");
        Context.Locations.Add(new Location
        {
            ElectionGuid = _electionGuid,
            LocationGuid = Guid.NewGuid(),
            Name = "Hall"
        });
        Context.People.Add(new Person
        {
            ElectionGuid = _electionGuid,
            PersonGuid = Guid.NewGuid(),
            LastName = "Custom",
            FirstName = "One",
            CanVote = true,
            VotingMethod = "1",
            Area = "North",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var (zipBytes, _) = await _service.GetAllReportsZipAsync(_electionGuid);
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var byArea = zip.GetEntry("VotersByArea.csv");
        Assert.NotNull(byArea);
        using var reader = new StreamReader(byArea!.Open(), Encoding.UTF8);
        var csv = await reader.ReadToEndAsync();

        Assert.Contains("Special1", csv);
        Assert.Contains("Special2", csv);
        var headerLine = csv.Split('\n').First(line => line.StartsWith("Area,"));
        Assert.Contains("Called In,Special1,Special2,Kiosk", headerLine);
        Assert.DoesNotContain(",Online", headerLine);
    }

    [Fact]
    public void WriteVotersByLocationCsv_IncludesNamedCustomMethodColumn()
    {
        using var writer = new StringWriter();
        ReportCsvFormatter.Write(
            writer,
            "VotersByLocation",
            "Voting Method by Venue",
            new VotersByLocationReportDto
            {
                ElectionName = "CountCheck",
                Custom1Name = "Special1",
                Locations = [],
                Total = new LocationRowDto { LocationName = "Total", Custom1 = 2 }
            });

        var csv = writer.ToString();
        Assert.Contains("Special1", csv);
        Assert.Contains("Called In,Special1,Online", csv);
        Assert.Contains("2", csv);
    }

    [Fact]
    public void WriteMainCsv_UnresolvedTie_WritesTieBreakRequired()
    {
        using var writer = new StringWriter();
        ReportCsvFormatter.Write(
            writer,
            "Main",
            "Main Report",
            new MainReportDto
            {
                ElectionName = "Ties",
                HasTies = true,
                Elected =
                [
                    new ElectedPersonDto
                    {
                        Rank = "1",
                        Name = "Best",
                        VoteCountDisplay = "10",
                        Section = "E"
                    }
                ]
            });

        Assert.Contains("Tie-break Required", writer.ToString());
    }

    [Fact]
    public void WriteMainCsv_ResolvedCount_OmitsTieBreakRequired()
    {
        using var writer = new StringWriter();
        ReportCsvFormatter.Write(
            writer,
            "Main",
            "Main Report",
            new MainReportDto
            {
                ElectionName = "Ties",
                HasTies = false,
                Elected =
                [
                    new ElectedPersonDto
                    {
                        Rank = "1",
                        Name = "Best",
                        VoteCountDisplay = "10 / 5",
                        Section = "E"
                    }
                ]
            });

        var csv = writer.ToString();
        Assert.DoesNotContain("Tie-break Required", csv);
        Assert.Contains("10 / 5", csv);
    }

    [Fact]
    public void WriteVotesByNumCsv_UnresolvedTie_WritesTieBreakRequired()
    {
        using var writer = new StringWriter();
        ReportCsvFormatter.Write(
            writer,
            "VotesByNum",
            "Votes by number",
            new VotesByNumDto
            {
                ElectionName = "Ties",
                People =
                [
                    new VotePersonDto
                    {
                        PersonName = "Best",
                        VoteCount = 10,
                        TieBreakRequired = true,
                        Section = "E"
                    }
                ]
            });

        Assert.Contains("Tie-break Required", writer.ToString());
    }

    [Fact]
    public void WriteVotesByNameCsv_ResolvedCount_OmitsTieBreakRequired()
    {
        using var writer = new StringWriter();
        ReportCsvFormatter.Write(
            writer,
            "VotesByName",
            "Votes by name",
            new VotesByNameDto
            {
                ElectionName = "Ties",
                People =
                [
                    new VotePersonDto
                    {
                        PersonName = "Best",
                        VoteCount = 10,
                        TieBreakCount = 5,
                        TieBreakRequired = false,
                        Section = "E"
                    }
                ]
            });

        var csv = writer.ToString();
        Assert.DoesNotContain("Tie-break Required", csv);
        Assert.Contains("5", csv);
    }

    [Fact]
    public async Task GetAllReportsZip_SingleLocation_BallotsSummaryOmitsLocationColumn()
    {
        SeedElection();
        var locationGuid = Guid.NewGuid();
        Context.Locations.Add(new Location
        {
            ElectionGuid = _electionGuid,
            LocationGuid = locationGuid,
            Name = "Main Hall"
        });
        Context.Ballots.Add(new Ballot
        {
            LocationGuid = locationGuid,
            BallotGuid = Guid.NewGuid(),
            StatusCode = Backend.Enumerations.BallotStatus.Ok,
            ComputerCode = "A",
            BallotNumAtComputer = 1,
            BallotCode = "A1",
            Teller1 = "Alice",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var csv = await ReadZipEntryAsync("BallotsSummary.csv");

        Assert.Contains("Ballot,Status,Spoiled votes,Teller 1,Teller 2", csv);
        Assert.DoesNotContain("Location", csv);
        Assert.DoesNotContain("Main Hall", csv);
        Assert.Contains("A1,Ok,0,Alice,", csv);
    }

    [Fact]
    public async Task GetAllReportsZip_MultipleLocations_BallotsSummaryIncludesLocation()
    {
        SeedElection();
        var mainGuid = Guid.NewGuid();
        Context.Locations.Add(new Location
        {
            ElectionGuid = _electionGuid,
            LocationGuid = mainGuid,
            Name = "Main Hall"
        });
        Context.Locations.Add(new Location
        {
            ElectionGuid = _electionGuid,
            LocationGuid = Guid.NewGuid(),
            Name = "Side Hall"
        });
        Context.Ballots.Add(new Ballot
        {
            LocationGuid = mainGuid,
            BallotGuid = Guid.NewGuid(),
            StatusCode = Backend.Enumerations.BallotStatus.Ok,
            ComputerCode = "A",
            BallotNumAtComputer = 1,
            BallotCode = "A1",
            Teller1 = "Alice",
            RowVersion = new byte[8]
        });
        await Context.SaveChangesAsync();

        var csv = await ReadZipEntryAsync("BallotsSummary.csv");

        Assert.Contains("Ballot,Location,Status,Spoiled votes,Teller 1,Teller 2", csv);
        Assert.Contains("A1,Main Hall,Ok,0,Alice,", csv);
    }

    [Fact]
    public async Task GetReportByCode_Unknown_Throws()
    {
        SeedElection();
        await Context.SaveChangesAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _service.GetReportByCodeAsync(_electionGuid, "NotAReport"));
    }

    private async Task<string> ReadZipEntryAsync(string entryName)
    {
        var (zipBytes, _) = await _service.GetAllReportsZipAsync(_electionGuid);
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        var entry = zip.GetEntry(entryName);
        Assert.NotNull(entry);
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return await reader.ReadToEndAsync();
    }

    private void SeedElection(string? customMethods = null)
    {
        Context.Elections.Add(new Election
        {
            ElectionGuid = _electionGuid,
            Name = "CountCheck",
            ElectionType = "LSA",
            NumberToElect = 3,
            VotingMethods = "P,IM",
            CustomMethods = customMethods,
            RowVersion = new byte[8]
        });
    }
}
