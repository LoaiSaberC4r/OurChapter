using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OurChapter.Application.Email;
using OurChapter.Application.Library;
using OurChapter.Infrastructure.Email;
using OurChapter.Infrastructure.Options;
using Serilog;
using Serilog.Events;

namespace OurChapter.Infrastructure;

public static class Registration
{
    public static IServiceCollection AddBackend(this IServiceCollection services, IConfiguration config, bool worker = false)
    {
        if (config.GetValue<bool>("RecoveryHold"))
            throw new InvalidOperationException("Database recovery hold. Reconcile privacy decisions and session revocations before startup.");

        var workerOptions = config.GetSection("Worker").Get<WorkerOptions>() ?? new();
        workerOptions.Validate();
        var toolOptions = config.GetSection("Tools").Get<MediaToolOptions>() ?? new();

        services.AddSingleton(workerOptions);
        services.AddSingleton(toolOptions);
        services.AddSingleton<HeavyWorkCoordinator>();
        services.AddSingleton<ExplorerCache>().AddScoped<IExplorerState, ExplorerState>();

        services.AddSerilog((_, log) => log.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Fatal)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext().WriteTo.Console());
        services.AddOpenTelemetry().WithMetrics(m => m.AddMeter("OurChapter"))
            .WithTracing(t => t.AddSource("OurChapter"));
        if (!worker) services.AddSlices();
        else services.AddScoped<Actor>().AddSingleton(TimeProvider.System);
        var database = BackendConfiguration.RequireDatabase(config.GetConnectionString("Database"));
        services.AddDbContext<OurChapterDbContext>(o => o.UseSqlServer(database));
        if (!worker) services.AddScoped<Application.Library.ISearchService, SqlSearch>();
        services.AddScoped<Application.Books.IBookPageReader, BookPageReader>();
        services.AddScoped<Application.Journey.IJourneyReadModel, JourneyReadModel>();
        services.AddScoped<IStore>(sp => sp.GetRequiredService<OurChapterDbContext>());
        services.AddOptions<DatabaseInitializationOptions>()
            .Bind(config.GetSection(DatabaseInitializationOptions.SectionName));
        services.AddHostedService<DeploymentSecurity>();
        if (!worker) services.AddHostedService<DatabaseInitializationHostedService>();

        var protection = services.AddDataProtection().SetApplicationName("OurChapter");
        if (config["Keys:Path"] is { Length: > 0 } path)
        {
            Directory.CreateDirectory(path);
            protection.PersistKeysToFileSystem(new DirectoryInfo(path));
        }
        ConfigureDataProtectionCertificates(protection, config);

        services.AddOptions<EmailOutboxOptions>().Bind(config.GetSection("EmailOutbox"))
            .Validate(o => o.BatchSize is > 0 and <= 100 && o.PollingIntervalSeconds > 0 && o.ClaimLeaseSeconds >= 120 && o.MaxAttempts is > 0 and <= 20)
            .ValidateOnStart();
        services.AddScoped<IEmailSender, SmtpDelivery>().AddScoped<IEmailOutbox, EmailOutbox>().AddScoped<EmailOutboxProcessor>();

