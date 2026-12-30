using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OurChapter.Api;
using OurChapter.Api.Configuration;
using OurChapter.Infrastructure;
using OurChapter.Infrastructure.Options;
using OurChapter.Infrastructure.Persistence;
using Swashbuckle.AspNetCore.SwaggerUI;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddExternalFile(args);
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 536_870_912; // 512 MiB ceiling matching IIS requestLimits and ZIP import cap
});
builder.Services.Configure<IISServerOptions>(o =>
{
    o.MaxRequestBodySize = 536_870_912; // Align IIS in-process limit with web.config and Kestrel
});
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
    o.OnRejected = async (context, token) =>
    {
        var ctx = context.HttpContext;
        var retrySeconds = 10;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            retrySeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        ctx.Response.Headers.RetryAfter = retrySeconds.ToString(CultureInfo.InvariantCulture);
        var group = ctx.Items.TryGetValue("rate.group", out var g) ? g as string ?? "regular" : "regular";
        var partHash = ctx.Items.TryGetValue("rate.partition", out var p) ? p as string ?? "anon" : "anon";
        var logger = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("OurChapter.RateLimit");
        logger.LogWarning("RateRejected {Method} {Route} group={Group} partition={Partition} retryAfter={RetryAfter} {Correlation}",
            ctx.Request.Method, ProblemMiddleware.RouteTemplate(ctx), group, partHash, retrySeconds, ctx.TraceIdentifier);
        if (!ctx.Response.HasStarted)
            await ProblemMiddleware.Write(ctx, StatusCodes.Status429TooManyRequests, "http.429");
    };
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var path = ctx.Request.Path.Value?.ToLowerInvariant() ?? "";
        var actor = ctx.RequestServices.GetRequiredService<OurChapter.Application.Actor>();
        var (group, permits) = path switch
        {
            _ when path.StartsWith("/api/v1/auth/reset", StringComparison.Ordinal) => ("recovery", 12),
            _ when path.StartsWith("/api/v1/auth", StringComparison.Ordinal) => ("auth", 30),
            _ when path.StartsWith("/api/v1/media/uploads", StringComparison.Ordinal) => ("uploads", 600),
            _ when path.StartsWith("/api/v1/live", StringComparison.Ordinal) => ("live", 300),
            _ when path.StartsWith("/api/v1/search", StringComparison.Ordinal) => ("search", 120),
            _ when path.Contains("generation", StringComparison.Ordinal) => ("generation", 40),
            _ when path.StartsWith("/api/v1/imports", StringComparison.Ordinal) => ("imports", 60),
            _ when path.StartsWith("/api/v1/exports", StringComparison.Ordinal) => ("exports", 60),
            _ => ("regular", 300)
        };
        var partition = actor.User == Guid.Empty ? ctx.Connection.RemoteIpAddress?.ToString() :
            group is "imports" or "generation" or "exports" ? (actor.Tenant ?? actor.User).ToString() :
            group is "uploads" or "live" ? actor.Session.ToString() : actor.User.ToString();
        ctx.Items["rate.group"] = group;
        ctx.Items["rate.partition"] = ProblemMiddleware.Pseudonym(partition);
        return RateLimitPartition.GetSlidingWindowLimiter($"{group}:{partition}", _ => new SlidingWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(1),
            SegmentsPerWindow = 6,
            PermitLimit = permits,
            QueueLimit = 0
        });
    });
});
var app = builder.Build();
_ = app.Services.GetRequiredService<Tokens>();
if (builder.Configuration.GetValue("Hosting:UseForwardedHeaders", false))
{
    var forwarded = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
    };
    app.UseForwardedHeaders(forwarded);
}
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.TryAdd("X-Content-Type-Options", "nosniff");
        headers.TryAdd("Referrer-Policy", "no-referrer");
        headers.TryAdd("X-Frame-Options", "DENY");
        headers.TryAdd("Permissions-Policy", "camera=(), geolocation=(), microphone=(self)");
        return Task.CompletedTask;
    });
    await next();
});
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

var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
var spaIndex = Path.Combine(webRoot, "index.html");
var spaEnabled = builder.Configuration.GetValue("Spa:Enabled", true) && File.Exists(spaIndex);
var swaggerUiEnabled = app.Environment.IsDevelopment() && builder.Configuration.GetValue("OpenApi:EnableSwaggerUI", true);

static bool IsPrivateAppDataPath(PathString path)
{
    if (path.StartsWithSegments("/App_Data", StringComparison.OrdinalIgnoreCase))
        return true;
    if (path.Value is { Length: > 0 } raw)
    {
        foreach (var segment in raw.Split('/', StringSplitOptions.RemoveEmptyEntries))
            if (segment.Equals("App_Data", StringComparison.OrdinalIgnoreCase))
                return true;
    }
    return false;
}

