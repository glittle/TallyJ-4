using Backend.Configuration;
using Backend.Helpers;
using Backend.Localization;
using Backend.Middleware;
using Backend.Services;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;
using Serilog;

/// <summary>
/// Middleware pipeline and related app configuration.
/// SQL migrate/seed runs in <see cref="DatabaseStartupService"/> after listen.
/// </summary>
public static class ProgramAppPipeline
{
    public static Task ConfigureApp(
        WebApplication app,
        IConfiguration configuration,
        bool isDevelopment,
        bool isTesting,
        bool skipDatabase = false)
    {
        // Listen before SQL migrate/seed and the startup webhook. Those run in
        // DatabaseStartupService after Kestrel accepts connections. Until they finish,
        // routes that need the database return 503. Sign-in capabilities,
        // /api/Public/health, and /api/version stay up, so a cold start is not
        // an empty platform 500 and a deploy can still be identified.
        var readiness = app.Services.GetRequiredService<StartupReadiness>();
        var migrateOnStartup = !skipDatabase && configuration.GetValue("Database:MigrateOnStartup", false);
        var seedOnStartup = !skipDatabase && configuration.GetValue("Database:SeedOnStartup", false);
        var backgroundDatabaseStartup = !isTesting && !skipDatabase && (migrateOnStartup || seedOnStartup);
        if (!backgroundDatabaseStartup)
        {
            readiness.MarkReady();
        }

        if (skipDatabase)
        {
            Log.Information("Skipping database migrate/seed");
        }
        else if (backgroundDatabaseStartup)
        {
            Log.Information("Database migrate/seed will run after the process starts listening");
        }

        // Before rate limiting, auth, audit logging, and HTTPS redirection.
        // No-op when ForwardedHeaders:TrustPlatformProxy is false.
        if (ForwardedHeadersSetup.TrustPlatformProxy(configuration))
        {
            app.UseForwardedHeaders();
        }

        app.UseExceptionHandler();
        app.UseMiddleware<UnmatchedRequestMiddleware>();

        if (isDevelopment)
        {
            app.WriteOpenApiSpecToFile(Path.Combine("..", "frontend", "openApi", "tallyj.json"));
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "TallyJ4 API v1");
                options.RoutePrefix = "swagger";
            });
        }

        // The platform health probe is often plain HTTP behind TLS termination.
        // A redirect would look like failure to IIS warmup and to App Service health check.
        app.UseWhen(
            static context => !StartupPaths.IsHealth(context.Request.Path),
            branch => branch.UseHttpsRedirection());
        app.UseDefaultFiles();
        app.UseMiddleware<ClientEnvMiddleware>();
        // Static files run before authentication. /og-image.png (and the rest of the
        // SPA public folder) is anonymous. The default MIME map sends .png as image/png.
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                // Content-hashed assets (in /assets/) are immutable — cache for 1 year
                if (ctx.Context.Request.Path.StartsWithSegments("/assets"))
                {
                    ctx.Context.Response.Headers["Cache-Control"] = "public, max-age=31536000, immutable";
                }
            }
        });
        app.UseMiddleware<CorrelationIdMiddleware>();
        app.UseCors("AllowFrontend");
        app.UseMiddleware<HardeningMiddleware>();
        app.Use(async (context, next) =>
        {
            // Only add HSTS if in Production
            if (!isDevelopment && !isTesting)
            {
                context.Response.Headers.Append("Strict-Transport-Security", "max-age=31536000; includeSubDomains");
            }
            await next();
        });
        app.UseMiddleware<StartupReadinessMiddleware>();
        app.UseMiddleware<RateLimitingMiddleware>();

        var localizationOptions = app.Services.GetRequiredService<IOptions<JsonLocalizationOptions>>().Value;
        var resourcesPath = LocalizationPathResolver.Resolve(
            localizationOptions.ResourcesPath,
            app.Environment.ContentRootPath);
        var supportedCultures = SupportedCultureResolver.Resolve(
            localizationOptions.SupportedCultures,
            resourcesPath,
            localizationOptions.DefaultCulture);

        app.UseRequestLocalization(new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(localizationOptions.DefaultCulture),
            SupportedCultures = supportedCultures,
            SupportedUICultures = supportedCultures
        });

        app.UseAuthentication();
        app.UseMiddleware<ElectionContextMiddleware>();
        app.UseAuthorization();
        app.UseMiddleware<AuditMiddleware>();

        app.MapControllers();

        // SPA history fallback. `/` is index.html via UseDefaultFiles; unknown routes
        // (deep links) return that same file, so the social-preview head is identical.
        // og-image.png is excluded so a missing card is not served back as text/html.
        app.MapFallbackToFile("{*path:regex(^(?!api/|systemhealth|hubs/|assets/|config\\.json|og-image\\.(png|svg)).*$)}", "index.html").AllowAnonymous();

        app.MapHub<Backend.Hubs.MainHub>("/hubs/main");
        app.MapHub<Backend.Hubs.AnalyzeHub>("/hubs/analyze");
        app.MapHub<Backend.Hubs.BallotImportHub>("/hubs/ballot-import");
        app.MapHub<Backend.Hubs.PeopleImportHub>("/hubs/people-import");
        app.MapHub<Backend.Hubs.ElectionPackageImportHub>("/hubs/election-package-import");
        app.MapHub<Backend.Hubs.FrontDeskHub>("/hubs/front-desk");
        app.MapHub<Backend.Hubs.PublicHub>("/hubs/public");
        app.MapHub<Backend.Hubs.AllVotersHub>("/hubs/all-voters");
        app.MapHub<Backend.Hubs.VoterPersonalHub>("/hubs/voter-personal");
        app.MapHub<Backend.Hubs.VoterCodeHub>("/hubs/voter-code");

        app.MapGet("/protected", () => "This is protected!").RequireAuthorization();

        // add a shutdown hook to help with server logs
        app.Lifetime.ApplicationStopping.Register(() =>
        {
            Log.Information("Application Stopping...");
            try
            {
                // Drain before CloseAndFlush. Hosted services stop after this callback,
                // and their own flush is a no-op once the counts are taken.
                var summary = app.Services.GetService<UnmatchedRequestTracker>()?.DrainFormatted();
                if (summary is not null)
                {
                    Log.Information("{UnmatchedRequestSummary:l}", summary);
                }
            }
            catch (Exception ex)
            {
                try
                {
                    Log.Warning(ex, "Failed to flush unmatched request summary");
                }
                catch
                {
                    // The logger may already be closing.
                }
            }

            _ = Log.CloseAndFlushAsync();
        });

        return Task.CompletedTask;
    }
}
