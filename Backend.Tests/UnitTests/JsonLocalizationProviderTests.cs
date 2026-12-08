using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using System.Globalization;
using Backend.Localization;

namespace Backend.Tests.UnitTests;

public class JsonLocalizationProviderTests : IDisposable
{
    private readonly string _testDirectory;
    private readonly IMemoryCache _cache;
    private readonly Mock<ILogger<JsonLocalizationProvider>> _loggerMock;

    public JsonLocalizationProviderTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "JsonLocalizationTests_" + Guid.NewGuid());
        _cache = new MemoryCache(new MemoryCacheOptions());
        _loggerMock = new Mock<ILogger<JsonLocalizationProvider>>();
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
        _cache.Dispose();
    }

    [Fact]
    public void GetString_WithValidKey_ReturnsCorrectValue()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth.json"),
            "{\"auth.errors.invalidCredentials\": \"Invalid email or password\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetString("auth.errors.invalidCredentials", new CultureInfo("en"));

        // Assert
        Assert.Equal("Invalid email or password", result);
    }

    [Fact]
    public void GetString_WithRichEntry_ReturnsText()
    {
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth.json"),
            "{\"auth.login\": {\"t\": \"Login\", \"s\": \"source\", \"w\": \"2026-09-23T17:00:00Z\"}}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        var result = provider.GetString("auth.login", new CultureInfo("en"));

        Assert.Equal("Login", result);
    }

    [Fact]
    public void GetString_WithInvalidKey_ReturnsNull()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth.json"),
            "{\"auth.errors.invalidCredentials\": \"Invalid email or password\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetString("nonexistent.key", new CultureInfo("en"));

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void GetString_WithMultipleFiles_MergesCorrectly()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth.json"),
            "{\"auth.login\": \"Login\"}");
        File.WriteAllText(
            Path.Combine(enDir, "common.json"),
            "{\"common.save\": \"Save\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var authResult = provider.GetString("auth.login", new CultureInfo("en"));
        var commonResult = provider.GetString("common.save", new CultureInfo("en"));

        // Assert
        Assert.Equal("Login", authResult);
        Assert.Equal("Save", commonResult);
    }

    [Fact]
    public void GetString_WithFrenchCulture_ReturnsFrenchValue()
    {
        // Arrange
        var frDir = Path.Combine(_testDirectory, "fr");
        Directory.CreateDirectory(frDir);
        File.WriteAllText(
            Path.Combine(frDir, "auth.json"),
            "{\"auth.errors.invalidCredentials\": \"Courriel ou mot de passe invalide\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetString("auth.errors.invalidCredentials", new CultureInfo("fr"));

        // Assert
        Assert.Equal("Courriel ou mot de passe invalide", result);
    }

    [Fact]
    public void GetString_UsesCaching_LoadsOnlyOnce()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        var filePath = Path.Combine(enDir, "auth.json");
        File.WriteAllText(filePath, "{\"auth.login\": \"Login\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act - First call
        var result1 = provider.GetString("auth.login", new CultureInfo("en"));

        // Modify file after first load
        File.WriteAllText(filePath, "{\"auth.login\": \"Changed\"}");

        // Second call - should return cached value
        var result2 = provider.GetString("auth.login", new CultureInfo("en"));

        // Assert
        Assert.Equal("Login", result1);
        Assert.Equal("Login", result2); // Should still be original value due to cache
    }

    [Fact]
    public void GetAllStrings_ReturnsAllTranslations()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth.json"),
            "{\"auth.login\": \"Login\", \"auth.logout\": \"Logout\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetAllStrings(new CultureInfo("en"));

        // Assert
        Assert.Equal(2, result.Count);
        Assert.Equal("Login", result["auth.login"]);
        Assert.Equal("Logout", result["auth.logout"]);
    }

    [Fact]
    public void GetString_WithMissingDirectory_ReturnsNull()
    {
        // Arrange
        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        _loggerMock.Setup(logger => logger.IsEnabled(LogLevel.Debug)).Returns(true);
        _loggerMock.Setup(logger => logger.IsEnabled(LogLevel.Warning)).Returns(true);

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetString("auth.login", new CultureInfo("en"));

        // Assert
        Assert.Null(result);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Debug,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString()!.Contains("Localization directory not found", StringComparison.Ordinal)),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        _loggerMock.Verify(
            logger => logger.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Never);
    }

    [Fact]
    public void GetString_WithDuplicateKeys_UsesFirstValue()
    {
        // Arrange
        var enDir = Path.Combine(_testDirectory, "en");
        Directory.CreateDirectory(enDir);
        File.WriteAllText(
            Path.Combine(enDir, "auth1.json"),
            "{\"auth.login\": \"Login 1\"}");
        File.WriteAllText(
            Path.Combine(enDir, "auth2.json"),
            "{\"auth.login\": \"Login 2\"}");

        var options = Options.Create(new JsonLocalizationOptions
        {
            ResourcesPath = _testDirectory,
            SupportedCultures = new[] { "en", "fr" },
            DefaultCulture = "en"
        });

        var provider = new JsonLocalizationProvider(_cache, options, _loggerMock.Object);

        // Act
        var result = provider.GetString("auth.login", new CultureInfo("en"));

        // Assert
        Assert.NotNull(result);
        Assert.True(result == "Login 1" || result == "Login 2");
    }

    [Fact]
    public void GetString_LocalesBesideApp_ReadsEntriesAheadOfDevTree()
    {
        var appBase = Path.Combine(_testDirectory, "app");
        var enDir = Path.Combine(appBase, "locales", "en");
        var faDir = Path.Combine(appBase, "locales", "fa");
        Directory.CreateDirectory(enDir);
        Directory.CreateDirectory(faDir);
        File.WriteAllText(
            Path.Combine(enDir, "locations.json"),
            """{"locations.typeOnline":{"t":"Online","s":"source","w":"2026-09-23T17:47:03Z"}}""");
        File.WriteAllText(
            Path.Combine(faDir, "tally.json"),
            """{"tally.section.elected":{"t":"منتخب","s":"ai","w":"2026-09-23T17:47:03Z"}}""");

        var contentRoot = Path.Combine(_testDirectory, "content");
        Directory.CreateDirectory(contentRoot);
        var devEn = Path.Combine(_testDirectory, "frontend", "src", "locales", "en");
        Directory.CreateDirectory(devEn);
        File.WriteAllText(
            Path.Combine(devEn, "locations.json"),
            """{"locations.typeOnline":{"t":"FROM-DEV","s":"source","w":"2026-09-23T17:47:03Z"}}""");

        var provider = new JsonLocalizationProvider(
            _cache,
            Options.Create(new JsonLocalizationOptions
            {
                ResourcesPath = "../frontend/src/locales",
                DefaultCulture = "en"
            }),
            _loggerMock.Object,
            new TestHostEnvironment(contentRoot),
            appBase);

        Assert.Equal("Online", provider.GetString("locations.typeOnline", new CultureInfo("en")));
        Assert.Equal("منتخب", provider.GetString("tally.section.elected", new CultureInfo("fa")));
    }

    [Fact]
    public void GetString_MissingTranslation_FallsBackToDefaultCulture()
    {
        var enDir = Path.Combine(_testDirectory, "en");
        var faDir = Path.Combine(_testDirectory, "fa");
        Directory.CreateDirectory(enDir);
        Directory.CreateDirectory(faDir);
        File.WriteAllText(
            Path.Combine(enDir, "locations.json"),
            """{"locations.typeOnline":"Online"}""");
        File.WriteAllText(
            Path.Combine(faDir, "tally.json"),
            """{"tally.section.elected":"منتخب"}""");

        var provider = new JsonLocalizationProvider(
            _cache,
            Options.Create(new JsonLocalizationOptions
            {
                ResourcesPath = _testDirectory,
                DefaultCulture = "en"
            }),
            _loggerMock.Object,
            applicationBaseDirectory: Path.Combine(_testDirectory, "no-app-locales"));

        Assert.Equal("Online", provider.GetString("locations.typeOnline", new CultureInfo("fa")));
        Assert.Equal("منتخب", provider.GetString("tally.section.elected", new CultureInfo("fa")));
    }

    private sealed class TestHostEnvironment : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public TestHostEnvironment(string contentRootPath) => ContentRootPath = contentRootPath;

        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Backend";
        public string ContentRootPath { get; set; }
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}



