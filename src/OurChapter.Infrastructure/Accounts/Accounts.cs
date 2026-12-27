using System.Net.Mail;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using OurChapter.Application.Accounts;
using OurChapter.Application.Email;
using System.Globalization;
using System.Text;
namespace OurChapter.Infrastructure.Accounts;

internal sealed partial class Accounts(OurChapterDbContext db, UserManager<Account> users, Actor actor, TimeProvider time,
    Tokens tokens, SecurityOptions options, IEmailOutbox outbox, ExplorerCache explorer) : IAccounts
{
    private DateTimeOffset Now => time.GetUtcNow();
    private static Rule Denied() => new("auth.denied", 401);
    private static string Address(string value)
    {
        var email = Text(value, 256);
        Require(MailAddress.TryCreate(email, out var parsed) && parsed.Address == email && !email.Any(char.IsControl), "email.invalid");
        return email.ToUpperInvariant();
    }
    private void Password(string? password) => Require(password != null && password.Length >= options.MinPassword && password.Length <= 128, "password.invalid");
    private static void Check(IdentityResult result) => Require(result.Succeeded, "account.invalid");
    private void Record(Guid user, string action, Guid? target = null) => db.Audits.Add(new Audit { UserId = user, Target = target, At = Now, Action = action });
    private Task<Account> Current(CancellationToken ct) => db.Users.SingleAsync(x => x.Id == actor.User, ct);
    private Task Alert(Account user, CancellationToken ct)
    {
        db.Notices.Add(new Notice { UserId = user.Id, Kind = "security", At = Now, Source = Guid.NewGuid() });
        return Mail(user.Email!, user.Language == "ar" ? "نشاط أمني جديد في حسابك" : "New account security activity", ct);
    }
    private Task Mail(string to, string body, CancellationToken ct) => outbox.QueueAsync(new QueueEmailMessage(
        Guid.NewGuid().ToString("N"), to, "OurChapter", System.Net.WebUtility.HtmlEncode(body), body), ct);

    public async Task Register(Register data, CancellationToken ct)
    {
        var email = Address(data.Email);
        Password(data.Password);
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new Account { Id = Guid.CreateVersion7(), Email = email, UserName = email, Language = data.Language, LockoutEnabled = true };
            var result = await users.CreateAsync(user, data.Password);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(x => x.Code.StartsWith("Duplicate", StringComparison.Ordinal))) return;
                Check(result);
            }
            await Issue(user, "verify", email, ct);
        }
        else
        {
            _ = users.PasswordHasher.HashPassword(user, data.Password);
        }
    }

    public async Task Send(string purpose, string email, CancellationToken ct)
    {
        email = Address(email);
        var user = purpose == "change" ? await Current(ct) : await users.FindByEmailAsync(email);
        if (user is null || user.Suspended || user.ErasureRequested || (purpose == "verify") == user.EmailConfirmed) return;
        if (purpose == "change" && await users.FindByEmailAsync(email) != null) return;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Issue(user, purpose, email, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
    private async Task Issue(Account user, string purpose, string email, CancellationToken ct)
    {
        var now = Now;
        var recent = now.AddSeconds(-options.CooldownSeconds);
        var hour = now.AddHours(-1);
        var prior = db.Challenges.Where(x => x.UserId == user.Id && x.Purpose == purpose);
        if (await prior.AnyAsync(x => x.Issued > recent, ct) || await db.Challenges.CountAsync(x => x.Destination == email && x.Issued > hour, ct) >= 10) return;
        await prior.Where(x => !x.Closed).ExecuteUpdateAsync(u => u.SetProperty(x => x.Closed, true), ct);
        var code = RandomNumberGenerator.GetInt32((int)Math.Pow(10, options.Digits)).ToString("D" + options.Digits, CultureInfo.InvariantCulture);
        var challenge = new Challenge { UserId = user.Id, Destination = email, Purpose = purpose, Digest = "", Issued = now, Until = now.AddMinutes(options.CodeMinutes) };
        challenge.Digest = tokens.Digest($"{purpose}:{challenge.Id}:{code}");
        db.Challenges.Add(challenge);
        var label = (user.Language, purpose) switch
        {
            ("ar", "reset") => "إعادة تعيين كلمة المرور",
            ("ar", "change") => "تغيير البريد الإلكتروني",
            ("ar", _) => "تأكيد البريد الإلكتروني",
            (_, "reset") => "Password reset",
            (_, "change") => "Change email",
            _ => "Verify email"
        };
        await Mail(email, $"{label} {code}", ct);
    }
    public async Task Verify(string purpose, Proof proof, CancellationToken ct)
    {
        var email = Address(proof.Email);
        if (purpose == "reset") Password(proof.NewPassword);
        var now = Now;
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var user = purpose == "change" ? await Current(ct) : await users.FindByEmailAsync(email);
        if (user is null || user.Suspended || user.ErasureRequested) throw Denied();
        var challenge = await db.Challenges.SingleOrDefaultAsync(x => x.UserId == user.Id && x.Destination == email &&
            x.Purpose == purpose && !x.Closed && x.Until > now && x.Attempts < options.Attempts, ct) ?? throw Denied();
        var digest = tokens.Digest($"{purpose}:{challenge.Id}:{proof.Code}");
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(digest), Encoding.ASCII.GetBytes(challenge.Digest)))
        {
            challenge.Attempts++;
            Record(user.Id, purpose + ".failed");
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw Denied();
        }
        challenge.Closed = true;
        await db.SaveChangesAsync(ct);
        if (purpose == "reset")
        {
            Check(await users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), proof.NewPassword!));
        }
        else
        {
            if (purpose == "change")
            {
                await Alert(user, ct);
                user.Email = email; user.UserName = email;
                Check(await users.UpdateSecurityStampAsync(user));
            }
            user.EmailConfirmed = true;
            Check(await users.UpdateAsync(user));
        }
        await db.Challenges.Where(x => x.UserId == user.Id && !x.Closed).ExecuteUpdateAsync(u => u.SetProperty(x => x.Closed, true), ct);
        await EndSessions(user.Id, ct);
        Record(user.Id, purpose);
        if (purpose != "verify") await Alert(user, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
