using Microsoft.AspNetCore.Identity;
namespace OurChapter.Infrastructure.Persistence;

public sealed class Account : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public string Language { get; set; } = "en";
    public string Zone { get; set; } = "UTC";
    public bool Suspended { get; set; }
    public bool ErasureRequested { get; set; }
    public bool NotifyEmail { get; set; }
    public string[] Muted { get; set; } = [];
    public Guid? AvatarMediaId { get; set; }
    public bool Wants(string kind) => kind == "security" || !Muted.Contains(kind == "capsule-author" ? "capsule" : kind);
}
public sealed class Session : Entity
{
    public Guid UserId { get; init; }
    public DateTimeOffset? LastActive { get; set; }
    public required string Device { get; init; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset Until { get; init; }
    public bool Revoked { get; set; }
    public byte[] Stamp { get; private set; } = [];
}
public sealed class Refresh : Entity
{
    public Guid SessionId { get; init; }
    public required string Digest { get; init; }
    public bool Used { get; set; }
}
public sealed class Challenge : Entity
{
    public Guid UserId { get; init; }
    public required string Destination { get; init; }
    public required string Digest { get; set; }
    public required string Purpose { get; init; }
    public DateTimeOffset Issued { get; init; }
    public DateTimeOffset Until { get; init; }
    public int Attempts { get; set; }
    public bool Closed { get; set; }
    public byte[] Stamp { get; private set; } = [];
}
public sealed class Audit : Entity
{
    public Guid? SpaceId { get; init; }
    public string? ResourceType { get; init; }
    public int? ResourceVersion { get; init; }
    public string? Fields { get; init; }
    public string? Correlation { get; init; }
    public Guid UserId { get; init; }
    public Guid? Target { get; init; }
    public required string Action { get; init; }
    public DateTimeOffset At { get; init; }
}
public sealed partial class OurChapterDbContext
{
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<Refresh> Refreshes => Set<Refresh>();
    public DbSet<Challenge> Challenges => Set<Challenge>();
    public DbSet<Audit> Audits => Set<Audit>();
    partial void ConfigureFeatures(ModelBuilder b);
    private void ConfigureProduct(ModelBuilder b)
    {
        b.Entity<Session>().ToTable("Sessions", "identity").HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<Session>().Property(x => x.Stamp).IsRowVersion();
        b.Entity<Refresh>().ToTable("Refresh", "identity").HasOne<Session>().WithMany().HasForeignKey(x => x.SessionId);
        b.Entity<Refresh>().HasIndex(x => x.Digest).IsUnique();
        b.Entity<Challenge>().ToTable("Challenges", "identity").HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
        b.Entity<Challenge>().Property(x => x.Stamp).IsRowVersion();
        b.Entity<Challenge>().HasIndex(x => new { x.UserId, x.Purpose }).IsUnique().HasFilter("[Closed] = 0");
        b.Entity<Audit>().ToTable("Audit", "governance").HasIndex(x => new { x.UserId, x.At });
        b.Entity<Audit>().Property(x => x.ResourceType).HasMaxLength(32);
        b.Entity<Audit>().HasIndex(x => new { x.SpaceId, x.At, x.Id });
        b.Entity<Audit>().HasIndex(x => new { x.SpaceId, x.ResourceType, x.Target, x.At });
        ConfigureAdvanced(b);
        ConfigureFeatures(b);
        foreach (var type in b.Model.GetEntityTypes())
        {
            foreach (var fk in type.GetForeignKeys())
                fk.DeleteBehavior = (type.ClrType == typeof(MemoryPhoto) || type.ClrType == typeof(MemoryCategory)) && fk.PrincipalEntityType.ClrType == typeof(Memory)
                    ? DeleteBehavior.ClientCascade : DeleteBehavior.NoAction;
            if (typeof(Versioned).IsAssignableFrom(type.ClrType))
                b.Entity(type.ClrType).Property("Version").IsConcurrencyToken();
        }
    }
}
