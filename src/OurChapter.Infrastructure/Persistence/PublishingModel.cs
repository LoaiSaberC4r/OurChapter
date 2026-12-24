namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Publication> Publications => Set<Publication>();
    public Task RevokeSpacePublications(Guid space, CancellationToken ct) =>
        RevokeAll(Publications.Where(p => p.SpaceId == space), ct);

    internal Task RevokePersonalPublications(Guid user, CancellationToken ct) =>
        RevokeAll(Publications.Where(p => p.SpaceId == null && p.UserId == user), ct);

    private Task RevokeAll(IQueryable<Publication> scope, CancellationToken ct)
    {
        // The caller's serializable transaction also owns the resource change.
        // Evaluate the version increment on the locked row, including concurrent completions.
        if (Database.CurrentTransaction == null) throw new InvalidOperationException("Revocation requires a transaction.");
        return scope.Where(p => p.State != "revoked").ExecuteUpdateAsync(u => u
            .SetProperty(p => p.State, "revoked").SetProperty(p => p.Version, p => p.Version + 1), ct);
    }
    public DbSet<QrReference> Qr => Set<QrReference>();
    private void ConfigurePublishing(ModelBuilder b)
    {
        b.Entity<Publication>().ToTable("Exports", "publishing").HasIndex(x => new { x.UserId, x.Operation }).IsUnique();
        b.Entity<Publication>().HasIndex(x => new { x.SpaceId, x.Until });
        b.Entity<Publication>().Property(x => x.RequestHash).HasMaxLength(64);
        b.Entity<QrReference>().ToTable("References", "publishing").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<QrReference>().HasIndex(x => new { x.SpaceId, x.Target });
    }
}
