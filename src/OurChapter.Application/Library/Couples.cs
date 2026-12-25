using System.Net.Mail;
using OurChapter.Application.Email;
namespace OurChapter.Application.Library;

public sealed record Personalize(string Name, Guid Photo, DateOnly? Since = null, string? Story = null, string? Theme = null, DateOnly? SpecialDate = null, int Version = 0, DateOnly? Engagement = null, DateOnly? Wedding = null, string? Color = null);
public sealed record Invite(string Email);
public sealed record Answer(string Token);
public sealed record SpaceDetails(Guid Id, string Name, Guid PhotoId, DateOnly? Since, string? Story, string? Theme, DateOnly? SpecialDate, bool Active, int Version, Guid[] Partners, DateOnly? Engagement, DateOnly? Wedding, string? Color);
public sealed record PendingInvitation(bool HasPendingInvitation, string? Email, DateTimeOffset? CreatedAt, DateTimeOffset? ExpiresAt);
public interface ISecrets { string Issue(); string Hash(string token); string InvitationLink(string token); }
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
            await db.Members.Where(x => x.SpaceId == s.Id).Select(x => x.UserId).ToArrayAsync(ct), s.Engagement, s.Wedding, s.Color);
    }
    public Task<Receipt> Create(Personalize data, CancellationToken ct) => atomic.Run(async () =>
    {
        Require(actor.Tenant == null && !await db.Members.AnyAsync(x => x.UserId == actor.User, ct), "space.exists", 409);
        var asset = Found(await db.Assets.SingleOrDefaultAsync(x => x.Id == data.Photo && x.Kind == "photo" && x.UserId == actor.User && x.Scope == "staged", ct));
        var defaults = await db.Catalog.Where(x => x.Kind == "category" && x.Published).OrderBy(x => x.Id).ToListAsync(ct);
        Require(defaults.Count > 0, "catalog.unavailable", 503);
        var space = Space.Start(data.Name, data.Photo, data.Since);
        if (data.Story != null || data.Theme != null || data.SpecialDate != null || data.Engagement != null || data.Wedding != null || data.Color != null)
            space.Edit(space.Version, data.Name, data.Photo, data.Since, data.Story, data.Theme, data.SpecialDate, data.Engagement, data.Wedding, data.Color);
        asset.Share(actor.User, space.Id);
        db.Spaces.Add(space);
        db.Members.Add(space.Founder(actor.User));
        db.Categories.AddRange(defaults.Select((c, i) => Category.Copy(space.Id, c, i)));
        return new Receipt(space.Id, space.Version);
    }, ct);
    public Task<Receipt> Edit(Personalize data, CancellationToken ct) => atomic.Run(async () =>
    {
        var space = await Current(ct);
        await Assets.RequireReady(db, space.Id, [data.Photo], "photo", ct);
        space.Edit(data.Version, data.Name, data.Photo, data.Since, data.Story, data.Theme, data.SpecialDate, data.Engagement, data.Wedding, data.Color);
        return new Receipt(space.Id, space.Version);
    }, ct);
    public async Task<PendingInvitation> PendingInvitation(CancellationToken ct)
    {
        var spaceId = actor.Space;
        var now = clock.GetUtcNow();
        var row = await (
            from s in db.Spaces.AsNoTracking()
            join m in db.Members.AsNoTracking() on s.Id equals m.SpaceId
            where s.Id == spaceId && !s.Restricted && m.UserId == actor.User
            select new
            {
                s.Active,
                m.Slot,
                Pending = db.Invitations.AsNoTracking()
                    .Where(i => i.SpaceId == s.Id && i.State == "pending" && i.Until > now)
                    .Select(i => new { i.Email, i.Until })
                    .FirstOrDefault()
            }).SingleOrDefaultAsync(ct) ?? throw new Rule("space.required", 403);
        return !row.Active && row.Slot == 1 && row.Pending is { } pending
            ? new(true, pending.Email, null, pending.Until)
            : new(false, null, null, null);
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
        await mail.QueueAsync(new(item.Id.ToString(), destination, "OurChapter", System.Net.WebUtility.HtmlEncode(secrets.InvitationLink(token)), "دعوة شريك / Partner invitation " + secrets.InvitationLink(token) + " " + token), ct);
        return new Receipt(item.Id);
    }, ct);
    public Task Cancel(CancellationToken ct) => atomic.Run(async () =>
    {
        Found(await db.Invitations.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.State == "pending", ct)).Cancel();
        return true;
    }, ct);
    public Task Respond(Answer proof, bool accept, CancellationToken ct) => atomic.Run(async () =>
    {
        var hash = secrets.Hash(Text(proof.Token, 128));
        var item = Found(await db.Invitations.SingleOrDefaultAsync(x => x.Digest == hash && x.Email == actor.Email, ct));
        var space = await db.Spaces.SingleAsync(x => x.Id == item.SpaceId, ct);
        if (accept) Require(!await db.Members.AnyAsync(x => x.UserId == actor.User, ct), "space.exists", 409);
        var member = item.Respond(space, actor.User, actor.Email, accept, clock.GetUtcNow());
        if (member != null)
        {
            db.Members.Add(member);
            var recipient = await db.Members.Where(m => m.SpaceId == space.Id).Select(m => m.UserId).SingleAsync(ct);
            db.Notices.Add(new Notice { UserId = recipient, SpaceId = space.Id, Source = item.Id, Kind = "joined", At = clock.GetUtcNow() });
        }
        return true;
    }, ct);
}
