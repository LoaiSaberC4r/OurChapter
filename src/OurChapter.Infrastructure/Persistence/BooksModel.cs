namespace OurChapter.Infrastructure.Persistence;

public sealed partial class OurChapterDbContext
{
    private sealed class BookRow
    {
        public Guid Id { get; init; }
        public string Title { get; init; } = "";
        public bool Final { get; init; }
        public int Version { get; init; }
        public DateTimeOffset? Created { get; init; }
        public DateTimeOffset? Updated { get; init; }
        public int PageCount { get; init; }
        public int ChapterCount { get; init; }
        public int Editions { get; init; }
        public Guid? CoverMediaId { get; init; }
    }

    public DbSet<Bookmark> Bookmarks => Set<Bookmark>();
    public DbSet<Book> Books => Set<Book>();
    public DbSet<Revision> Revisions => Set<Revision>();
    public async Task<List<Application.Books.BookInfo>> ListBooks(Guid space, Guid user, bool? draft, int offset, CancellationToken ct, string? search = null, string? sort = null)
    {
        var term = search ?? "";
        var order = sort ?? "";
        var skip = Math.Max(0, offset);
        var filterDraft = draft.HasValue;
        var expectedFinal = draft == false;
        // Design.Snapshot stores PascalCase JSON. Project only the cover ID in SQL without loading full snapshots.
        // SQL queries bypass EF filters, so scope books by user, membership, unrestricted space and tenant explicitly.
        var rows = await Database.SqlQuery<BookRow>($"""
            SELECT p.[Id], p.[Title], p.[Final], p.[Version], p.[Created], p.[Updated], a.[Id] AS [CoverMediaId],
                (SELECT COUNT(*) FROM OPENJSON(p.[Snapshot], '$.Pages')) AS PageCount,
                CASE WHEN JSON_QUERY(p.[Snapshot], '$.Binding') IS NULL
                    THEN (SELECT COUNT(DISTINCT JSON_VALUE([value], '$.Chapter')) FROM OPENJSON(p.[Snapshot], '$.Pages'))
                    ELSE (SELECT COUNT(*) FROM OPENJSON(p.[Snapshot], '$.Binding.Chapters')) END AS ChapterCount,
                (SELECT COUNT(*) FROM [books].[Revisions] r WHERE r.BookId = p.Id AND r.SpaceId = p.SpaceId AND r.Action = N'finalize') AS Editions
            FROM (
                SELECT b.[Id], b.[SpaceId], b.[Title], b.[Final], b.[Version], b.[Created], b.[Updated], b.[Snapshot]
                FROM [books].[Books] AS b
                INNER JOIN [couple].[Spaces] AS s ON s.[Id] = b.[SpaceId] AND s.[Restricted] = 0
                INNER JOIN [couple].[Members] AS m ON m.[SpaceId] = s.[Id] AND m.[UserId] = {user}
                WHERE b.[SpaceId] = {space}
                    AND b.[Deleted] IS NULL AND ({term} = N'' OR CHARINDEX({term}, b.[Title]) > 0)
                    AND ({filterDraft} = 0 OR b.[Final] = {expectedFinal})
                ORDER BY CASE WHEN {order} = N'recent' THEN COALESCE(b.Updated,b.Created) END DESC,
                    CASE WHEN {order} = N'oldest' THEN b.Created END,
                    CASE WHEN {order} = N'title' THEN b.Title END, b.[Id] DESC
                OFFSET {skip} ROWS FETCH NEXT 50 ROWS ONLY
            ) AS p
            LEFT JOIN [media].[Assets] AS a
                ON a.[Id] = TRY_CAST(JSON_VALUE(p.[Snapshot], '$.Cover') AS uniqueidentifier)
                AND a.[SpaceId] = p.[SpaceId]
                AND a.[Scope] = N'shared'
                AND a.[State] = N'ready'
                AND a.[Kind] = N'photo'
                AND a.[Deleted] IS NULL
            ORDER BY CASE WHEN {order} = N'recent' THEN COALESCE(p.Updated,p.Created) END DESC,
                    CASE WHEN {order} = N'oldest' THEN p.Created END,
                    CASE WHEN {order} = N'title' THEN p.Title END, p.[Id] DESC
            """).ToListAsync(ct);
        return rows.Select(x => new Application.Books.BookInfo(x.Id, x.Title, x.Final, x.Version, x.Created, x.Updated, x.CoverMediaId, x.PageCount, x.ChapterCount, x.Editions)).ToList();
    }
    private void ConfigureBooks(ModelBuilder b)
    {
        var mark = b.Entity<Bookmark>();
        mark.ToTable("Bookmarks", "books").HasKey(x => new { x.BookId, x.UserId, x.Revision });
        mark.HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant && x.UserId == CurrentUser);
        mark.HasOne<Book>().WithMany().HasForeignKey(x => new { x.SpaceId, x.BookId }).HasPrincipalKey(x => new { x.SpaceId, x.Id }).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Book>().ToTable("Books", "books", t => t.UseSqlOutputClause(false)).HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Book>().Property<string>("TitleKey").HasComputedColumnSql("dbo.SearchKey([Title])", stored: true);
        b.Entity<Book>().HasIndex(x => new { x.SpaceId, x.Deleted, x.Final, x.Updated, x.Id });
        b.Entity<Book>().HasAlternateKey(x => new { x.SpaceId, x.Id });
        b.Entity<Book>().HasOne<Space>().WithMany().HasForeignKey(x => x.SpaceId);
        b.Entity<Revision>().ToTable("Revisions", "books").HasKey(x => new { x.BookId, x.Number });
        b.Entity<Revision>().HasIndex(x => new { x.SpaceId, x.Operation }).IsUnique();
        b.Entity<Revision>().HasOne<Book>().WithMany().HasForeignKey(x => new { x.SpaceId, x.BookId }).HasPrincipalKey(x => new { x.SpaceId, x.Id });
        b.Entity<Revision>().HasQueryFilter("ActorVisibility", x => x.SpaceId == Tenant);
        b.Entity<Revision>().Property(x => x.RequestHash).HasMaxLength(64);
    }
}