app.UseStatusCodePages(c =>
{
    var path = c.HttpContext.Request.Path;
    if (!spaEnabled || IsPrivateAppDataPath(path) || path.StartsWithSegments("/api") || path.StartsWithSegments("/health") || path.StartsWithSegments("/openapi") || path.StartsWithSegments("/swagger"))
        return ProblemMiddleware.Write(c.HttpContext, c.HttpContext.Response.StatusCode, "http." + c.HttpContext.Response.StatusCode);
    return Task.CompletedTask;
});
if (PublicOriginPolicy.RequireHttps(builder.Configuration))
{
    if (!app.Environment.IsDevelopment())
        app.UseHsts();
    app.UseHttpsRedirection();
}
app.Use(async (context, next) =>
{
    if (IsPrivateAppDataPath(context.Request.Path))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    await next();
});
const string SpaCsp =
    "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; connect-src 'self'; font-src 'self'; img-src 'self' blob: data:; media-src 'self' blob:; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
if (spaEnabled)
{
    // Physical files can still be served during development even when excluded from publish.
    app.Use(async (context, next) =>
    {
        var file = Path.GetFileName(context.Request.Path.Value);
        if (file != null && (file.StartsWith(".env", StringComparison.OrdinalIgnoreCase) ||
            file.Equals("secrets.json", StringComparison.OrdinalIgnoreCase) ||
            (file.StartsWith("appsettings", StringComparison.OrdinalIgnoreCase) && file.Contains(".json", StringComparison.OrdinalIgnoreCase))))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        await next();
    });
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = ctx =>
        {
            var reqPath = ctx.Context.Request.Path.Value ?? "";
            if (reqPath.Equals("/index.html", StringComparison.OrdinalIgnoreCase) ||
                reqPath.Equals("/push-worker.js", StringComparison.OrdinalIgnoreCase) ||
                reqPath.Equals("/app-config.json", StringComparison.OrdinalIgnoreCase) ||
                reqPath.StartsWith("/i18n/", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
            }
            else
            {
                ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            }
            if (reqPath.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Context.Response.Headers.TryAdd("Content-Security-Policy", SpaCsp);
            }
        }
    });
}
if (swaggerUiEnabled)
{
    app.UseSwaggerUI(options =>
    {
        options.RoutePrefix = "swagger";
        options.SwaggerEndpoint("/openapi/v1.json", "OurChapter API v1");
        options.DocumentTitle = "OurChapter API Documentation";
        options.EnableTryItOutByDefault();
        options.EnableFilter();
        options.DisplayRequestDuration();
        options.EnableDeepLinking();
        options.DocExpansion(DocExpansion.None);
    });
}
app.UseCors(CorsPolicyNames.Default);
app.Use(async (context, next) =>
{
    var request = context.Request;
    if (request.Path.StartsWithSegments("/api/v1/books") && request.ContentType?.StartsWith("application/json", StringComparison.OrdinalIgnoreCase) == true)
    {
        const long limit = 16_000_000;
        if (request.ContentLength > limit) { context.Response.StatusCode = 413; return; }
        if (context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
            feature.MaxRequestBodySize = limit;
    }
    // A legacy printed address only navigates on an HTML document request. API fetches remain authenticated JSON.
    if (HttpMethods.IsGet(request.Method) && request.Path.StartsWithSegments("/api/v1/qr", out var tail) &&
        Guid.TryParseExact(tail.Value?.Trim('/'), "D", out var id) &&
        request.Headers["Sec-Fetch-Dest"] == "document" && request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.Redirect("/qr/" + id);
        return;
    }
    await next();
});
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
if (app.Environment.IsDevelopment() || builder.Configuration.GetValue("OpenApi:Enabled", false))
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

if (spaEnabled)
{
    app.MapFallback(async context =>
    {
        var path = context.Request.Path;
        if ((!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) ||
            IsPrivateAppDataPath(path) ||
            path.StartsWithSegments("/api") ||
            path.StartsWithSegments("/health") ||
            path.StartsWithSegments("/openapi") ||
            path.StartsWithSegments("/swagger") ||
            Path.HasExtension(path.Value))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            if (path.StartsWithSegments("/api"))
                await ProblemMiddleware.Write(context, StatusCodes.Status404NotFound, "http.404");
            return;
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";
        context.Response.Headers.TryAdd("Content-Security-Policy", SpaCsp);
        await context.Response.SendFileAsync(spaIndex, context.RequestAborted);
    }).AllowAnonymous();
}

app.Run();

public partial class Program;
