using OurChapter.Application.Governance;
namespace OurChapter.Infrastructure.Governance;

internal sealed class SharedActivity(OurChapterDbContext db, Actor actor) : ISharedActivity
{
    public Task<List<AuditView>> List(int offset, CancellationToken ct)
    {
        var prefix = $"shared.{actor.Space:N}.";
        return db.Audits.AsNoTracking().Where(x => x.Action.StartsWith(prefix))
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Skip(Math.Max(0, offset)).Take(50)
            .Select(x => new AuditView(x.UserId, x.Target, x.Action.Substring(prefix.Length), x.At)).ToListAsync(ct);
    }
}
