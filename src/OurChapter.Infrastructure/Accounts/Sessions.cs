using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;
using OurChapter.Application.Accounts;
namespace OurChapter.Infrastructure.Accounts;

internal sealed partial class Accounts
{
    private async Task<bool> SecondFactor(Account user, string? code)
    {
        if (!user.TwoFactorEnabled) return true;
        if (string.IsNullOrWhiteSpace(code)) return false;
        if (await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, code)) return true;
        return (await users.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded;
    }
    public async Task<AuthPair> Login(Login data, CancellationToken ct)
    {
        if (data.Password is not { Length: > 0 and <= 128 }) throw Denied();
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var user = await users.FindByEmailAsync(Address(data.Email));
        if (user == null)
        {
            _ = users.PasswordHasher.HashPassword(new Account(), data.Password);
            throw Denied();
        }
        var locked = await users.IsLockedOutAsync(user);
        if (locked || !user.EmailConfirmed || user.Suspended || user.ErasureRequested ||
           !await users.CheckPasswordAsync(user, data.Password))
        {
            if (!locked && user.EmailConfirmed) await users.AccessFailedAsync(user);
            Record(user.Id, "login.failed");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw Denied();
        }
        if (user.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(data.SecondFactor))
                throw new Rule("auth.two_factor_required", 401);
            if (!await SecondFactor(user, data.SecondFactor))
            {
                await users.AccessFailedAsync(user);
                Record(user.Id, "login.failed");
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                throw Denied();
            }
        }
        Check(await users.ResetAccessFailedCountAsync(user));
        var session = new Session
        {
            UserId = user.Id,
            Device = Text(data.Device, 160),
            Created = Now,
            Until = data.Remember ? Now.AddDays(options.RememberDays) : Now.AddHours(options.SessionHours)
        };
        db.Sessions.Add(session);
        Record(user.Id, "login", session.Id);
        await Alert(user, ct);
        session.LastActive = Now;
        var pair = Pair(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return pair;
    }
    private AuthPair Pair(Session session)
    {
        var raw = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(48));
        db.Refreshes.Add(new Refresh { SessionId = session.Id, Digest = tokens.Digest("refresh:" + raw) });
        return new AuthPair(tokens.Access(session), raw, session.Id, session.Until);
    }
    public async Task<AuthPair> Rotate(Rotate data, CancellationToken ct)
    {
        var digest = tokens.Digest("refresh:" + Text(data.RefreshToken, 256));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var row = await db.Refreshes.AsNoTracking().SingleOrDefaultAsync(x => x.Digest == digest, ct) ?? throw Denied();
        var won = await db.Refreshes.Where(x => x.Id == row.Id && !x.Used).ExecuteUpdateAsync(u => u.SetProperty(x => x.Used, true), ct);
        var now = Now;
        var session = await db.Sessions.SingleOrDefaultAsync(x => x.Id == row.SessionId && !x.Revoked && x.Until > now, ct) ?? throw Denied();
        var user = await db.Users.SingleAsync(x => x.Id == session.UserId, ct);
        if (won != 1 || user.Suspended || user.ErasureRequested || !user.EmailConfirmed)
        {
            session.Revoked = true;
            Record(user.Id, "refresh.reuse", session.Id);
            await Alert(user, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw Denied();
        }
        session.LastActive = Now;
        var pair = Pair(session);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return pair;
    }
    private Task<int> EndSessions(Guid user, CancellationToken ct) => db.Sessions.Where(x => x.UserId == user && !x.Revoked)
        .ExecuteUpdateAsync(u => u.SetProperty(x => x.Revoked, true), ct);

    public async Task Revoke(Guid? session, CancellationToken ct)
    {
        var id = session ?? actor.Session;
        var item = Found(await db.Sessions.SingleOrDefaultAsync(x => x.Id == id && x.UserId == actor.User, ct));
        item.Revoked = true;
        Record(actor.User, "logout", id);
        await db.SaveChangesAsync(ct);
        explorer.Forget(actor.User);
    }
    public async Task RevokeSessions(bool includeCurrent, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        Require(await db.Sessions.AnyAsync(x => x.Id == actor.Session && x.UserId == actor.User && !x.Revoked && x.Until > Now, ct),
            "auth.denied", 401);
        await db.Sessions.Where(x => x.UserId == actor.User && !x.Revoked && (includeCurrent || x.Id != actor.Session))
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.Revoked, true), ct);
        Record(actor.User, includeCurrent ? "sessions.revoked" : "sessions.others");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        explorer.Forget(actor.User);
    }
    public async Task<SecuritySummary> Summary(CancellationToken ct)
    {
        var user = await Current(ct);
        var since = Now.AddMinutes(-options.SignalMinutes);
        var events = await db.Audits.Where(x => x.UserId == actor.User && x.At >= since &&
            (x.Action == "refresh.reuse" || x.Action == "login.failed" || x.Action == "reset" || x.Action == "reset.failed" || x.Action == "recovery.failed" ||
             x.Action == "security.denied" || x.Action == "security.rate" || x.Action == "permissions.changed"))
            .GroupBy(x => x.Action).Select(g => new { g.Key, Total = g.Count() }).ToListAsync(ct);
        var signals = events.Where(x => x.Key is "refresh.reuse" or "permissions.changed" or "security.rate" ||
            x.Total >= options.SignalThreshold).Select(x => x.Key).ToArray();
        return new(actor.Session, user.EmailConfirmed, user.TwoFactorEnabled,
            await users.CountRecoveryCodesAsync(user), actor.Tenant == null && await db.Members.AnyAsync(x => x.UserId == actor.User, ct),
            await Devices(ct), await History(ct), signals);
    }
    public async Task<Profile> Profile(CancellationToken ct)
    {
        var x = await Current(ct);
        Guid? avatarId = null;
        if (x.AvatarMediaId is Guid id && await db.Assets.AsNoTracking().AnyAsync(a =>
                a.Id == id && a.Kind == "photo" && a.State == "ready" && a.Deleted == null && a.Scope != "capsule" &&
                ((a.SpaceId == null && a.UserId == actor.User) || (actor.Tenant != null && a.SpaceId == actor.Tenant && a.Scope == "shared")), ct))
        {
            avatarId = id;
        }
        return new(x.Id, x.Email!, x.DisplayName, x.Language, x.Zone, x.NotifyEmail, x.TwoFactorEnabled, actor.Tenant, x.Muted, avatarId);
    }
    public async Task Update(Preferences p, CancellationToken ct)
    {
        Require(p.Language is "ar" or "en" && TimeZoneInfo.TryFindSystemTimeZoneById(p.Zone, out _));
        var user = await Current(ct);
        if (p.Muted != null)
        {
            Require(p.Muted.Length <= 12 && p.Muted.All(k => k is "book" or "memory" or "date" or "comment" or "reaction" or "rediscovery" or "joined" or "capsule"));
            user.Muted = p.Muted.Distinct().ToArray();
        }
        if (p.ClearAvatar)
        {
            user.AvatarMediaId = null;
        }
        else if (p.AvatarMediaId is Guid avatarId)
        {
            var eligible = await db.Assets.AsNoTracking().AnyAsync(a =>
                a.Id == avatarId && a.Kind == "photo" && a.State == "ready" && a.Deleted == null && a.Scope != "capsule" &&
                ((a.SpaceId == null && a.UserId == actor.User) || (actor.Tenant != null && a.SpaceId == actor.Tenant && a.Scope == "shared")), ct);
            Require(eligible, "media.unavailable", 404);
            user.AvatarMediaId = avatarId;
        }
        user.DisplayName = Text(p.DisplayName, 120); user.Language = p.Language; user.Zone = p.Zone; user.NotifyEmail = p.NotifyEmail;
        Check(await users.UpdateAsync(user));
    }
    public Task<List<DeviceInfo>> Devices(CancellationToken ct) => db.Sessions.Where(x => x.UserId == actor.User && !x.Revoked && x.Until > Now)
        .OrderByDescending(x => x.Created).Take(100).Select(x => new DeviceInfo(x.Id, x.Device, x.Created, x.Until, x.Id == actor.Session, x.LastActive)).ToListAsync(ct);
    public Task<List<SecurityEvent>> History(CancellationToken ct) => db.Audits.Where(x => x.UserId == actor.User && x.SpaceId == null && !x.Action.StartsWith("shared.") && !x.Action.StartsWith("admin.")).OrderByDescending(x => x.At)
        .Take(100).Select(x => new SecurityEvent(x.Action, x.At)).ToListAsync(ct);

    public async Task<string[]> Security(string action, Credentials data, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var user = await Current(ct);
        if (user.Suspended || user.ErasureRequested || !await db.Sessions.AnyAsync(s => s.Id == actor.Session && s.UserId == user.Id && !s.Revoked && s.Until > Now, ct)) throw Denied();
        if (!await users.CheckPasswordAsync(user, TextPassword(data.Password))) throw Denied();
        if (action == "recover-factor")
        {
            if (!user.TwoFactorEnabled || string.IsNullOrWhiteSpace(data.Code) || !(await users.RedeemTwoFactorRecoveryCodeAsync(user, data.Code)).Succeeded)
            {
                Record(user.Id, "recovery.failed");
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                throw Denied();
            }
        }
        else if (!await SecondFactor(user, data.Code)) throw Denied();
        string[] codes = [];
        switch (action)
        {
            case "password":
                Password(data.NewPassword);
                Check(await users.ChangePasswordAsync(user, data.Password, data.NewPassword!));
                break;
            case "setup":
                Require(!user.TwoFactorEnabled);
                Check(await users.ResetAuthenticatorKeyAsync(user));
                codes = [(await users.GetAuthenticatorKeyAsync(user))!];
                break;
            case "enable":
                Require(!user.TwoFactorEnabled && data.Code != null && await users.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, data.Code));
                Check(await users.SetTwoFactorEnabledAsync(user, true));
                codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
                break;
            case "recover-factor":
            case "disable":
                Require(user.TwoFactorEnabled);
                Check(await users.SetTwoFactorEnabledAsync(user, false));
                Check(await users.ResetAuthenticatorKeyAsync(user));
                _ = await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 0);
                break;
            case "codes":
                Require(user.TwoFactorEnabled);
                codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
                break;
            case "delete":
                user.ErasureRequested = true;
                db.Jobs.Add(new Job { Kind = "erase-account", Target = user.Id, UserId = user.Id, Due = Now });
                var member = await db.Set<Member>().SingleOrDefaultAsync(x => x.UserId == user.Id, ct);
                if (member != null)
                {
                    (await db.Set<Space>().SingleAsync(x => x.Id == member.SpaceId, ct)).Restrict();
                    await db.RevokeSpacePublications(member.SpaceId, ct);
                }
                await db.RevokePersonalPublications(user.Id, ct);
                Check(await users.UpdateAsync(user));
                break;
            default: throw new Rule("invalid");
        }
        if (action != "setup") await EndSessions(user.Id, ct);
        await db.Challenges.Where(x => x.UserId == user.Id && !x.Closed).ExecuteUpdateAsync(u => u.SetProperty(x => x.Closed, true), ct);
        Record(user.Id, action);
        await Alert(user, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return codes;
    }
    private static string TextPassword(string value) => value is { Length: > 0 and <= 128 } ? value : throw Denied();
}
