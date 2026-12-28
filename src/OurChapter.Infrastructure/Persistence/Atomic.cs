using OurChapter.Application.Library;
using OurChapter.Infrastructure.Options;
namespace OurChapter.Infrastructure.Persistence;

internal sealed class Atomic(OurChapterDbContext db, Actor actor, Access access) : IAtomic
{
    public async Task<T> Run<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        if (actor.User != Guid.Empty)
        {
            var tenant = actor.Tenant;
            var email = actor.Email;
            if (!await access.Bind(actor.User, actor.Session, ct) || actor.Tenant != tenant || actor.Email != email)
                throw new Rule("auth.denied", 401);
        }
        var value = await action();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return value;
    }
}
internal sealed class Secrets(Tokens tokens, IConfiguration configuration) : ISecrets
{
    public string InvitationLink(string token)
    {
        Require(PublicOriginPolicy.TryValidate(configuration, out var uri), "origin.invalid", 503);
        return uri!.GetLeftPart(UriPartial.Authority) + "/invite#token=" + token;
    }
    public string Issue() => Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    public string Hash(string token) => tokens.Digest("invite:" + token);
}
