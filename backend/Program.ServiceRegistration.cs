using Backend.Configuration;
using Backend.Helpers;
using Backend.Middleware;
using Backend.Services;
using Backend.Services.Auth;

/// <summary>
/// DI registration for application, auth, and background services.
/// Extracted from Program.cs top-level local functions — no behavior change.
/// </summary>
public static class ProgramServiceRegistration
{
    public static void RegisterApplicationServices(IServiceCollection services)
    {
        services.AddSingleton<IOnlineVotingHost, OnlineVotingHost>();
        services.AddScoped<IElectionService, ElectionService>();
        services.AddScoped<IElectionAdminService, ElectionAdminService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IComputerService, ComputerService>();
        services.AddSingleton<IComputerAssignmentService, ComputerAssignmentService>();
        services.AddSingleton<IOnlineVoterPresenceService, OnlineVoterPresenceService>();
        services.AddSingleton<IVoterCodeDeliveryChannelService, VoterCodeDeliveryChannelService>();
        services.AddScoped<ITellerService, TellerService>();
        services.AddScoped<IPeopleService, PeopleService>();
        services.AddSingleton<IWhatsAppNotifyQueue, WhatsAppNotifyQueue>();
        services.AddSingleton<IAnnouncementQueue, AnnouncementQueue>();
        services.AddScoped<IAnnouncementSmsSender, TwilioAnnouncementSmsSender>();
        services.AddScoped<IAnnouncementEmailSender, AnnouncementEmailSender>();
        services.AddScoped<IBallotService, BallotService>();
        services.AddScoped<IVoteService, VoteService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<ISetupService, SetupService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPublicService, PublicService>();
        services.AddScoped<ITallyService, TallyService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IReportExportService, ReportExportService>();
        services.AddScoped<IFrontDeskService, FrontDeskService>();
        services.AddScoped<IOnlineVotingService, OnlineVotingService>();
        services.AddSingleton<IOnlineBallotAcceptLock, OnlineBallotAcceptLock>();
        services.AddScoped<ISuperAdminService, SuperAdminService>();
        services.AddScoped<ImportService>();
        services.AddScoped<IPeopleImportService, PeopleImportService>();
        services.AddScoped<CdnBallotImportService>();
        services.AddScoped<TallyJv3ElectionImportService>();
        services.AddScoped<JsonElectionImportExportService>();
        services.AddScoped<ElectionExportImportService>();
        services.AddSingleton<IRemoteLogService, RemoteLogService>();
    }

    public static void RegisterAuthServices(IServiceCollection services)
    {
        services.AddSingleton<ProductionGoogleIdTokenValidator>();
        services.AddSingleton<IGoogleIdTokenValidator>(sp =>
        {
            var env = sp.GetRequiredService<IWebHostEnvironment>();
            if (env.IsDevelopment() || env.IsEnvironment("Testing"))
            {
                return new DevelopmentGoogleIdTokenValidator(sp.GetRequiredService<ProductionGoogleIdTokenValidator>());
            }

            return sp.GetRequiredService<ProductionGoogleIdTokenValidator>();
        });

        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<IPaidVerificationSender, PaidVerificationSender>();
        services.AddScoped<IGreenApiWhatsAppClient, GreenApiWhatsAppClient>();
        services.AddScoped<ITwilioSmsStatusService, TwilioSmsStatusService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<EmailService>();
        services.AddScoped<ILocalAuthService, LocalAuthService>();
        services.AddScoped<IAccountInviteService, AccountInviteService>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<ITwoFactorService, TwoFactorService>();
        services.AddScoped<EncryptionService>();

        services.AddScoped<ISecurityAuditService, SecurityAuditService>();
        services.AddSingleton<ITurnstileVerifier, TurnstileVerifier>();
        services.AddScoped<ITellerLoginLockoutService, TellerLoginLockoutService>();
        services.AddScoped<PaidSendCounters>();
        services.AddScoped<ICodeSendClock, SystemCodeSendClock>();
        services.AddSingleton<ISentryWarningCapture, SentryWarningCapture>();
        services.AddScoped<IAbuseAlertService, AbuseAlertService>();
        services.AddScoped<IPhonePrefixSendLimiter, PhonePrefixSendLimiter>();
        services.AddScoped<IRequestCodePacer, RequestCodePacer>();
        services.AddScoped<ICodeSendGuard, CodeSendGuard>();
        services.AddScoped<IPaidChannelStatusService, PaidChannelStatusService>();
        services.AddScoped<IPaidSendAdminService, PaidSendAdminService>();
        services.AddScoped<IOwnerReviewService, OwnerReviewService>();
        services.AddScoped<IOwnerTestCodeService, OwnerTestCodeService>();
        services.AddSingleton<IDisposableDomainList, FileDisposableDomainList>();
        services.AddSingleton<IMailExchangerLookup, DnsMailExchangerLookup>();
        services.AddScoped<IVoterContactReviewer, VoterContactReviewer>();
    }

    public static void RegisterBackgroundServices(
        IServiceCollection services,
        bool isTesting,
        bool skipDatabase = false)
    {
        services.AddSingleton<StartupReadiness>();
        services.AddSingleton<UnmatchedRequestTracker>();
        services.AddHostedService<UnmatchedRequestSummaryService>();

        services.AddSingleton<RateLimitStore>();

        // Testing and --skip-database must not start hosted services that open SQL.
        // The unmatched-request summary does not touch SQL and stays registered above.
        if (isTesting || skipDatabase)
        {
            services.AddSingleton<IVoteCountBroadcastService, NullVoteCountBroadcastService>();
            return;
        }

        // Migrate/seed after listen. See DatabaseStartupService.
        services.AddHostedService<DatabaseStartupService>();
        services.AddHostedService<RefreshTokenCleanupService>();
        services.AddHostedService<RejectedOwnerCleanupService>();
        services.AddSingleton<VoteCountBroadcastService>();
        services.AddSingleton<IVoteCountBroadcastService>(sp => sp.GetRequiredService<VoteCountBroadcastService>());
        services.AddHostedService(sp => sp.GetRequiredService<VoteCountBroadcastService>());
    }
}
