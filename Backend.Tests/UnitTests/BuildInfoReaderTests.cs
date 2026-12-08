using Backend.Services;

namespace Backend.Tests.UnitTests;

public class BuildInfoReaderTests
{
    [Fact]
    public void Read_MergesFrontendBuildNumber_AndIgnoresExtraFields()
    {
        var dir = Directory.CreateTempSubdirectory("tallyj-buildinfo-");
        try
        {
            var wwwroot = Directory.CreateDirectory(Path.Combine(dir.FullName, "wwwroot"));
            File.WriteAllText(
                Path.Combine(dir.FullName, "version.json"),
                """{"version":"4.0.5","buildDate":"2026-06-29","connectionString":"secret"}""");
            File.WriteAllText(
                Path.Combine(dir.FullName, "build-info.json"),
                """
                {
                  "commit": "abc123def",
                  "buildTime": "2026-12-08T05:05:00.000Z",
                  "backendBuildNumber": "20261208.3",
                  "frontendBuildNumber": "unknown",
                  "jwtKey": "secret"
                }
                """);
            File.WriteAllText(
                Path.Combine(wwwroot.FullName, "build-info.json"),
                """
                {
                  "commit": "abc123def",
                  "buildTime": "2026-12-08T05:06:00.000Z",
                  "backendBuildNumber": "unknown",
                  "frontendBuildNumber": "20261208.4"
                }
                """);

            var info = BuildInfoReader.Read(
                Path.Combine(dir.FullName, "version.json"),
                Path.Combine(dir.FullName, "build-info.json"),
                Path.Combine(wwwroot.FullName, "build-info.json"));

            Assert.Equal("4.0.5", info.Version);
            Assert.Equal("abc123def", info.Commit);
            Assert.Equal("2026-12-08T05:05:00.000Z", info.BuildTime);
            Assert.Equal("20261208.3", info.BackendBuildNumber);
            Assert.Equal("20261208.4", info.FrontendBuildNumber);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Read_MissingFiles_AreUnknown()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "missing.json");
        var info = BuildInfoReader.Read(missing, missing, missing);

        Assert.Equal(BuildInfoReader.Unknown, info.Version);
        Assert.Equal(BuildInfoReader.Unknown, info.Commit);
        Assert.Equal(BuildInfoReader.Unknown, info.BuildTime);
        Assert.Equal(BuildInfoReader.Unknown, info.BackendBuildNumber);
        Assert.Equal(BuildInfoReader.Unknown, info.FrontendBuildNumber);
    }
}
