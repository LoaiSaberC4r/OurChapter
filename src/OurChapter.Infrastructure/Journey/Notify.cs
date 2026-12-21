using OurChapter.Application.Email;
using OurChapter.Application.Journey;
namespace OurChapter.Infrastructure.Journey;

public class Notify(OurChapterDbContext db, TimeProvider time, IEmailOutbox mail) : IJobHandler
{
    public virtual string Kind => "capsule";
    public async Task Run(Job job, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        if (!await db.Members.AnyAsync(x => x.UserId == job.UserId && x.SpaceId == job.SpaceId && db.Spaces.Any(s => s.Id == x.SpaceId && !s.Restricted), ct)) return;
        var user = await db.Users.SingleOrDefaultAsync(x => x.Id == job.UserId && !x.Suspended && !x.ErasureRequested, ct);
        if (user == null || await db.Notices.AnyAsync(x => x.UserId == job.UserId && x.Source == job.Target && x.Kind == job.Kind, ct)) return;
        if (job.Kind == "capsule" && !await db.Capsules.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.SpaceId == job.SpaceId && x.Id == job.Target &&
           x.Recipient == job.UserId && x.Sealed && x.Opens <= now, ct)) return;
        if (job.Kind == "comment" && !await db.Interactions.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.SpaceId == job.SpaceId && x.Id == job.Target && x.Kind == "comment", ct)) return;
        db.Notices.Add(new Notice { UserId = user.Id, SpaceId = job.SpaceId!.Value, Source = job.Target, Kind = job.Kind, At = now });
        if (user.NotifyEmail)
        {
            var message = Messages.Describe(job.Kind, user.Language);
            await mail.QueueAsync(new(job.Id.ToString(), user.Email!, "OurChapter", message, message), ct);
        }
    }
}
public sealed class CommentNotify(OurChapterDbContext db, TimeProvider time, IEmailOutbox mail) : Notify(db, time, mail)
{
    public override string Kind => "comment";
}
