namespace OurChapter.Infrastructure.Journey;

public sealed class Reminders(OurChapterDbContext db, TimeProvider clock)
{
    public static bool Matches(DateOnly? source, DateOnly local) => source is DateOnly date && date <= local &&
        date.Month == local.Month && date.Day == local.Day;

    public async Task Run(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var query = from m in db.Members
                    join u in db.Users on m.UserId equals u.Id
                    join s in db.Spaces on m.SpaceId equals s.Id
                    where !u.Suspended && !u.ErasureRequested && !s.Restricted
                    orderby u.Id
                    select new { u.Id, u.Zone, u.Muted, m.SpaceId, s.Since, s.Engagement, s.Wedding, s.SpecialDate };
        for (var offset = 0; ; offset += 100)
        {
            var recipients = await query.Skip(offset).Take(100).ToListAsync(ct);
            if (recipients.Count == 0) break;
            foreach (var user in recipients)
            {
                var zone = TimeZoneInfo.FindSystemTimeZoneById(user.Zone);
                var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
                var checkpoint = await db.Set<ReminderCheckpoint>().FindAsync([user.Id], ct);
                if (checkpoint == null)
                {
                    checkpoint = new ReminderCheckpoint { UserId = user.Id, Day = today.AddDays(-2) };
                    db.Add(checkpoint);
                }
                var first = checkpoint.Day < today.AddDays(-2) ? checkpoint.Day.AddDays(1) : today.AddDays(-1);
                for (var day = first; day <= today && day < first.AddDays(31); day = day.AddDays(1))
                {
                    async Task Schedule(string kind)
                    {
                        var key = new Guid(day.DayNumber, 0, 0, new byte[8]);
                        if (user.Muted.Contains(kind) || await db.Notices.AnyAsync(n => n.UserId == user.Id && n.Source == key && n.Kind == kind, ct)) return;
                        db.Notices.Add(new Notice { UserId = user.Id, SpaceId = user.SpaceId, Kind = kind, Source = key, At = now });
                    }
                    if (new[] { user.Since, user.Engagement, user.Wedding, user.SpecialDate }.Any(d => Matches(d, day))) await Schedule("date");
                    if (!user.Muted.Contains("rediscovery") && await db.Memories.IgnoreQueryFilters(["ActorVisibility"]).AnyAsync(m =>
                        m.SpaceId == user.SpaceId && m.Deleted == null && m.Date.Year < day.Year && m.Date.Month == day.Month && m.Date.Day == day.Day, ct))
                        await Schedule("rediscovery");
                    if (day > checkpoint.Day) checkpoint.Day = day;
                }
            }
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }
}
