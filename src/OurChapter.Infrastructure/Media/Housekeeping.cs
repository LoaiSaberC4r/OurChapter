using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OurChapter.Application.Library;
using OurChapter.Application.Journey;
using OurChapter.Application.Email;
namespace OurChapter.Infrastructure.Media;

internal sealed class PartCleanup(OurChapterDbContext db, IObjects files) : IJobHandler
{
    public string Kind => "parts";
    public async Task Run(Job job, CancellationToken ct)
    {
        // Only discard the temporary pieces once the durable original is available.
        if (!await db.Assets.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(x => x.Id == job.Target && x.UserId == job.UserId &&
            x.State == "ready" && (x.SpaceId == job.SpaceId || job.SpaceId == null && x.Scope == "shared"), ct)) return;
        var rows = await db.Chunks.Where(x => x.AssetId == job.Target).ToListAsync(ct);
        foreach (var item in rows) files.Remove(item.Key, "part");
        db.Chunks.RemoveRange(rows);
    }
}
internal sealed class Housekeeping(IServiceScopeFactory scopes, TimeProvider time, ILogger<Housekeeping> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), time);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var db = sp.GetRequiredService<OurChapterDbContext>();
                var files = sp.GetRequiredService<IObjects>();
                var mail = sp.GetRequiredService<IEmailOutbox>();
                var now = time.GetUtcNow();
                var expired = await db.Publications.Where(x => x.Until <= now || x.State == "revoked").OrderBy(x => x.Until).Take(100).ToListAsync(stoppingToken);
                foreach (var item in expired)
                {
                    files.Remove(item.Id, item.Kind == "pdf" ? "pdf" : "zip");
                    db.Publications.Remove(item);
                }
                await db.SaveChangesAsync(stoppingToken);
                var people = from m in db.Members
                             join u in db.Users on m.UserId equals u.Id
                             join s in db.Spaces on m.SpaceId equals s.Id
                             where !u.Suspended && !u.ErasureRequested && !s.Restricted && s.SpecialDate != null
                             select new { u.Id, u.Language, u.Zone, u.Email, u.NotifyEmail, m.SpaceId, s.SpecialDate };
                var recipients = await people.ToListAsync(stoppingToken);
                foreach (var user in recipients)
                {
                    var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(user.Zone));
                    if (user.SpecialDate!.Value.Month != local.Month || user.SpecialDate.Value.Day != local.Day) continue;
                    var key = new DateTimeOffset(local.Year, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    if (await db.Notices.AnyAsync(x => x.UserId == user.Id && x.SpaceId == user.SpaceId && x.Kind == "date" && x.At >= key.AddDays(-1), stoppingToken)) continue;
                    var notice = new Notice { Kind = "date", UserId = user.Id, SpaceId = user.SpaceId, At = now, Source = Guid.NewGuid() };
                    db.Notices.Add(notice);
                    if (user.NotifyEmail)
                    {
                        var message = Messages.Describe("date", user.Language);
                        await mail.QueueAsync(new($"date-{user.Id}-{local.Year}", user.Email!, "OurChapter", message, message), stoppingToken);
                    }
                    await db.SaveChangesAsync(stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Maintenance failed with {Failure}", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
