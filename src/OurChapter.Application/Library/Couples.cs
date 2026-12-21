using System.Net.Mail;
using OurChapter.Application.Email;
namespace OurChapter.Application.Library;

public sealed record Personalize(string Name, Guid Photo, DateOnly Since, string? Story = null, string? Theme = null, DateOnly? SpecialDate = null, int Version = 0);
public sealed record Invite(string Email);
public sealed record Answer(string Token);
public sealed record SpaceDetails(Guid Id, string Name, Guid PhotoId, DateOnly Since, string? Story, string? Theme, DateOnly? SpecialDate, bool Active, int Version, Guid[] Partners);
public interface ISecrets { string Issue(); string Hash(string token); }
public interface IAtomic
{
    Task<T> Run<T>(Func<Task<T>> action, CancellationToken ct);
}
public sealed class Couples(IStore db, Actor actor, IAtomic atomic, IEmailOutbox mail, ISecrets secrets, TimeProvider clock) : ISlice
{
    private Task<Space> Current(CancellationToken ct) => db.Spaces.SingleAsync(x => x.Id == actor.Space && !x.Restricted, ct);
    public async Task<SpaceDetails> Get(CancellationToken ct)
    {
        var s = await Current(ct);
        return new(s.Id, s.Name, s.PhotoId, s.Since, s.Story, s.Theme, s.SpecialDate, s.Active, s.Version,
            await db.Members.Where(x => x.SpaceId == s.Id).Select(x => x.UserId).ToArrayAsync(ct));
    }
    public async Task<Receipt> Create(Personalize data, CancellationToken ct)
    {
        Require(actor.Tenant == null && !await db.Members.AnyAsync(x => x.UserId == actor.User, ct), "space.exists", 409);
        var asset = Found(await db.Assets.SingleOrDefaultAsync(x => x.Id == data.Photo && x.Kind == "photo" && x.UserId == actor.User && x.Scope == "staged", ct));
        var defaults = await db.Catalog.Where(x => x.Kind == "category" && x.Published).OrderBy(x => x.Id).ToListAsync(ct);
        Require(defaults.Count > 0, "catalog.unavailable", 503);
        var space = Space.Start(data.Name, data.Photo, data.Since);
        if (data.Story != null || data.Theme != null || data.SpecialDate != null)
            space.Edit(space.Version, data.Name, data.Photo, data.Since, data.Story, data.Theme, data.SpecialDate);
        asset.Share(actor.User, space.Id);
        db.Spaces.Add(space);
        db.Members.Add(space.Founder(actor.User));
        db.Categories.AddRange(defaults.Select((c, i) => Category.Create(space.Id, c.English, c.Arabic, null, i)));
        await db.SaveChangesAsync(ct);
        return new(space.Id, space.Version);
    }
    public async Task<Receipt> Edit(Personalize data, CancellationToken ct)
    {
        var space = await Current(ct);
        await Assets.RequireReady(db, space.Id, [data.Photo], "photo", ct);
        space.Edit(data.Version, data.Name, data.Photo, data.Since, data.Story, data.Theme, data.SpecialDate);
        await db.SaveChangesAsync(ct);
        return new(space.Id, space.Version);
    }
    public Task<Receipt> Send(Invite? data, CancellationToken ct) => atomic.Run(async () =>
    {
        var space = await Current(ct);
        var old = await db.Invitations.SingleOrDefaultAsync(x => x.SpaceId == space.Id && x.State == "pending", ct);
        var destination = data == null ? Found(old).Email : Text(data.Email, 256).ToUpperInvariant();
        Require(destination != actor.Email && MailAddress.TryCreate(destination, out var parsed) && parsed.Address == destination && !destination.Any(char.IsControl));
        if (old != null) { old.Cancel(); await db.SaveChangesAsync(ct); }
        var token = secrets.Issue();
        var item = Invitation.Issue(space, destination, secrets.Hash(token), clock.GetUtcNow());
        db.Invitations.Add(item);
        await mail.QueueAsync(new(item.Id.ToString(), destination, "OurChapter", token, "دعوة شريك / Partner invitation " + token), ct);
        return new Receipt(item.Id);
    }, ct);
    public async Task Cancel(CancellationToken ct)
    {
        Found(await db.Invitations.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.State == "pending", ct)).Cancel();
        await db.SaveChangesAsync(ct);
    }
    public async Task Respond(Answer proof, bool accept, CancellationToken ct)
    {
        var hash = secrets.Hash(Text(proof.Token, 128));
        var item = Found(await db.Invitations.SingleOrDefaultAsync(x => x.Digest == hash && x.Email == actor.Email, ct));
        var space = await db.Spaces.SingleAsync(x => x.Id == item.SpaceId, ct);
        if (accept) Require(!await db.Members.AnyAsync(x => x.UserId == actor.User, ct), "space.exists", 409);
        var member = item.Respond(space, actor.User, actor.Email, accept, clock.GetUtcNow());
        if (member != null) db.Members.Add(member);
        await db.SaveChangesAsync(ct);
    }
}
