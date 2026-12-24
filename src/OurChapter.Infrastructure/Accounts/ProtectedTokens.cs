using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;

namespace OurChapter.Infrastructure.Accounts;

// Identity owns the authenticator and recovery-code lifecycle. Bind protected
// token values to their exact row so rows cannot be swapped between accounts.
internal sealed class ProtectedTokens(OurChapterDbContext db, IDataProtectionProvider keys, IdentityErrorDescriber errors)
    : UserOnlyStore<Account, OurChapterDbContext, Guid>(db, errors)
{
    private const string Prefix = "oc:protected:v1:";
    private IDataProtector Protector(Guid user, string provider, string name) =>
        keys.CreateProtector("OurChapter.Identity.v1", user.ToString("N"), provider, name);

    public override Task SetTokenAsync(Account user, string loginProvider, string name, string? value, CancellationToken ct) =>
        base.SetTokenAsync(user, loginProvider, name, value == null ? null :
            Prefix + Protector(user.Id, loginProvider, name).Protect(value), ct);

    public override async Task<string?> GetTokenAsync(Account user, string loginProvider, string name, CancellationToken ct)
    {
        var value = await base.GetTokenAsync(user, loginProvider, name, ct);
        if (value == null || !value.StartsWith(Prefix, StringComparison.Ordinal)) return value;
        return Protector(user.Id, loginProvider, name).Unprotect(value[Prefix.Length..]);
    }

    public async Task ProtectLegacy(CancellationToken ct)
    {
        // Compare the previous value in SQL. A concurrent redemption or reset always wins.
        var batch = await Context.UserTokens.AsNoTracking().Where(t => t.Value != null && !t.Value.StartsWith(Prefix))
            .OrderBy(t => t.UserId).ThenBy(t => t.LoginProvider).ThenBy(t => t.Name).Take(100).ToListAsync(ct);
        foreach (var row in batch)
        {
            var value = Prefix + Protector(row.UserId, row.LoginProvider, row.Name).Protect(row.Value!);
            await Context.UserTokens.Where(t => t.UserId == row.UserId && t.LoginProvider == row.LoginProvider &&
                t.Name == row.Name && EF.Functions.Collate(t.Value!, "Latin1_General_100_BIN2") == row.Value)
                .ExecuteUpdateAsync(u => u.SetProperty(t => t.Value, value), ct);
        }
    }
}
