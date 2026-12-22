namespace OurChapter.Application.Journey;

internal static class Activity
{
    public static async Task Partner(IStore db, Actor actor, string kind, Guid target, DateTimeOffset now, CancellationToken ct)
    {
        var recipient = await db.Members.Where(m => m.SpaceId == actor.Space && m.UserId != actor.User)
            .Select(m => (Guid?)m.UserId).SingleOrDefaultAsync(ct);
        if (recipient == null) return;
        if (kind is "book" or "memory" && await db.Notices.AnyAsync(n => n.SpaceId == actor.Space && n.UserId == recipient &&
            n.Kind == kind && n.Resource == target && n.At > now.AddMinutes(-5), ct)) return;
        db.Notices.Add(new Notice { UserId = recipient.Value, SpaceId = actor.Space, Resource = target, Kind = kind,
            Source = Guid.CreateVersion7(), At = now });
    }
}
