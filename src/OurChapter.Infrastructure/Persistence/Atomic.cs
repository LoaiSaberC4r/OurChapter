using OurChapter.Application.Library;
namespace OurChapter.Infrastructure.Persistence;

internal sealed class Atomic(OurChapterDbContext db) : IAtomic
{
    public async Task<T> Run<T>(Func<Task<T>> action, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var value = await action();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return value;
    }
}
internal sealed class Secrets(Tokens tokens) : ISecrets
{
    public string Issue() => Microsoft.IdentityModel.Tokens.Base64UrlEncoder.Encode(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    public string Hash(string token) => tokens.Digest("invite:" + token);
}
