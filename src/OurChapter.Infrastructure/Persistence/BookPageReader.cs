using System.Text.Json;
using OurChapter.Application.Books;

namespace OurChapter.Infrastructure.Persistence;

internal sealed class BookPageReader(OurChapterDbContext db, Actor actor) : IBookPageReader
{
    public async Task<Canvas?> Find(Guid book, Guid page, CancellationToken ct)
    {
        // Design.Snapshot stores PascalCase JSON. The SQL projection returns one canvas only.
        // SQL queries bypass EF filters, so scope the book by user, membership and space explicitly.
        var json = await db.Database.SqlQuery<string>($"""
            SELECT p.[Canvas] AS [Value]
            FROM [books].[Books] AS b
            INNER JOIN [couple].[Spaces] AS s ON s.[Id] = b.[SpaceId] AND s.[Restricted] = 0
            INNER JOIN [couple].[Members] AS m ON m.[SpaceId] = s.[Id] AND m.[UserId] = {actor.User}
            CROSS APPLY OPENJSON(b.[Snapshot], '$.Pages')
                WITH ([Id] uniqueidentifier '$.Id', [Canvas] nvarchar(max) '$' AS JSON) AS p
            WHERE b.[SpaceId] = {actor.Space} AND b.[Id] = {book} AND b.[Deleted] IS NULL AND p.[Id] = {page}
            """).SingleOrDefaultAsync(ct);
        return json == null ? null : JsonSerializer.Deserialize<Canvas>(json);
    }
}
