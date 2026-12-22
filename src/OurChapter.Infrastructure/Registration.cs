using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OurChapter.Application.Email;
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
        services.AddSerilog((_, log) => log.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Fatal)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext().WriteTo.Console());
        services.AddOpenTelemetry().WithMetrics(m => m.AddMeter("OurChapter"))
            .WithTracing(t => t.AddSource("OurChapter"));
        if (!worker) services.AddSlices();
        else services.AddScoped<Actor>().AddSingleton(TimeProvider.System);
        services.AddDbContext<OurChapterDbContext>(o => o.UseSqlServer(config.GetConnectionString("Database")
            ?? throw new InvalidOperationException("Set ConnectionStrings:Database")));
        services.AddScoped<Application.Books.IBookPageReader, BookPageReader>();
        services.AddScoped<Application.Journey.IJourneyReadModel, JourneyReadModel>();
        services.AddScoped<IStore>(sp => sp.GetRequiredService<OurChapterDbContext>());
        var protection = services.AddDataProtection().SetApplicationName("OurChapter");
        if (config["Keys:Path"] is string path) protection.PersistKeysToFileSystem(new DirectoryInfo(path));
        services.AddOptions<EmailOutboxOptions>().Bind(config.GetSection("EmailOutbox"))
            .Validate(o => o.BatchSize is > 0 and <= 100 && o.PollingIntervalSeconds > 0 && o.ClaimLeaseSeconds >= 120 && o.MaxAttempts is > 0 and <= 20)
            .ValidateOnStart();
        services.AddScoped<IEmailSender, SmtpDelivery>().AddScoped<IEmailOutbox, EmailOutbox>().AddScoped<EmailOutboxProcessor>();
        if (worker) services.AddHostedService<EmailOutboxBackgroundService>();
        var security = config.GetSection("Security").Get<SecurityOptions>() ?? new();
        if (security.Digits is < 6 or > 8 || security.MinPassword is < 12 or > 128 || security.AccessMinutes <= 0 ||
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
        services.AddScoped<JobPump>().AddScoped<Media.StorageMaintenance>().AddScoped<Journey.Reminders>();
        services.AddScoped<IJobHandler, Media.PartCleanup>();
        if (worker) services.AddHostedService<Media.Housekeeping>();
        services.AddScoped<IJobHandler, Governance.Purge>().AddScoped<IJobHandler, Governance.Erase>();
        services.AddScoped<Application.Governance.ISharedActivity, Governance.SharedActivity>();
        services.AddScoped<Application.Governance.IAdministration, Governance.Administration>();
        services.AddScoped<IJobHandler, Journey.AuthorNotify>().AddScoped<IJobHandler, Journey.Notify>().AddScoped<IJobHandler, Journey.CommentNotify>();
        services.AddScoped<IJobHandler, Publishing.ExportJob>().AddScoped<Publishing.PrintRenderer>()
            .AddSingleton<Application.Publishing.IQrEncoder, Publishing.Encoder>();
        services.AddScoped<Application.Library.IAtomic, Atomic>().AddSingleton<Application.Library.ISecrets, Secrets>();
        services.AddSingleton(config.GetSection("Storage").Get<Application.Library.StorageLimits>() ?? new());
        services.AddSingleton<Media.PrivateStorage>().AddSingleton<Application.Library.IObjects>(p => p.GetRequiredService<Media.PrivateStorage>());
        services.AddScoped<IJobHandler, Media.Processor>();
        services.AddHttpClient<Journey.PushTransport>(c => c.Timeout = TimeSpan.FromSeconds(15))
            .RemoveAllLoggers().ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        services.AddScoped<IJobHandler, Journey.PushDelivery>().AddScoped<IJobHandler, Journey.Delivery>();
        services.AddScoped<Application.Journey.IPush, Journey.Push>();
        services.AddScoped<Application.Accounts.IAccounts, Accounts.Accounts>();
        return services;
    }
}
