using Backend.Configuration;
using Backend.Context;
using Backend.EF.Data;
using Backend.Helpers;
using Backend.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Serilog;

namespace Backend.Services;

/// <summary>
/// Runs migrate/seed after the process is listening, then marks <see cref="StartupReadiness"/>.
/// The startup webhook is sent only after that, with a short timeout. A hung webhook used to
/// sit on the path before Kestrel accepted connections (HttpClient's default is 100 seconds).
/// </summary>
public sealed class DatabaseStartupService(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    IHostEnvironment environment,
    IRemoteLogService remoteLogService,
    StartupReadiness readiness,
    ILogger<DatabaseStartupService> logger) : BackgroundService
{
    /// <summary>
    /// Startup webhook cap. Longer than a healthy call, short enough that a dead endpoint
    /// cannot extend the cold-start window.
    /// </summary>
    public const int StartupLogTimeoutSeconds = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var migrateOnStartup = configuration.GetValue("Database:MigrateOnStartup", false);
        var seedOnStartup = configuration.GetValue("Database:SeedOnStartup", false);

        try
        {
            if (migrateOnStartup || seedOnStartup)
            {
                logger.LogInformation("Migrating the database after the process started listening");
                using var scope = scopeFactory.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<MainDbContext>();
                await MigrateDatabaseAsync(context, stoppingToken);

                if (seedOnStartup)
                {
                    logger.LogInformation("Seeding the database on startup as configured");
                    await SeedDatabaseAsync(scope.ServiceProvider);
                }
            }

            readiness.MarkReady();
            var elapsedMs = (DateTimeOffset.UtcNow - readiness.StartedAt).TotalMilliseconds;
            logger.LogInformation(
                "Process is ready to serve database routes ({ElapsedMilliseconds} ms after start)",
                elapsedMs);

            await SendStartupLogAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Database startup canceled because the process is stopping");
        }
        catch (Exception ex)
        {
            // Stay not-ready. Health remains 503 and the deploy wait fails.
            // Letting this exception escape stops the host (BackgroundServiceExceptionBehavior)
            // and the platform answers with an empty 500 again.
            logger.LogCritical(
                ex,
                "Database startup failed. Routes that need the database stay unavailable.");
        }
    }

    private async Task SendStartupLogAsync(CancellationToken stoppingToken)
    {
        var siteType = Environment.CommandLine.DetermineSiteType();
        var message =
            $"Started up - SiteType: {siteType} - Url: {FrontendUrlResolver.GetOrigin(configuration, environment)} at {DateTime.Now}";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(StartupLogTimeoutSeconds));
        try
        {
            await remoteLogService.SendLogAsync(message, cancellationToken: timeout.Token);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Startup remote log was not sent");
        }
    }

    /// <summary>
    /// Migrate inside the SQL Server execution strategy. EnableRetryOnFailure rejects
    /// the migration transaction unless it runs in that delegate.
    /// </summary>
    private static async Task MigrateDatabaseAsync(MainDbContext context, CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await EnsureConsistentMigrationHistoryAsync(context, Log.Logger, cancellationToken);
            await context.Database.MigrateAsync(cancellationToken);
        });
    }

    /// <summary>
    /// Seed inside the same execution strategy so a transient SQL error can retry the seed.
    /// </summary>
    private static async Task SeedDatabaseAsync(IServiceProvider services)
    {
        var context = services.GetRequiredService<MainDbContext>();
        var strategy = context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            var userManager = services.GetRequiredService<UserManager<AppUser>>();
            var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
            var seedLogger = services.GetRequiredService<ILogger<Program>>();
            await DbSeeder.SeedAsync(context, userManager, roleManager, seedLogger);
        });
    }

    /// <summary>
    /// Detects a common problematic state after migration squashing:
    /// The new "Initial" migration is still pending according to EF, but the database
    /// already contains TallyJ tables. This typically means an existing production/client
    /// database is missing the required row in the custom migrations history table
    /// (__EFMigrations_TallyJ4).
    ///
    /// Instead of letting EF fail with a cryptic "object already exists" error,
    /// we fail fast with a clear, actionable message.
    /// </summary>
    private static async Task EnsureConsistentMigrationHistoryAsync(
        MainDbContext context,
        Serilog.ILogger log,
        CancellationToken cancellationToken)
    {
        try
        {
            var pendingMigrations = (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

            const string initialMigrationId = "20260531185953_Initial";

            if (pendingMigrations.Contains(initialMigrationId))
            {
                // Probe the database to see if this looks like an existing TallyJ installation
                // rather than a brand new empty database.
                var connection = context.Database.GetDbConnection();
                var openedHere = false;

                if (connection.State != System.Data.ConnectionState.Open)
                {
                    await connection.OpenAsync(cancellationToken);
                    openedHere = true;
                }

                try
                {
                    using var cmd = connection.CreateCommand();
                    // Elections is a core domain table created very early in the Initial migration.
                    cmd.CommandText = "SELECT CASE WHEN OBJECT_ID(N'[Elections]', N'U') IS NOT NULL THEN 1 ELSE 0 END";
                    var result = await cmd.ExecuteScalarAsync(cancellationToken);
                    var hasExistingElectionsTable = result is not null && Convert.ToInt32(result) == 1;

                    if (hasExistingElectionsTable)
                    {
                        const string historyTable = "__EFMigrations_TallyJ4";

                        var diagnosticMessage =
                            $"""
                            ╔══════════════════════════════════════════════════════════════════════════════╗
                            ║  CRITICAL: DATABASE MIGRATION STATE INCONSISTENT                             ║
                            ╠══════════════════════════════════════════════════════════════════════════════╣
                            ║                                                                              ║
                            ║  EF Core reports that migration '{initialMigrationId}' is still pending.     ║
                            ║  However, the database already contains core TallyJ tables (e.g. Elections). ║
                            ║                                                                              ║
                            ║  This almost always means the migration history row is missing from the      ║
                            ║  custom history table used by MainDbContext.                                   ║
                            ║                                                                              ║
                            ║  History table actually used by this application: [{historyTable}]           ║
                            ║                                                                              ║
                            ║  TO FIX:                                                                     ║
                            ║  1. Connect to the SQL Server database with a tool that can run SQL.         ║
                            ║  2. Execute the following statement:                                         ║
                            ║                                                                              ║
                            ║     INSERT INTO [{historyTable}] ([MigrationId], [ProductVersion])           ║
                            ║     VALUES ('{initialMigrationId}', '10.0.6');                               ║
                            ║                                                                              ║
                            ║  3. Verify the row was added:                                                ║
                            ║     SELECT * FROM [{historyTable}];                                          ║
                            ║                                                                              ║
                            ║  4. Restart the application.                                                 ║
                            ║                                                                              ║
                            ║  If you are unsure, or this is a production system, take a backup first.     ║
                            ║  After applying the fix, migrations will proceed normally on future updates. ║
                            ║                                                                              ║
                            ╚══════════════════════════════════════════════════════════════════════════════╝
                            """;

                        log.Fatal(diagnosticMessage);

                        // Also log the full pending list for support diagnostics
                        log.Fatal("Pending migrations detected: {PendingMigrations}", string.Join(", ", pendingMigrations));

                        throw new InvalidOperationException(
                            $"Database migration blocked. The row for migration '{initialMigrationId}' is missing from [{historyTable}]. " +
                            "See the Fatal log message above for the exact SQL command to run.");
                    }
                }
                finally
                {
                    if (openedHere && connection.State == System.Data.ConnectionState.Open)
                    {
                        await connection.CloseAsync();
                    }
                }
            }
        }
        catch (InvalidOperationException)
        {
            // Re-throw our intentional blocking exception
            throw;
        }
        catch (Exception ex)
        {
            // If the guard itself fails (e.g. permission issues on the history table or schema probe),
            // log it but do not block startup. Let the normal EF MigrateAsync() run and fail
            // with whatever error it would have produced. This avoids making things worse.
            log.Warning(ex, "Migration history consistency check encountered an unexpected error and was skipped");
        }
    }
}
