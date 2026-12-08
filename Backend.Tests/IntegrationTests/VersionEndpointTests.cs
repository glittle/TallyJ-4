using System.Net;
using System.Text.Json;
using Backend.Services;

namespace Backend.Tests.IntegrationTests;

public class VersionEndpointTests : IntegrationTestBase
{
    public VersionEndpointTests(CustomWebApplicationFactory factory) : base(factory)
    {
    }

    [Fact]
    public async Task GetVersion_IsAnonymous_AndReturnsBuildIdentityOnly()
    {
        var response = await Client.GetAsync("/api/version");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(CustomWebApplicationFactory.TwilioAuthToken, body);
        Assert.DoesNotContain("ThisIsATestKeyThatIsAtLeast32CharactersLongForJWT", body);

        using var json = JsonDocument.Parse(body);
        Assert.True(json.RootElement.GetProperty("success").GetBoolean());
        var data = json.RootElement.GetProperty("data");
        Assert.Equal(
            ["backendBuildNumber", "buildTime", "commit", "frontendBuildNumber", "version"],
            data.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());

        Assert.Equal(ReadRepoVersion(), data.GetProperty("version").GetString());
        Assert.Equal(BuildInfoReader.Unknown, data.GetProperty("commit").GetString());
        Assert.Equal(BuildInfoReader.Unknown, data.GetProperty("buildTime").GetString());
        Assert.Equal(BuildInfoReader.Unknown, data.GetProperty("backendBuildNumber").GetString());
        Assert.Equal(BuildInfoReader.Unknown, data.GetProperty("frontendBuildNumber").GetString());
    }

    private static string ReadRepoVersion()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var versionPath = Path.Combine(dir.FullName, "version.json");
            var project = Path.Combine(dir.FullName, "backend", "Backend.csproj");
            if (File.Exists(versionPath) && File.Exists(project))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(versionPath));
                return document.RootElement.GetProperty("version").GetString()
                    ?? throw new InvalidOperationException("version.json has no version.");
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("version.json");
    }
}
