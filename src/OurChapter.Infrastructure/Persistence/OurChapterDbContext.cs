using OurChapter.Infrastructure.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext(DbContextOptions<OurChapterDbContext> options, Actor? actor = null, TimeProvider? clock = null)
    : IdentityDbContext<Account, IdentityRole<Guid>, Guid>(options), IStore
{
    public Guid? CurrentUser => actor?.User;
    public Guid? Tenant => actor?.Tenant;
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<SeedRecord> SeedRecords => Set<SeedRecord>();
    public DbSet<EmailOutboxMessage> EmailOutboxMessages => Set<EmailOutboxMessage>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        PrepareSqliteRowVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        PrepareSqliteRowVersions();
        if (Database.IsSqlServer())
        {
            foreach (var entry in ChangeTracker.Entries<Job>().Where(e => e.State == EntityState.Added))
                entry.Entity.Created ??= (clock ?? TimeProvider.System).GetUtcNow();
            if (actor?.Tenant is Guid space && actor.Session != Guid.Empty)
            {
                foreach (var entry in ChangeTracker.Entries<Interaction>().Where(x => x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList())
                {
                    var i = entry.Entity;
                    var prefix = i.Kind == "favorite" ? "person" : "shared";
                    Audits.Add(new Audit
                    {
                        SpaceId = space,
                        UserId = actor.User,
                        Target = i.Target,
                        ResourceType = i.Resource,
                        At = (clock ?? TimeProvider.System).GetUtcNow(),
                        Action = $"{prefix}.{space:N}.{i.Resource}.{i.Kind}"
                    });
                }
                var changes = ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted &&
                    (e.Entity is Memory or Book or Category or Space or Deletion ||
                    e.Entity is Asset asset && asset.SpaceId == space && asset.Scope == "shared")).ToList();
                foreach (var change in changes)
                {
                    var target = (Entity)change.Entity;
                    var kind = target.GetType().Name.ToLowerInvariant();
                    var action = change.State == EntityState.Added ? "created" : "updated";
                    if (target is Recoverable && change.Property(nameof(Recoverable.Deleted)).IsModified)
                        action = ((Recoverable)target).Deleted.HasValue ? "deleted" : "restored";
                    Audits.Add(new Audit
                    {
                        UserId = actor.User,
                        Target = target.Id,
                        At = (clock ?? TimeProvider.System).GetUtcNow(),
                        SpaceId = space,
                        ResourceType = kind,
                        ResourceVersion = (target as Versioned)?.Version,
                        Correlation = System.Diagnostics.Activity.Current?.TraceId.ToString(),
                        Fields = string.Join(",", change.Properties.Where(p => p.IsModified).Select(p => p.Metadata.Name).Order()),
                        Action = $"shared.{space:N}.{kind}.{action}"
                    });
                }
            }
            foreach (var notice in ChangeTracker.Entries<Notice>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList())
                if (!Jobs.Local.Any(j => j.Kind == "deliver" && j.Target == notice.Id))
                    Jobs.Add(new Job { Kind = "deliver", Target = notice.Id, UserId = notice.UserId, SpaceId = notice.SpaceId, Due = notice.At });
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        foreach (var type in modelBuilder.Model.GetEntityTypes()) type.SetSchema("identity");
        modelBuilder.Entity<Account>().HasIndex(x => x.NormalizedEmail).IsUnique();
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OurChapterDbContext).Assembly);
        var jobs = modelBuilder.Entity<Job>();
        jobs.ToTable("Jobs", "system");
        jobs.Property(x => x.Failure).HasMaxLength(64);
        jobs.HasIndex(x => new { x.Kind, x.Lease, x.Due });
        jobs.Property(x => x.Stamp).IsRowVersion();
        jobs.Property(x => x.Kind).HasMaxLength(64);
        jobs.HasIndex(x => new { x.Kind, x.Target }).IsUnique();
        jobs.HasIndex(x => new { x.Done, x.Failed, x.Due });
        var seeds = modelBuilder.Entity<SeedRecord>();
        seeds.ToTable("DatabaseSeeds", "system");
        seeds.HasKey(x => x.Key);
        seeds.Property(x => x.Key).HasMaxLength(128);
        seeds.Property(x => x.Group).HasMaxLength(64);
        seeds.Property(x => x.Metadata).HasMaxLength(512);
        seeds.HasIndex(x => x.Group);
        if (Database.IsSqlServer()) ConfigureProduct(modelBuilder);

        if (string.Equals(
                Database.ProviderName,
                "Microsoft.EntityFrameworkCore.Sqlite",
                StringComparison.Ordinal))
        {
            // Legacy delivery tests only exercise the transport queue.
            foreach (var type in modelBuilder.Model.GetEntityTypes().Where(e => e.ClrType != typeof(EmailOutboxMessage)).ToList())
                modelBuilder.Ignore(type.ClrType);
            ConfigureSqliteConcurrencyFallback(modelBuilder);
        }
    }

    private static void ConfigureSqliteConcurrencyFallback(ModelBuilder modelBuilder)
    {
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var rowVersion = entityType.FindProperty(nameof(EmailOutboxMessage.RowVersion));
            if (rowVersion is null)
            {
                continue;
            }

            rowVersion.ValueGenerated = ValueGenerated.Never;
            rowVersion.SetBeforeSaveBehavior(PropertySaveBehavior.Save);
            rowVersion.SetAfterSaveBehavior(PropertySaveBehavior.Save);
        }
    }

    private void PrepareSqliteRowVersions()
    {
        if (!string.Equals(
                Database.ProviderName,
                "Microsoft.EntityFrameworkCore.Sqlite",
                StringComparison.Ordinal))
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries()
                     .Where(entry => entry.State is EntityState.Added or EntityState.Modified))
        {
            var rowVersion = entry.Metadata.FindProperty(nameof(EmailOutboxMessage.RowVersion));
            if (rowVersion is not null)
            {
                entry.Property(nameof(EmailOutboxMessage.RowVersion)).CurrentValue =
                    Guid.NewGuid().ToByteArray()[..8];
            }
        }
    }
}
