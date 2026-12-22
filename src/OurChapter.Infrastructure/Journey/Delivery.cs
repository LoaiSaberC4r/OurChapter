using OurChapter.Application.Email;
using OurChapter.Application.Journey;
namespace OurChapter.Infrastructure.Journey;

internal sealed class Delivery(OurChapterDbContext db, TimeProvider time, IEmailOutbox mail) : IJobHandler
{
    public string Kind => "deliver";
    public async Task Run(Job job, CancellationToken ct)
    {
        var notice = await db.Notices.SingleOrDefaultAsync(n => n.Id == job.Target && n.UserId == job.UserId && n.SpaceId == job.SpaceId, ct);
        if (notice == null) return;
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == job.UserId && !x.Suspended && !x.ErasureRequested, ct);
        if (user == null || !user.Wants(notice.Kind)) { db.Remove(notice); return; }
        if (notice.SpaceId != Guid.Empty && !await db.Members.AnyAsync(m => m.SpaceId == notice.SpaceId && m.UserId == user.Id &&
            db.Spaces.Any(s => s.Id == m.SpaceId && !s.Restricted), ct)) return;
        if (notice.Kind != "security" && user.NotifyEmail)
        {
            var message = Messages.Describe(notice.Kind, user.Language);
            await mail.QueueAsync(new(notice.Id.ToString(), user.Email!, "OurChapter", message, message), ct);
        }
        var devices = await db.Set<Subscription>().Where(s => s.UserId == user.Id).Select(s => s.Id).ToListAsync(ct);
        foreach (var id in devices)
        {
            var attempt = new PushAttempt { UserId = user.Id, Notice = notice.Id, Device = id };
            db.Add(attempt);
            db.Jobs.Add(new Job { Kind = "push", Target = attempt.Id, UserId = user.Id, SpaceId = notice.SpaceId, Due = time.GetUtcNow() });
        }
    }
}
