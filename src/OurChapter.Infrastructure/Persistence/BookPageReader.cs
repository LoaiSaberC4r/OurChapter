using System.Text.Json;
using OurChapter.Application.Books;

namespace OurChapter.Infrastructure.Persistence;

internal sealed class BookPageReader(OurChapterDbContext db, Actor actor) : IBookPageReader
{
    public async Task<Canvas?> Find(Guid book, Guid page, int revision, CancellationToken ct)
    {
        // Design.Snapshot stores PascalCase JSON. The SQL projection returns one canvas only.
        // SQL queries bypass EF filters, so scope the book by user, membership and space explicitly.
        var json = await db.Database.SqlQuery<string>($"""
            SELECT COALESCE(edit.[Canvas], p.[Canvas]) AS [Value]
            FROM [books].[Books] AS b
            INNER JOIN [couple].[Spaces] AS s ON s.[Id] = b.[SpaceId] AND s.[Restricted] = 0
            INNER JOIN [couple].[Members] AS m ON m.[SpaceId] = s.[Id] AND m.[UserId] = {actor.User}
            LEFT JOIN [books].[Revisions] AS r ON r.BookId = b.Id AND r.SpaceId = b.SpaceId AND r.Number = {revision}
            LEFT JOIN [books].[Revisions] AS baseDoc ON baseDoc.BookId = b.Id AND baseDoc.SpaceId = b.SpaceId
                AND baseDoc.Number = TRY_CONVERT(int, JSON_VALUE(r.[Snapshot], '$.Checkpoint'))
            OUTER APPLY (
                SELECT TOP (1) JSON_QUERY(h.[Snapshot], '$.Page') AS [Canvas]
                FROM [books].[Revisions] h
                WHERE h.BookId = b.Id AND h.SpaceId = b.SpaceId AND h.Number > baseDoc.Number AND h.Number <= r.Number
                    AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(h.[Snapshot], '$.Page.Id')) = {page}
                ORDER BY h.Number DESC
            ) edit
            CROSS APPLY OPENJSON(CASE WHEN {revision} = 0 THEN b.[Snapshot] ELSE COALESCE(baseDoc.[Snapshot], r.[Snapshot]) END, '$.Pages')
                WITH ([Id] uniqueidentifier '$.Id', [Canvas] nvarchar(max) '$' AS JSON) AS p
            WHERE b.[SpaceId] = {actor.Space} AND b.[Id] = {book} AND b.[Deleted] IS NULL AND p.[Id] = {page}
            """).SingleOrDefaultAsync(ct);
        return json == null ? null : JsonSerializer.Deserialize<Canvas>(json);
    }

    private sealed class Summary
    {
        public int Version { get; init; }
        public bool Final { get; init; }
        public required string Title { get; init; }
        public required string Pages { get; init; }
        public string? Binding { get; init; }
        public Guid? Soundtrack { get; init; }
    }

    // Leave element arrays in SQL Server, including when browsing an older edition.
    public async Task<Manifest?> Index(Guid book, int revision, CancellationToken ct)
    {
        var row = await db.Database.SqlQuery<Summary>($"""
            SELECT CASE WHEN {revision} = 0 THEN b.[Version] ELSE r.[Number] END AS [Version],
                CAST(CASE WHEN {revision} = 0 THEN b.[Final] WHEN r.[Action] = 'finalize' THEN 1 ELSE 0 END AS bit) AS [Final],
                JSON_VALUE(d.doc, '$.Title') AS [Title], JSON_QUERY(d.doc, '$.Binding') AS [Binding],
                a.[Id] AS [Soundtrack],
                (SELECT JSON_VALUE(p.value, '$.Id') AS [Id], CAST(JSON_VALUE(p.value, '$.Width') AS int) AS Width,
                    CAST(JSON_VALUE(p.value, '$.Height') AS int) AS Height, JSON_VALUE(p.value, '$.Chapter') AS Chapter,
                    JSON_VALUE(p.value, '$.Details.CoverSide') AS Side, JSON_VALUE(p.value, '$.Details.Spread') AS Spread
                 FROM OPENJSON(d.doc, '$.Pages') p ORDER BY CAST(p.[key] AS int) FOR JSON PATH) AS [Pages]
            FROM [books].[Books] b
            INNER JOIN [couple].[Spaces] s ON s.Id = b.SpaceId AND s.Restricted = 0
            INNER JOIN [couple].[Members] m ON m.SpaceId = s.Id AND m.UserId = {actor.User}
            LEFT JOIN [books].[Revisions] r ON r.BookId = b.Id AND r.SpaceId = b.SpaceId AND r.Number = {revision}
            LEFT JOIN [books].[Revisions] baseDoc ON baseDoc.BookId = b.Id AND baseDoc.SpaceId = b.SpaceId
                AND baseDoc.Number = TRY_CONVERT(int, JSON_VALUE(r.[Snapshot], '$.Checkpoint'))
            CROSS APPLY (SELECT CASE WHEN {revision} = 0 THEN b.[Snapshot] ELSE COALESCE(baseDoc.[Snapshot], r.[Snapshot]) END AS doc) d
            LEFT JOIN [media].[Assets] a ON a.Id = TRY_CAST(JSON_VALUE(d.doc, '$.Soundtrack') AS uniqueidentifier)
                AND a.SpaceId = b.SpaceId AND a.Scope = N'shared' AND a.State = N'ready' AND a.Deleted IS NULL
            WHERE b.SpaceId = {actor.Space} AND b.Id = {book} AND b.Deleted IS NULL AND d.doc IS NOT NULL
            """).SingleOrDefaultAsync(ct);
        return row == null ? null : new(book, row.Version, row.Final, row.Title,
            JsonSerializer.Deserialize<PageRef[]>(row.Pages)!, null,
            row.Binding == null ? null : JsonSerializer.Deserialize<Binding>(row.Binding), row.Soundtrack);
    }
}
