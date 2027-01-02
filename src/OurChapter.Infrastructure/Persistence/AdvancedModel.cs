namespace OurChapter.Infrastructure.Persistence;

public sealed class StagedPart
{
    public Guid Id { get; init; }
    public Guid Preview { get; init; }
    public Guid SpaceId { get; init; }
    public DateTimeOffset Expires { get; init; }
}
public sealed class DailyUsage
{
    public Guid SpaceId { get; init; }
    public Guid UserId { get; init; }
    public DateOnly Day { get; init; }
    public long Originals { get; init; }
    public long Derivatives { get; init; }
    public long Temporary { get; init; }
    public long Artifacts { get; init; }
    public long Retained { get; init; }
    public long Referenced { get; init; }
}
public sealed class Orphan
{
    public Guid ObjectId { get; init; }
    public required string Variant { get; init; }
    public DateTimeOffset Seen { get; init; }
}
public sealed class LiveMember
{
    public Guid Instance { get; init; }
    public required string Connection { get; init; }
    public Guid Session { get; init; }
    public Guid UserId { get; init; }
    public Guid SpaceId { get; init; }
    public Guid Target { get; init; }
    public bool Memory { get; init; }
    public DateTimeOffset Expires { get; set; }
}

// Expiring minimal recovery record for Reading Together across process recycles.
// Stores ONLY essential room references, controller, revision, anchor, sequence and expiry.
// Never stores private media bytes/URLs, note contents or media synchronization consent.
public sealed class ReadingRoom
{
    public Guid SpaceId { get; init; }
    public Guid BookId { get; init; }
    public Guid SessionId { get; set; }
    public Guid HostUserId { get; set; }
    public Guid GuestUserId { get; set; }
    public Guid ControllerUserId { get; set; }
    public Guid? RequestUserId { get; set; }
    public int Revision { get; set; }
    public Guid PageId { get; set; }
    public int Sequence { get; set; }
    public bool Joined { get; set; }
    public DateTimeOffset Until { get; set; }

    public Reading ToReading() => new(SessionId, HostUserId, GuestUserId, Revision, PageId, Until, ControllerUserId, Sequence, Joined, RequestUserId);
    public void Apply(Reading room)
    {
        SessionId = room.Id;
        HostUserId = room.Host;
        GuestUserId = room.Guest;
        ControllerUserId = room.Controller;
        RequestUserId = room.Request;
        Revision = room.Revision;
        PageId = room.Page;
        Sequence = room.Sequence;
        Joined = room.Joined;
        Until = room.Until;
    }
}
public sealed class ReminderCheckpoint
{
    public Guid UserId { get; init; }
    public DateOnly Day { get; set; }
}

public sealed class Artifact : Entity
{
    public Guid JobId { get; init; }
    public Guid Lease { get; init; }
    public Guid Target { get; init; }
    public Guid Temporary { get; init; }
    public required string Variant { get; init; }
    public long Bytes { get; init; }
    public required string Digest { get; init; }
    public DateTimeOffset Created { get; init; }
    public DateTimeOffset? Verified { get; set; }
    public string? Fault { get; set; }
    public bool Published { get; set; }
}

