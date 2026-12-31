using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using OurChapter.Application.Governance;
namespace OurChapter.Infrastructure;

public sealed class SecurityOptions
{
    public int SignalMinutes { get; init; } = 30;
    public int SignalThreshold { get; init; } = 3;
    public int AccessMinutes { get; init; } = 10;
    public int SessionHours { get; init; } = 24;
    public int RememberDays { get; init; } = 30;
    public int CodeMinutes { get; init; } = 10;
    public int CooldownSeconds { get; init; } = 60;
    public int Attempts { get; init; } = 5;
    public int Digits { get; init; } = 6;
    public int MinPassword { get; init; } = 12;
}
public sealed class Tokens(IConfiguration configuration, TimeProvider time, SecurityOptions options)
{
    private readonly SymmetricSecurityKey key = Key(configuration);
    private static SymmetricSecurityKey Key(IConfiguration config)
    {
        byte[] bytes;
        try { bytes = Convert.FromBase64String(config["Security:SigningKey"] ?? ""); }
        catch (FormatException) { throw new InvalidOperationException("Set Security:SigningKey to valid Base64."); }
        if (bytes.Length < 32) throw new InvalidOperationException("Security:SigningKey requires at least 32 random bytes.");
        return new SymmetricSecurityKey(bytes);
    }
    public TokenValidationParameters Validation => new()
    {
        ValidIssuer = "OurChapter",
        ValidAudience = "OurChapter.Api",
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.Zero,
        ValidateLifetime = true,
        ValidateAudience = true,
        ValidateIssuer = true,
        NameClaimType = "sub"
    };
    public string Access(Session s) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "OurChapter",
        Audience = "OurChapter.Api",
        Subject = new ClaimsIdentity([new Claim("sub", s.UserId.ToString()), new Claim("sid", s.Id.ToString())]),
        Expires = time.GetUtcNow().AddMinutes(options.AccessMinutes).UtcDateTime,
        SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
    });
    public string Digest(string value) => Convert.ToHexString(HMACSHA256.HashData(key.Key, System.Text.Encoding.UTF8.GetBytes(value)));
}

public sealed partial class Access(OurChapterDbContext db, Actor actor, TimeProvider time)
{
    private partial Task<Guid?> Membership(Guid user, CancellationToken ct);
    public async Task<bool> Bind(Guid user, Guid session, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == user && !x.Suspended && !x.ErasureRequested && x.EmailConfirmed &&
            db.Sessions.Any(s => s.Id == session && s.UserId == user && !s.Revoked && s.Until > now), ct);
        if (account is null) return false;
        actor.Preferences(account.Muted);
        actor.Bind(user, session, await Membership(user, ct), account.NormalizedEmail!, account.Language, account.Zone);
        return true;
    }
    public async Task Validate(TokenValidatedContext context)
    {
        if (!Guid.TryParse(context.Principal?.FindFirstValue("sub"), out var id)
           || !Guid.TryParse(context.Principal?.FindFirstValue("sid"), out var session)
           || !await Bind(id, session, context.HttpContext.RequestAborted))
        { context.Fail("revoked"); return; }
        var identity = (ClaimsIdentity)context.Principal!.Identity!;
        foreach (var stale in identity.FindAll(AdminPermissions.ClaimType).ToArray())
            identity.RemoveClaim(stale);
        foreach (var claim in await db.UserClaims.AsNoTracking()
            .Where(x => x.UserId == id && x.ClaimType == AdminPermissions.ClaimType)
            .Select(x => x.ClaimValue)
            .ToListAsync(context.HttpContext.RequestAborted))
            if (claim != null) identity.AddClaim(new Claim(AdminPermissions.ClaimType, claim));
    }
}
