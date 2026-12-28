using System.Buffers.Binary;
using Publisher = OurChapter.Application.Publishing.Publishing;

namespace OurChapter.Application.Journey;

public sealed record NoticeTarget(string Kind, Guid? Id = null, DateOnly? Day = null);

public sealed class NotificationLinks(IStore db, Interactions inbox, Actor actor, TimeProvider clock) : ISlice
{
    public async Task<NoticeTarget> Resolve(Guid id, CancellationToken ct)
    {
        var notice = Found(await inbox.Mine.AsNoTracking().SingleOrDefaultAsync(n => n.Id == id, ct));
        var now = clock.GetUtcNow();
        if (notice.Kind == "security") return new("account-history");
        if (notice.Kind == "export")
        {
            var file = Found(await db.Publications.AsNoTracking().SingleOrDefaultAsync(p => p.Id == notice.Source &&
                p.UserId == actor.User && p.State == "ready" && p.Until > now &&
                (p.SpaceId == null || p.SpaceId == actor.Tenant), ct));
            Require(await Publisher.Available(db, file.SpaceId, file.Kind, file.Target, ct), "missing", 404);
            return new("export", file.Id);
        }
        Require(notice.SpaceId != Guid.Empty && notice.SpaceId == actor.Tenant, "missing", 404);
        var target = notice.Resource ?? notice.Source;
        switch (notice.Kind)
        {
            case "joined":
                return new("space", actor.Space);
            case "date":
            case "rediscovery":
                var number = BinaryPrimitives.ReadInt32LittleEndian(notice.Source.ToByteArray());
                Require(number >= 0 && number <= DateOnly.MaxValue.DayNumber, "missing", 404);
                return new(notice.Kind, Day: DateOnly.FromDayNumber(number));
            case "capsule":
            case "capsule-author":
                Require(await db.Capsules.AnyAsync(c => c.Id == target && c.SpaceId == actor.Space && c.Sealed &&
                    c.Opens <= now && (c.Recipient == actor.User || c.Both && c.Author == actor.User), ct), "missing", 404);
                return new("capsule", target);
            case "approval":
                Require(await db.Deletions.AnyAsync(d => d.Id == target && d.SpaceId == actor.Space &&
                    !d.Closed && d.State == "pending" && d.ProposedBy != actor.User && d.Due > now, ct), "missing", 404);
                return new("approval", target);
            case "comment":
                var comment = Found(await db.Interactions.AsNoTracking().SingleOrDefaultAsync(i => i.Id == target && i.Body != null &&
                    i.SpaceId == actor.Space && i.Kind == "comment", ct));
                Require(await Publisher.Available(db, actor.Space, comment.Resource, comment.Target, ct), "missing", 404);
                return new(comment.Resource, comment.Target);
            case "reaction":
                if (await Publisher.Available(db, actor.Space, "book", target, ct)) return new("book", target);
                goto case "memory";
            case "reading":
                Require(await Publisher.Available(db, actor.Space, "book", target, ct), "missing", 404);
                return new("reading", target);
            case "memory":
            case "book":
                var kind = notice.Kind == "reaction" ? "memory" : notice.Kind;
                Require(await Publisher.Available(db, actor.Space, kind, target, ct), "missing", 404);
                return new(kind, target);
            default:
                throw new Rule("missing", 404);
        }
    }
}
