namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    public DbSet<Capsule> Capsules => Set<Capsule>();
    public DbSet<Notice> Notices => Set<Notice>();
    public DbSet<Interaction> Interactions => Set<Interaction>();
    private void ConfigureJourney(ModelBuilder b)
    {
        b.Entity<Journey.PushAttempt>().ToTable("PushAttempts", "notifications").HasIndex(x => new { x.Notice, x.Device }).IsUnique();
        b.Entity<Journey.Subscription>().ToTable("PushSubscriptions", "notifications").HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        b.Entity<Capsule>().ToTable("Capsules", "capsules").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Capsule>().HasIndex(x => new { x.SpaceId, x.Recipient, x.Opens });
        b.Entity<Capsule>().Property<string>("TitleKey").HasComputedColumnSql("dbo.SearchKey([Title])", stored: true);
        b.Entity<Notice>().ToTable("Notices", "notifications").HasIndex(x => new { x.UserId, x.Source, x.Kind }).IsUnique();
        b.Entity<Notice>().HasIndex(x => new { x.UserId, x.At });
        b.Entity<Interaction>().ToTable("Interactions", "collaboration").HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Interaction>().Property(x => x.Version).IsConcurrencyToken().HasDefaultValue(1);
        b.Entity<Interaction>().Property(x => x.Kind).HasMaxLength(32);
        b.Entity<Interaction>().HasIndex(x => new { x.SpaceId, x.Target, x.Kind, x.Owner }).IsUnique()
            .HasFilter("[Kind] IN ('favorite','shared-favorite','reaction')");
        b.Entity<Interaction>().HasIndex(x => new { x.SpaceId, x.Target, x.At });
    }
}