        var security = config.GetSection("Security").Get<SecurityOptions>() ?? new();
        if (security.SignalMinutes is < 1 or > 1440 || security.SignalThreshold is < 1 or > 1000 || security.Digits is < 6 or > 8 || security.MinPassword is < 12 or > 128 || security.AccessMinutes <= 0 ||
           security.CodeMinutes <= 0 || security.Attempts <= 0 || security.CooldownSeconds < 1 || security.RememberDays < 1 || security.SessionHours < 1)
            throw new InvalidOperationException("Invalid security configuration");
        services.AddSingleton(security).AddSingleton<Tokens>().AddScoped<Access>();
        services.AddIdentityCore<Account>(o =>
        {
            o.User.RequireUniqueEmail = true;
            o.SignIn.RequireConfirmedEmail = true;
            o.Password.RequiredLength = security.MinPassword;
            o.Password.RequireNonAlphanumeric = false;
            o.Password.RequireUppercase = false;
            o.Password.RequireLowercase = false;
            o.Password.RequireDigit = false;
            o.Lockout.MaxFailedAccessAttempts = 5;
        }).AddEntityFrameworkStores<OurChapterDbContext>().AddDefaultTokenProviders();
        services.AddScoped<Accounts.ProtectedTokens>();
        services.AddScoped<IUserStore<Account>>(sp => sp.GetRequiredService<Accounts.ProtectedTokens>());
        services.AddSingleton(new JobPolicies(config, workerOptions));
        services.AddSingleton(new Application.Books.GenerationLimits(Math.Clamp(config.GetValue("Books:MaximumProposals", 3), 1, 3)));
        if (worker) services.AddScoped<Application.Library.Imports>().AddScoped<Application.Books.Generation>().AddScoped<Operations>().AddScoped<Application.Library.Bulk>().AddScoped<Application.Library.Memories>()
            .AddScoped<Application.Governance.Recovery>().AddScoped<Application.Publishing.Publishing>();
        services.AddScoped<Media.Processor>();
        services.AddScoped<Application.Library.IImportReader, Media.ImportReader>();
        services.AddScoped<IJobHandler, Media.ImportJob>().AddScoped<IJobHandler, Media.ReversalJob>();
        services.AddScoped<IJobHandler, BulkJob>().AddScoped<IJobHandler, GenerationJob>();
        services.AddScoped<JobPump>().AddScoped<Media.StorageMaintenance>().AddScoped<Journey.Reminders>();
        services.AddScoped<IJobHandler, Media.PartCleanup>();
        services.AddScoped<Governance.Retention>();
        services.AddScoped<Governance.Erasure>().AddScoped<IJobHandler, Governance.RemoveAccount>()
            .AddScoped<IJobHandler, Governance.RemoveSpace>().AddScoped<IJobHandler, Governance.DisposeObject>()
            .AddScoped<IJobHandler, Media.RetirePreviews>();
        services.AddScoped<IJobHandler, Governance.Purge>().AddScoped<IJobHandler, Governance.Erase>();
        services.AddScoped<Application.Governance.ISharedActivity, Governance.SharedActivity>();
        services.AddScoped<Governance.Backups>()
            .AddScoped<Application.Governance.IBackups>(sp => sp.GetRequiredService<Governance.Backups>())
            .AddScoped<IJobHandler>(sp => sp.GetRequiredService<Governance.Backups>())
            .AddScoped<IJobHandler, Governance.RestoreCheck>()
            .AddScoped<IJobHandler, Governance.RetireBackup>();
        services.AddScoped<Application.Governance.IOperationsAdmin, Governance.OperationsAdmin>();
        services.AddScoped<IJobHandler, Persistence.SearchMaintenance>();
        services.AddScoped<IJobHandler, Media.Reconcile>().AddScoped<IJobHandler, Media.Derivatives>();
        services.AddScoped<Application.Governance.IAdministration, Governance.Administration>();
        services.AddScoped<IJobHandler, Journey.AuthorNotify>().AddScoped<IJobHandler, Journey.Notify>().AddScoped<IJobHandler, Journey.CommentNotify>();
        services.AddScoped<IJobHandler, Publishing.ExportJob>().AddScoped<Publishing.PrintRenderer>()
            .AddSingleton<Application.Publishing.IQrEncoder, Publishing.Encoder>();
        services.AddScoped<Application.Library.IAtomic, Atomic>().AddSingleton<Application.Library.ISecrets, Secrets>();
        var limits = config.GetSection("Storage").Get<Application.Library.StorageLimits>() ?? new();
        if (limits.Small < 64 || limits.Thumbnail < limits.Small || limits.Preview < limits.Thumbnail || limits.Preview > 4096 ||
            limits.PhotoBytes is <= 0 or > 25_000_000 || limits.VideoBytes is <= 0 or > 500_000_000 ||
            limits.AudioBytes is <= 0 or > 100_000_000 || limits.AttachmentBytes is <= 0 or > 50_000_000 || limits.VoiceSeconds is <= 0 or > 1800 ||
            limits.ChunkBytes is <= 0 or > 16_777_216 || limits.Batch is < 1 or > 20 || limits.IdleHours is < 1 or > 720 ||
            limits.QuotaBytes < 0 || limits.ReserveFreeBytes < 0)
            throw new InvalidOperationException("Invalid private storage limits");
        services.AddSingleton(limits);
        services.AddSingleton<Media.PrivateStorage>()
            .AddSingleton<Media.IPrivateVolume>(p => p.GetRequiredService<Media.PrivateStorage>())
            .AddSingleton<IObjects>(p => p.GetRequiredService<Media.IPrivateVolume>());
        services.AddScoped<IStorageCapacity, Media.StorageCapacity>();
        services.AddScoped<IJobHandler, Media.Processor>();
        services.AddHttpClient<Journey.PushTransport>(c => c.Timeout = TimeSpan.FromSeconds(15))
            .RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<IJobHandler, Journey.PushDelivery>().AddScoped<IJobHandler, Journey.Delivery>();
        services.AddScoped<Application.Journey.IPush, Journey.Push>();
        services.AddScoped<Application.Accounts.IAccounts, Accounts.Accounts>();

        var shouldHostWorker = worker
            ? workerOptions.Mode == WorkerMode.Standalone
            : workerOptions.Mode == WorkerMode.Embedded;
        if (shouldHostWorker && !services.Any(s => s.ServiceType == typeof(WorkerServicesMarker)))
        {
            services.AddSingleton<WorkerServicesMarker>();
            services.AddHostedService<JobWorkerService>();
            services.AddHostedService<EmailOutboxBackgroundService>();
            services.AddHostedService<Media.Housekeeping>();
        }

        return services;
    }

    private static void ConfigureDataProtectionCertificates(IDataProtectionBuilder protection, IConfiguration config)
    {
        if (config["Keys:CertificatePath"] is { Length: > 0 } certPath)
        {
            var password = config["Keys:CertificatePassword"]
                ?? throw new InvalidOperationException("Set Keys:CertificatePassword when using Keys:CertificatePath.");
            var primary = X509CertificateLoader.LoadPkcs12FromFile(certPath, password, X509KeyStorageFlags.EphemeralKeySet);
            protection.ProtectKeysWithCertificate(primary);

            var extras = new List<X509Certificate2> { primary };
            foreach (var entry in config.GetSection("Keys:AdditionalCertificates").GetChildren())
            {
                var p = entry["Path"];
                var pw = entry["Password"];
                if (!string.IsNullOrWhiteSpace(p))
                    extras.Add(X509CertificateLoader.LoadPkcs12FromFile(p, pw, X509KeyStorageFlags.EphemeralKeySet));
            }
            protection.UnprotectKeysWithAnyCertificate([.. extras]);
        }
        else if (config["Keys:CertificateThumbprint"] is { Length: > 0 } thumbprint)
        {
            protection.ProtectKeysWithCertificate(thumbprint);
        }
    }
}
