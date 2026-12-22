using OurChapter.Application.Publishing;
using OurChapter.Application.Books;
namespace OurChapter.Application.Journey;

public sealed record InteractionInput(string Resource, Guid Target, string Kind, string? Body = null, Guid? Parent = null);
public sealed record InteractionView(Guid Id, Guid UserId, string Kind, string? Body, Guid? Parent, DateTimeOffset At);
public sealed record NoticeView(Guid Id, Guid Source, string Message, bool Read, DateTimeOffset At, string Kind, Guid? Resource);
public sealed class Interactions(IStore db, Actor actor, TimeProvider clock, IRealtime realtime, Library.IAtomic atomic) : ISlice
{
    private async Task Check(Guid target, string resource, CancellationToken ct)
    {
        Require(resource is "memory" or "book" && await Publishing.Publishing.Available(db, actor.Space, resource, target, ct), "missing", 404);
    }
    public async Task<Receipt> Create(InteractionInput data, CancellationToken ct)
    {
        var created = await atomic.Run(async () =>
        {
            await Check(data.Target, data.Resource, ct);
            Require(data.Kind is "comment" or "reaction" or "favorite" or "shared-favorite");
            Require(data.Parent == null || await db.Interactions.AnyAsync(x => x.Id == data.Parent && x.Kind == "comment" && x.SpaceId == actor.Space &&
                x.Target == data.Target && x.Resource == data.Resource, ct), "parent.invalid");
            var value = data.Kind switch { "comment" => Text(data.Body, 4000), "reaction" => Text(data.Body, 32), _ => null };
            var row = new Interaction
            {
                SpaceId = actor.Space,
                UserId = actor.User,
                Kind = data.Kind,
                Resource = data.Resource,
                Target = data.Target,
                Body = value,
                Owner = data.Kind == "shared-favorite" ? Guid.Empty : actor.User,
                Parent = data.Parent,
                At = clock.GetUtcNow()
            };
            db.Interactions.Add(row);
            if (data.Kind == "reaction") await Activity.Partner(db, actor, "reaction", data.Target, clock.GetUtcNow(), ct);
            if (data.Kind == "comment")
            {
                var partners = await db.Members.Where(x => x.SpaceId == actor.Space && x.UserId != actor.User).Select(x => x.UserId).ToListAsync(ct);
                foreach (var partner in partners)
                    db.Jobs.Add(new Job { Kind = "comment", Target = row.Id, SpaceId = actor.Space, UserId = partner, Due = clock.GetUtcNow() });
            }
            return row.Id;
        }, ct);
        if (data.Kind != "favorite") await realtime.Publish(new(actor.Space, data.Target, 1, data.Kind), ct);
        return new(created);
    }
    public async Task<List<InteractionView>> List(Guid target, string resource, int offset, CancellationToken ct)
    {
        await Check(target, resource, ct);
        return await db.Interactions.Where(x => x.SpaceId == actor.Space && x.Target == target && x.Resource == resource &&
            (x.Kind != "favorite" || x.UserId == actor.User)).OrderByDescending(x => x.At).ThenBy(x => x.Id)
            .Skip(Math.Max(offset, 0)).Take(50).Select(x => new InteractionView(x.Id, x.UserId, x.Kind, x.Body, x.Parent, x.At)).ToListAsync(ct);
    }
    public Task Remove(Guid id, CancellationToken ct) => atomic.Run(async () =>
    {
        var item = Found(await db.Interactions.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id &&
            (x.UserId == actor.User || x.Kind == "shared-favorite"), ct));
        await Check(item.Target, item.Resource, ct);
        Require(!await db.Interactions.AnyAsync(x => x.Parent == id, ct), "dependency", 409);
        db.Interactions.Remove(item);
        return true;
    }, ct);
    public async Task<List<NoticeView>> Inbox(bool unread, int offset, CancellationToken ct)
    {
        var list = await Mine.Where(x => !unread || !x.Read)
            .OrderByDescending(x => x.At).Skip(Math.Max(offset, 0)).Take(50).ToListAsync(ct);
        return list.Select(x => new NoticeView(x.Id, x.Source, Messages.Describe(x.Kind, actor.Language), x.Read, x.At, x.Kind, x.Resource)).ToList();
    }
    internal IQueryable<Notice> Mine => db.Notices.Where(x => x.UserId == actor.User && (x.SpaceId == actor.Tenant || x.SpaceId == Guid.Empty) &&
        !actor.Muted.Contains(x.Kind == "capsule-author" ? "capsule" : x.Kind));
    public Task<int> Unread(CancellationToken ct) => Mine.CountAsync(x => !x.Read, ct);
    public Task<int> ReadAll(CancellationToken ct) => Mine.Where(x => !x.Read).ExecuteUpdateAsync(x => x.SetProperty(n => n.Read, true), ct);
    public Task<int> Dismiss(Guid id, CancellationToken ct) => Mine.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
    public async Task Read(Guid id, CancellationToken ct)
    {
        Found(await db.Notices.SingleOrDefaultAsync(x => (x.SpaceId == actor.Tenant || x.SpaceId == Guid.Empty) && x.UserId == actor.User && x.Id == id, ct)).Acknowledge();
        await db.SaveChangesAsync(ct);
    }
}
public static class Messages
{
    public static string Describe(string kind, string language) => (kind, language) switch
    {
        ("capsule" or "capsule-author", "ar") => "حان موعد فتح كبسولة الزمن",
        ("capsule" or "capsule-author", _) => "Your time capsule is ready",
        ("security", "ar") => "نشاط أمني جديد في حسابك",
        ("security", _) => "New account security activity",
        ("export", "ar") => "ملف التصدير جاهز",
        ("export", _) => "Your export is ready",
        ("joined", "ar") => "انضم شريكك إلى المساحة",
        ("joined", _) => "Your partner joined the space",
        ("memory", "ar") => "تحديث في الذكريات",
        ("memory", _) => "Your shared memories have changed",
        ("book", "ar") => "تحديث في الكتب",
        ("book", _) => "Your book has changed",
        ("reaction", "ar") => "لديك تفاعل جديد",
        ("reaction", _) => "You have a new reaction",
        ("approval", "ar") => "طلب حذف بانتظار موافقتك",
        ("approval", _) => "A deletion request needs your approval",
        ("rediscovery", "ar") => "لديك ذكريات في هذا اليوم",
        ("rediscovery", _) => "You have memories from this day",
        ("date", "ar") => "اليوم ذكرى خاصة",
        ("date", _) => "Today is a special date",
        (_, "ar") => "لديك تعليق جديد",
        _ => "You have a new comment"
    };
}