public sealed partial class OurChapterDbContext
{
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<MemoryTag> MemoryTags => Set<MemoryTag>();
    public async Task FlushTagBatch(CancellationToken ct)
    {
        if (Database.CurrentTransaction == null) throw new InvalidOperationException("Tag batches require a transaction.");
        await SaveChangesAsync(ct);
        // Retain the versioned source and target until the command commits.
        foreach (var entry in ChangeTracker.Entries().Where(e => e.Entity is Memory or MemoryTag or Audit).ToArray())
            entry.State = EntityState.Detached;
    }
    public async Task<Dictionary<Guid, string>> MemberDisplayNames(Guid space, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await (
            from m in Members.AsNoTracking()
            join u in Users.AsNoTracking() on m.UserId equals u.Id
            where m.SpaceId == space && ids.Contains(m.UserId) && !u.ErasureRequested && u.DisplayName != ""
            select new { u.Id, u.DisplayName }
        ).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
    }
    public async Task<Dictionary<Guid, Guid>> MemberAvatars(Guid space, IEnumerable<Guid> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToArray();
        if (ids.Length == 0) return [];
        return await (
            from m in Members.AsNoTracking()
            join u in Users.AsNoTracking() on m.UserId equals u.Id
            join a in Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking() on u.AvatarMediaId equals a.Id
            where m.SpaceId == space && ids.Contains(m.UserId) && !u.ErasureRequested &&
                u.AvatarMediaId != null && a.Kind == "photo" && a.State == "ready" && a.Deleted == null && a.Scope != "capsule" &&
                ((a.SpaceId == null && a.UserId == u.Id) || (a.SpaceId == space && a.Scope == "shared"))
            select new { u.Id, AvatarId = u.AvatarMediaId!.Value }
        ).ToDictionaryAsync(x => x.Id, x => x.AvatarId, ct);
    }
    public Task<Asset?> SpaceMemberAvatar(Guid space, Guid assetId, CancellationToken ct) => (
        from m in Members.AsNoTracking()
        join u in Users.AsNoTracking() on m.UserId equals u.Id
        join a in Assets.IgnoreQueryFilters(["ActorVisibility"]).AsNoTracking() on u.AvatarMediaId equals a.Id
        where m.SpaceId == space && !u.ErasureRequested && u.AvatarMediaId == assetId &&
            a.Kind == "photo" && a.State == "ready" && a.Deleted == null && a.Scope != "capsule" &&
            ((a.SpaceId == null && a.UserId == u.Id) || (a.SpaceId == space && a.Scope == "shared"))
        select a
    ).FirstOrDefaultAsync(ct);
    public DbSet<Operation> Operations => Set<Operation>();
    public DbSet<OperationItem> OperationItems => Set<OperationItem>();
    public DbSet<Artifact> Artifacts => Set<Artifact>();
    public DbSet<ReadingRoom> ReadingRooms => Set<ReadingRoom>();
    private void ConfigureAdvanced(ModelBuilder b)
    {
        b.HasDbFunction(typeof(SearchText).GetMethod(nameof(SearchText.Key))!).HasName("SearchKey").HasSchema("dbo");
        b.Entity<DailyUsage>().ToTable("Usage", "media").HasKey(x => new { x.SpaceId, x.UserId, x.Day });
        b.Entity<Orphan>().ToTable("Orphans", "media").HasKey(x => new { x.ObjectId, x.Variant });
        b.Entity<Orphan>().Property(x => x.Variant).HasMaxLength(20);
        var live = b.Entity<LiveMember>();
        live.ToTable("Presence", "collaboration").HasKey(x => new { x.Instance, x.Connection });
        live.Property(x => x.Connection).HasMaxLength(128);
        live.HasIndex(x => new { x.SpaceId, x.Target, x.Expires });
        live.HasIndex(x => x.Expires);
        live.HasOne<Session>().WithMany().HasForeignKey(x => x.Session);

        var room = b.Entity<ReadingRoom>();
        room.ToTable("ReadingRooms", "collaboration").HasKey(x => new { x.SpaceId, x.BookId });
        room.HasIndex(x => x.Until);
        room.Property(x => x.Sequence).IsConcurrencyToken();
        room.HasOne<Book>().WithMany().HasForeignKey(x => new { x.SpaceId, x.BookId })
            .HasPrincipalKey(x => new { x.SpaceId, x.Id });
        var saved = b.Entity<SavedSearch>();
        saved.ToTable("SavedSearches", "memories");
        saved.HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
        saved.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        saved.HasIndex(x => new { x.SpaceId, x.UserId, x.Updated });
        var tag = b.Entity<Tag>();
        tag.ToTable("Tags", "memories");
        tag.Property(x => x.Normalized).HasMaxLength(200).UseCollation("Latin1_General_100_BIN2");
        tag.HasAlternateKey(x => new { x.SpaceId, x.Id });
        tag.HasIndex(x => new { x.SpaceId, x.Normalized }).IsUnique();
        tag.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        var link = b.Entity<MemoryTag>();
        link.ToTable("MemoryTags", "memories").HasKey(x => new { x.MemoryId, x.TagId });
        link.HasOne<Memory>().WithMany().HasForeignKey(x => new { x.SpaceId, x.MemoryId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        link.HasOne<Tag>().WithMany().HasForeignKey(x => new { x.SpaceId, x.TagId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        var op = b.Entity<Operation>();
        op.ToTable("Operations", "system");
        op.HasAlternateKey(x => new { x.SpaceId, x.Id });
        op.HasIndex(x => new { x.SpaceId, x.UserId, x.Key }).IsUnique();
        op.HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        op.HasOne<Account>().WithMany().HasForeignKey(x => x.UserId);
        op.Property(x => x.Kind).HasMaxLength(40);
        op.Property(x => x.Fingerprint).HasMaxLength(64);
        var part = b.Entity<StagedPart>();
        part.ToTable("StagedParts", "media");
        part.HasIndex(x => x.Expires);
        part.HasOne<Operation>().WithMany().HasForeignKey(x => new { x.SpaceId, x.Preview }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        var item = b.Entity<OperationItem>();
        item.ToTable("OperationItems", "system");
        item.HasOne<Operation>().WithMany().HasForeignKey(x => new { x.SpaceId, x.OperationId })
            .HasPrincipalKey(x => new { x.SpaceId, x.Id });
        item.HasIndex(x => new { x.OperationId, x.Source }).IsUnique();
        item.Property(x => x.Outcome).HasMaxLength(32).IsConcurrencyToken();
        item.HasIndex(x => new { x.OperationId, x.Outcome, x.Id });
        var reminder = b.Entity<ReminderCheckpoint>();
        reminder.ToTable("ReminderCheckpoints", "journey").HasKey(x => x.UserId);
        reminder.Property(x => x.Day).IsConcurrencyToken();
        reminder.HasOne<Account>().WithOne().HasForeignKey<ReminderCheckpoint>(x => x.UserId);
        var file = b.Entity<Artifact>();
        file.ToTable("Artifacts", "media");
        file.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId);
        file.Property(x => x.Variant).HasMaxLength(20);
        file.Property(x => x.Digest).HasMaxLength(64);
        file.HasIndex(x => new { x.Target, x.Variant }).IsUnique().HasFilter("[Published] = 1");
        file.HasIndex(x => new { x.JobId, x.Lease, x.Temporary }).IsUnique();
        file.HasIndex(x => new { x.Published, x.Verified });
    }
}
