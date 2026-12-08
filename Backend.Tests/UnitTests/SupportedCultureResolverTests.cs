using System.Globalization;
using Backend.Localization;

namespace Backend.Tests.UnitTests;

public class SupportedCultureResolverTests
{
    [Fact]
    public void Resolve_EmptyConfig_UsesCultureFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "tallyj-cultures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "en"));
        Directory.CreateDirectory(Path.Combine(root, "fa"));
        Directory.CreateDirectory(Path.Combine(root, "bundled"));

        try
        {
            var cultures = SupportedCultureResolver.Resolve([], root, "en");
            var names = cultures.Select(culture => culture.TwoLetterISOLanguageName).ToArray();

            Assert.Equal(new[] { "en", "fa" }, names);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_ConfiguredList_IsNotReplacedByFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "tallyj-cultures-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "fa"));

        try
        {
            var cultures = SupportedCultureResolver.Resolve(["de"], root, "en");

            Assert.Equal("de", cultures.Single().TwoLetterISOLanguageName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Resolve_MissingCatalog_UsesDefaultCulture()
    {
        var cultures = SupportedCultureResolver.Resolve(
            [],
            Path.Combine(Path.GetTempPath(), "tallyj-missing-catalog-" + Guid.NewGuid().ToString("N")),
            "en");

        Assert.Equal("en", cultures.Single().TwoLetterISOLanguageName);
    }
}
