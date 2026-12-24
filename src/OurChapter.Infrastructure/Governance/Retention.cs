namespace OurChapter.Infrastructure.Governance;

// Bounded cleanup keeps immutable book history until its book is purged.
// Separate personal/security and ordinary activity windows. Preserve held histories.
internal sealed class Retention(OurChapterDbContext db, IConfiguration config, TimeProvider clock)
{
    public async Task Run(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.Operations.Where(o => o.Expires < now && o.Output != null &&
            !db.Jobs.Any(j => j.Target == o.Id && j.Lease != null)).OrderBy(o => o.Expires).Take(200)
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Output, (string?)null), ct);
        await db.Set<DailyUsage>().Where(u => u.Day < DateOnly.FromDateTime(now.UtcDateTime).AddDays(-90))
            .OrderBy(u => u.Day).Take(500).ExecuteDeleteAsync(ct);
        var activity = config.GetValue("Retention:ActivityDays", 365);
        var security = config.GetValue("Retention:AuditDays", 730);
        Require(activity is >= 30 and <= 3650 && security is >= 90 and <= 3650);
        var ordinary = now.AddDays(-activity);
        var audit = now.AddDays(-security);
        await db.Audits.Where(a => a.SpaceId != null && a.At < ordinary &&
            !db.Spaces.Any(s => s.Id == a.SpaceId && s.Restricted)).OrderBy(a => a.At).Take(500).ExecuteDeleteAsync(ct);
        await db.Audits.Where(a => a.SpaceId == null && a.At < audit && !a.Action.StartsWith("erase-"))
            .OrderBy(a => a.At).Take(500).ExecuteDeleteAsync(ct);
    }
}
