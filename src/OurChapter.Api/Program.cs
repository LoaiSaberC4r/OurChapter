using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.SignalR;
using OpenTelemetry.Trace;
using OpenTelemetry.Metrics;
using OurChapter.Api;
using OurChapter.Api.Configuration;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;
services.AddBackend(builder.Configuration);
services.AddOurChapterCors(builder.Configuration);
services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
services.AddOpenApi(ApiContract.Configure);
services.AddOpenTelemetry().WithTracing(t => t.AddAspNetCoreInstrumentation()).WithMetrics(m => m.AddAspNetCoreInstrumentation());
services.AddSignalR();
services.AddHostedService<PresenceMonitor>();
services.AddSingleton<Presence>().AddScoped<LiveChanges>()
    .AddScoped<OurChapter.Application.Books.IRealtime>(sp => sp.GetRequiredService<LiveChanges>());
services.AddHealthChecks().AddCheck<StorageHealth>("private-storage").AddDbContextCheck<OurChapterDbContext>("sql", customTestQuery: async (db, ct) =>
    await db.Database.CanConnectAsync(ct) && !(await Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetPendingMigrationsAsync(db.Database, ct)).Any());
services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
services.AddOptions<JwtBearerOptions>("Bearer").Configure<Tokens>((o, t) =>
{
    o.MapInboundClaims = false;
    o.IncludeErrorDetails = false;
    o.TokenValidationParameters = t.Validation;
    o.Events = new JwtBearerEvents { OnTokenValidated = c => c.HttpContext.RequestServices.GetRequiredService<Access>().Validate(c) };
});
services.AddAuthorization();
services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var path = ctx.Request.Path.Value?.ToLowerInvariant() ?? "";
        var actor = ctx.RequestServices.GetRequiredService<OurChapter.Application.Actor>();
        var (group, permits) = path switch
        {
            _ when path.StartsWith("/api/v1/auth/reset", StringComparison.Ordinal) => ("recovery", 12),
            _ when path.StartsWith("/api/v1/auth", StringComparison.Ordinal) => ("auth", 30),
            _ when path.StartsWith("/api/v1/media/uploads", StringComparison.Ordinal) => ("uploads", 600),
            _ when path.StartsWith("/api/v1/search", StringComparison.Ordinal) => ("search", 120),
            _ when path.Contains("generation", StringComparison.Ordinal) => ("generation", 40),
            _ when path.StartsWith("/api/v1/imports", StringComparison.Ordinal) => ("imports", 60),
            _ when path.StartsWith("/api/v1/exports", StringComparison.Ordinal) => ("exports", 60),
            _ => ("regular", 300)
        };
        var partition = actor.User == Guid.Empty ? ctx.Connection.RemoteIpAddress?.ToString() :
            group is "imports" or "generation" or "exports" ? (actor.Tenant ?? actor.User).ToString() :
            group == "uploads" ? actor.Session.ToString() : actor.User.ToString();
        return RateLimitPartition.GetFixedWindowLimiter($"{group}:{partition}", _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(1),
            PermitLimit = permits,
            QueueLimit = 0
        });
    });
});
var app = builder.Build();
_ = app.Services.GetRequiredService<Tokens>();
app.UseRequestLocalization(new RequestLocalizationOptions().AddSupportedCultures("ar", "en").AddSupportedUICultures("ar", "en").SetDefaultCulture("ar"));
app.Use(async (context, next) =>
{
    await next();
    var user = context.RequestServices.GetRequiredService<OurChapter.Application.Actor>().User;
    if (user != Guid.Empty && context.Response.StatusCode is 403 or 404 or 429)
    {
        await using var scope = context.RequestServices.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<OurChapterDbContext>();
        store.Audits.Add(new Audit
        {
            UserId = user,
            At = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow(),
            Action = context.Response.StatusCode == 429 ? "security.rate" : "security.denied"
        });
        await store.SaveChangesAsync(CancellationToken.None);
    }
});
app.UseMiddleware<ProblemMiddleware>();
app.UseStatusCodePages(c => ProblemMiddleware.Write(c.HttpContext, c.HttpContext.Response.StatusCode, "http." + c.HttpContext.Response.StatusCode));
if (!app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseCors(CorsPolicyNames.Default);
app.UseAuthentication();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    var actor = context.RequestServices.GetRequiredService<OurChapter.Application.Actor>();
    if (actor.User != Guid.Empty && !context.Request.Headers.ContainsKey("Accept-Language"))
    {
        var locale = System.Globalization.CultureInfo.GetCultureInfo(actor.Language);
        System.Globalization.CultureInfo.CurrentCulture = locale;
        System.Globalization.CultureInfo.CurrentUICulture = locale;
    }
    if (actor.User != Guid.Empty && context.Request.Path.StartsWithSegments("/api/v1/admin"))
    {
        var database = context.RequestServices.GetRequiredService<OurChapter.Infrastructure.Persistence.OurChapterDbContext>();
        var clock = context.RequestServices.GetRequiredService<TimeProvider>();
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        database.Audits.Add(new OurChapter.Infrastructure.Persistence.Audit
        {
            UserId = actor.User,
            At = clock.GetUtcNow(),
            Action = "admin.attempt." + context.Request.Method + "." + route
        });
        await database.SaveChangesAsync(context.RequestAborted);
    }
    await next();
});
app.UseAuthorization();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapOpenApi();
var api = app.MapGroup("/api/v1").RequireAuthorization();
api.MapGet("/locale", (OurChapter.Application.Actor actor, TimeProvider clock) =>
{
    var culture = System.Globalization.CultureInfo.CurrentUICulture;
    var local = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(actor.Zone));
    return new
    {
        actor.Language,
        actor.Zone,
        culture = culture.Name,
        direction = culture.TextInfo.IsRightToLeft ? "rtl" : "ltr",
        local,
        date = local.ToString("D", culture),
        time = local.ToString("t", culture)
    };
});
api.MapAccounts();
api.MapLibrary();
api.MapAdvanced();
api.MapBooks();
api.MapHub<BookHub>("/live", o => o.CloseOnAuthenticationExpiration = true);
api.MapPublishing();
api.MapJourney();
api.MapGovernance();
app.Run();

public partial class Program;
