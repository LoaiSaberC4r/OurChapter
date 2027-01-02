using OurChapter.Application.Publishing;
using OurChapter.Application.Books;
namespace OurChapter.Application.Journey;

public sealed record InteractionInput(string Resource, Guid Target, string Kind, string? Body = null, Guid? Parent = null, int? Version = null, Guid? MediaId = null);
public sealed record CommentEdit(int Version, string? Body = null, Guid? MediaId = null, bool ClearMedia = false);
public sealed record InteractionView(Guid Id, Guid UserId, string Kind, string? Body, Guid? Parent, DateTimeOffset At, int Version, DateTimeOffset? Edited, string? Author, Guid? AuthorAvatarId = null, Guid? MediaId = null);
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
            Require(data.Parent == null || data.Kind == "comment" && await db.Interactions.AnyAsync(x => x.Id == data.Parent && (x.Body != null || x.MediaId != null) && x.Kind == "comment" && x.SpaceId == actor.Space &&
                x.Target == data.Target && x.Resource == data.Resource, ct), "parent.invalid");
            string? value;
            Guid? mediaId = null;
            if (data.Kind == "comment")
            {
                if (data.MediaId is Guid attached)
                {
                    await Library.Assets.RequireReady(db, actor.Space, [attached], "photo", ct);
                    mediaId = attached;
                }
                value = string.IsNullOrWhiteSpace(data.Body) ? null : Text(data.Body, 4000);
                Require(value != null || mediaId != null, "comment.empty");
            }
            else
            {
                Require(data.MediaId == null, "media.unsupported");
                value = data.Kind == "reaction" ? Text(data.Body, 32) : null;
            }
            if (data.Kind != "comment")
            {
                if (data.Kind == "reaction")
                    Require(value is "❤️" or "😍" or "😂" or "🥹" or "👏" or "👍" or "😮" or "💕", "reaction.invalid");
                var existing = await db.Interactions.SingleOrDefaultAsync(i => i.SpaceId == actor.Space && i.Target == data.Target &&
                    i.Resource == data.Resource && i.Kind == data.Kind && (data.Kind == "shared-favorite" || i.UserId == actor.User), ct);
                if (existing != null)
                {
                    if (data.Kind == "reaction" && existing.Body != value)
                    {
                        existing.Amend(data.Version ?? 0, value, clock.GetUtcNow());
                        await Activity.Partner(db, actor, "reaction", data.Target, clock.GetUtcNow(), ct);
                    }
                    return new Receipt(existing.Id, existing.Version);
                }
                Require(data.Version == null, "conflict", 409);
            }
            var row = new Interaction
            {
                SpaceId = actor.Space,
                UserId = actor.User,
                Kind = data.Kind,
                Resource = data.Resource,
                Target = data.Target,
                Body = value,
                MediaId = mediaId,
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
            return new Receipt(row.Id, row.Version);
        }, ct);
        if (data.Kind != "favorite") await realtime.Publish(new(actor.Space, data.Target, 1, data.Kind), ct);
        return created;
    }
    public async Task<List<InteractionView>> List(Guid target, string resource, int offset, CancellationToken ct)
    {
        await Check(target, resource, ct);
        var rows = await db.Interactions.AsNoTracking().Where(x => x.SpaceId == actor.Space && x.Target == target && x.Resource == resource &&
            (x.Kind != "favorite" || x.UserId == actor.User)).OrderByDescending(x => x.At).ThenBy(x => x.Id)
            .Skip(Math.Max(offset, 0)).Take(50).ToListAsync(ct);
        var userIds = rows.Select(x => x.UserId).Distinct().ToArray();
        var names = await db.MemberDisplayNames(actor.Space, userIds, ct);
        var avatars = await db.MemberAvatars(actor.Space, userIds, ct);
        var mediaIds = rows.Where(x => x.MediaId != null).Select(x => x.MediaId!.Value).Distinct().ToArray();
        var readyMedia = mediaIds.Length == 0
            ? new HashSet<Guid>()
            : (await db.Assets.AsNoTracking()
                .Where(a => a.SpaceId == actor.Space && a.Scope == "shared" && a.Kind == "photo" && a.State == "ready" && a.Deleted == null && mediaIds.Contains(a.Id))
                .Select(a => a.Id)
                .ToListAsync(ct)).ToHashSet();
        return rows.Select(x => new InteractionView(
            x.Id,
            x.UserId,
            x.Kind,
            x.Body,
            x.Parent,
            x.At,
            x.Version,
            x.Edited,
            names.GetValueOrDefault(x.UserId),
            avatars.TryGetValue(x.UserId, out var avatarId) ? avatarId : null,
            x.MediaId is Guid mid && readyMedia.Contains(mid) ? mid : null)).ToList();
    }
    public async Task<Receipt> Edit(Guid id, CommentEdit input, CancellationToken ct)
    {
        var item = await atomic.Run(async () =>
        {
            var row = Found(await db.Interactions.SingleOrDefaultAsync(x => x.SpaceId == actor.Space &&
                x.Id == id && x.Kind == "comment" && x.UserId == actor.User, ct));
            await Check(row.Target, row.Resource, ct);
            var text = string.IsNullOrWhiteSpace(input.Body) ? null : Text(input.Body, 4000);
            Guid? nextMedia = input.ClearMedia ? null : (input.MediaId ?? row.MediaId);
            if (!input.ClearMedia && input.MediaId is Guid updatedMedia && updatedMedia != row.MediaId)
            {
                await Library.Assets.RequireReady(db, actor.Space, [updatedMedia], "photo", ct);
            }
            Require(text != null || nextMedia != null, "comment.empty");
            row.Amend(input.Version, text, clock.GetUtcNow(), input.MediaId, input.ClearMedia);
            return row;
        }, ct);
        await realtime.Publish(new(actor.Space, item.Target, 1, item.Kind), ct);
        return new(item.Id, item.Version);
    }
    public async Task Remove(Guid id, int? version, CancellationToken ct)
    {
        var item = await atomic.Run(async () =>
        {
            var row = Found(await db.Interactions.SingleOrDefaultAsync(x => x.SpaceId == actor.Space && x.Id == id &&
                (x.UserId == actor.User || x.Kind == "shared-favorite"), ct));
            await Check(row.Target, row.Resource, ct);
            if (version.HasValue) row.Expect(version.Value);
            if (row.Kind == "comment" && await db.Interactions.AnyAsync(x => x.SpaceId == actor.Space && x.Parent == id, ct))
                row.Amend(row.Version, null, clock.GetUtcNow(), clearMedia: true);
            else db.Interactions.Remove(row);
            return row;
        }, ct);
        if (item.Kind != "favorite") await realtime.Publish(new(actor.Space, item.Target, 1, item.Kind), ct);
    }
    public async Task<List<NoticeView>> Inbox(bool unread, int offset, CancellationToken ct)
    {
        var list = await Mine.Where(x => !unread || !x.Read)
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Skip(Math.Max(offset, 0)).Take(50).ToListAsync(ct);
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
        ("reading", "ar") => "دعاك شريكك للقراءة معًا",
        ("reading", _) => "Your partner invited you to read together",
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
