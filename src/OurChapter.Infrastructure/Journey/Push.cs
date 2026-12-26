using Microsoft.AspNetCore.DataProtection;
using Microsoft.IdentityModel.Tokens;
using OurChapter.Application.Journey;
using System.Text.Json;
namespace OurChapter.Infrastructure.Journey;

public sealed class Subscription : Entity
{
    public required Guid UserId { get; init; }
    public required string Key { get; init; }
    public required string ProtectedData { get; set; }
}
internal sealed class Push(OurChapterDbContext db, Actor actor, IDataProtectionProvider provider, Tokens tokens, IConfiguration config) : IPush
{
    public PushConfiguration Configuration() => new(
        config.GetSection("Push:AllowedHosts").GetChildren().Any() &&
        !string.IsNullOrWhiteSpace(config["Push:PrivateKey"]) && !string.IsNullOrWhiteSpace(config["Push:Subject"])
            ? config["Push:PublicKey"] : null);
    public async Task<Receipt> OptIn(Subscribe input, CancellationToken ct)
    {
        var allowed = config.GetSection("Push:AllowedHosts").Get<string[]>() ?? [];
        Require(allowed.Length > 0 && !string.IsNullOrWhiteSpace(config["Push:PublicKey"]) &&
            !string.IsNullOrWhiteSpace(config["Push:PrivateKey"]) && !string.IsNullOrWhiteSpace(config["Push:Subject"]), "push.disabled", 503);
        Require(Uri.TryCreate(Text(input.Endpoint, 2048), UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            uri.UserInfo == "" && uri.Fragment == "" && uri.IsDefaultPort && allowed.Contains(uri.IdnHost, StringComparer.OrdinalIgnoreCase), "push.endpoint");
        try
        {
            Require(Base64UrlEncoder.DecodeBytes(Text(input.P256dh, 100)).Length == 65 &&
                Base64UrlEncoder.DecodeBytes(Text(input.Auth, 32)).Length == 16, "push.invalid");
        }
        catch (FormatException) { throw new Rule("push.invalid"); }
        var key = tokens.Digest("push:" + input.Endpoint);
        var existing = await db.Set<Subscription>().SingleOrDefaultAsync(x => x.Key == key && x.UserId == actor.User, ct);
        var data = provider.CreateProtector("OurChapter.Push", actor.User.ToString(), key).Protect(JsonSerializer.Serialize(input));
        if (existing == null)
        {
            existing = new Subscription { UserId = actor.User, Key = key, ProtectedData = data };
            db.Add(existing);
        }
        else existing.ProtectedData = data;
        await db.SaveChangesAsync(ct);
        return new(existing.Id);
    }
    public async Task OptOut(Guid id, CancellationToken ct)
    {
        await db.Set<Subscription>().Where(x => x.Id == id && x.UserId == actor.User).ExecuteDeleteAsync(ct);
    }
}
