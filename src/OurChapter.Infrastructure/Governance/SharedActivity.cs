using OurChapter.Application.Governance;
namespace OurChapter.Infrastructure.Governance;

internal sealed class SharedActivity(OurChapterDbContext db, Actor actor) : ISharedActivity
{
    internal static IQueryable<Audit> Visible(OurChapterDbContext db, Actor actor, bool personal = false)
    {
        var space = actor.Space;
        return db.Audits.AsNoTracking().Where(x => x.SpaceId == space && (x.Action.StartsWith("shared.") ||
            personal && x.UserId == actor.User && x.Action.StartsWith("person.")) &&
            (!personal || x.UserId == actor.User) &&
            (x.ResourceType == "space" && x.Target == space ||
            x.ResourceType == "memory" && db.Memories.Any(m => m.Id == x.Target && m.SpaceId == space && m.Deleted == null) ||
            x.ResourceType == "book" && db.Books.Any(b => b.Id == x.Target && b.SpaceId == space && b.Deleted == null) ||
            x.ResourceType == "category" && db.Categories.Any(c => c.Id == x.Target && c.SpaceId == space && !c.Hidden && c.Deleted == null) ||
            x.ResourceType == "asset" && db.Assets.Any(a => a.SpaceId == space && a.Id == x.Target && a.Deleted == null && a.Scope == "shared" && a.State == "ready")));
    }
    public async Task<List<AuditView>> List(int offset, CancellationToken ct, Guid? before = null, bool personal = false, string? type = null, Guid? target = null)
    {
        var q = Visible(db, actor, personal);
        if (type != null) q = q.Where(a => a.ResourceType == type && a.Target == target);
        if (before.HasValue)
        {
            var pivot = Found(await q.SingleOrDefaultAsync(a => a.Id == before, ct));
            q = q.Where(a => a.At < pivot.At || a.At == pivot.At && a.Id.CompareTo(pivot.Id) < 0);
        }
        var ar = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";
        var rows = await q.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Skip(Math.Max(0, offset)).Take(50).ToListAsync(ct);
        var userIds = rows.Select(x => x.UserId).Distinct().ToArray();
        var names = await db.MemberDisplayNames(actor.Space, userIds, ct);
        var avatars = await db.MemberAvatars(actor.Space, userIds, ct);
        return rows.Select(x =>
        {
            var code = x.Action[40..];
            var verb = code.Split('.')[^1];
            var label = verb switch
            {
                "deleted" => ar ? "تم الحذف" : "Deleted",
                "created" => ar ? "تم الإنشاء" : "Created",
                "restored" => ar ? "تمت الاستعادة" : "Restored",
                "comment" => ar ? "تعليق" : "Comment",
                "reaction" => ar ? "تفاعل" : "Reaction",
                "favorite" or "shared-favorite" => ar ? "تغيير المفضلة" : "Favorite changed",
                _ => ar ? "تم التحديث" : "Updated"
            };
            return new AuditView(x.UserId, x.Target, code, x.At, x.Id, x.Fields, x.ResourceVersion, label, names.GetValueOrDefault(x.UserId), avatars.TryGetValue(x.UserId, out var avatarId) ? avatarId : null);
        }).ToList();
    }
}
