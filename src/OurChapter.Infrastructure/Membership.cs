namespace OurChapter.Infrastructure;

public sealed partial class Access
{
    private partial Task<Guid?> Membership(Guid user, CancellationToken ct) =>
        db.Set<Member>().Where(x => x.UserId == user && !db.Set<Space>().Any(s => s.Id == x.SpaceId && s.Restricted))
            .Select(x => (Guid?)x.SpaceId).SingleOrDefaultAsync(ct);
}
