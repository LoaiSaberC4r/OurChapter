using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BoundedPagesAndReadingRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ChapterCount",
                schema: "books",
                table: "Books",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "CoverMediaId",
                schema: "books",
                table: "Books",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PageCount",
                schema: "books",
                table: "Books",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "PayloadBytes",
                schema: "books",
                table: "Books",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StorageVersion",
                schema: "books",
                table: "Books",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "BookPages",
                schema: "books",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Width = table.Column<int>(type: "int", nullable: false),
                    Height = table.Column<int>(type: "int", nullable: false),
                    Chapter = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ChapterId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CoverSide = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: true),
                    Spread = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    SourceMemory = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CanvasJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookPages", x => new { x.BookId, x.PageId });
                    table.UniqueConstraint("AK_BookPages_SpaceId_BookId_PageId", x => new { x.SpaceId, x.BookId, x.PageId });
                    table.ForeignKey(
                        name: "FK_BookPages_Books_SpaceId_BookId",
                        columns: x => new { x.SpaceId, x.BookId },
                        principalSchema: "books",
                        principalTable: "Books",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "ReadingRooms",
                schema: "collaboration",
                columns: table => new
                {
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BookId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    HostUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GuestUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ControllerUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    PageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Joined = table.Column<bool>(type: "bit", nullable: false),
                    Until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReadingRooms", x => new { x.SpaceId, x.BookId });
                    table.ForeignKey(
                        name: "FK_ReadingRooms_Books_SpaceId_BookId",
                        columns: x => new { x.SpaceId, x.BookId },
                        principalSchema: "books",
                        principalTable: "Books",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "BookElementKeys",
                schema: "books",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsGroup = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BookElementKeys", x => new { x.BookId, x.KeyId });
                    table.ForeignKey(
                        name: "FK_BookElementKeys_BookPages_SpaceId_BookId_PageId",
                        columns: x => new { x.SpaceId, x.BookId, x.PageId },
                        principalSchema: "books",
                        principalTable: "BookPages",
                        principalColumns: new[] { "SpaceId", "BookId", "PageId" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BookElementKeys_SpaceId_BookId_PageId",
                schema: "books",
                table: "BookElementKeys",
                columns: new[] { "SpaceId", "BookId", "PageId" });

            migrationBuilder.CreateIndex(
                name: "IX_BookPages_SpaceId_BookId_Position",
                schema: "books",
                table: "BookPages",
                columns: new[] { "SpaceId", "BookId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_BookPages_SpaceId_BookId_SourceMemory",
                schema: "books",
                table: "BookPages",
                columns: new[] { "SpaceId", "BookId", "SourceMemory" },
                filter: "[SourceMemory] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ReadingRooms_Until",
                schema: "collaboration",
                table: "ReadingRooms",
                column: "Until");

            // Update books.ProjectSearch so StorageVersion = 1 page-backed books do not re-parse all pages on single-page edits.
            const string bookTrigger = """
                CREATE OR ALTER TRIGGER books.ProjectSearch ON books.Books AFTER INSERT, UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT (UPDATE(Snapshot) OR UPDATE(Deleted) OR UPDATE(StorageVersion)) RETURN;
                    IF EXISTS (SELECT 1 FROM inserted WHERE StorageVersion = 0)
                    BEGIN
                        DELETE l FROM books.SearchLines l
                        JOIN inserted b ON b.SpaceId = l.SpaceId AND b.Id = l.BookId
                        WHERE b.StorageVersion = 0;

                        INSERT books.SearchLines (SpaceId, BookId, PageId, Position, Summary, SearchKey)
                        SELECT b.SpaceId, b.Id, p.Id, hit.Position, LEFT(hit.Body, 160), dbo.SearchKey(hit.Body)
                        FROM inserted b
                        CROSS APPLY OPENJSON(b.Snapshot, '$.Pages') WITH
                            (Id uniqueidentifier, Chapter nvarchar(200), Elements nvarchar(max) AS JSON) p
                        CROSS APPLY (
                            SELECT -1 Position, p.Chapter Body WHERE p.Chapter IS NOT NULL
                            UNION ALL
                            SELECT CONVERT(int, j.[key]), e.[Text] FROM OPENJSON(p.Elements) j
                            CROSS APPLY OPENJSON(j.value) WITH (Kind nvarchar(32), [Text] nvarchar(max)) e
                            WHERE e.Kind IN ('text', 'date') AND e.[Text] IS NOT NULL
                        ) hit
                        WHERE b.StorageVersion = 0 AND b.Deleted IS NULL;
                    END;
                    IF EXISTS (
                        SELECT 1 FROM inserted i
                        LEFT JOIN deleted d ON d.SpaceId = i.SpaceId AND d.Id = i.Id
                        WHERE i.StorageVersion = 1
                          AND ((i.Deleted IS NOT NULL AND (d.Id IS NULL OR d.Deleted IS NULL))
                            OR (i.Deleted IS NULL AND d.Deleted IS NOT NULL))
                    )
                    BEGIN
                        DELETE l FROM books.SearchLines l
                        JOIN inserted b ON b.SpaceId = l.SpaceId AND b.Id = l.BookId
                        WHERE b.StorageVersion = 1 AND b.Deleted IS NOT NULL;

                        DELETE l FROM books.SearchLines l
                        JOIN inserted i ON i.SpaceId = l.SpaceId AND i.Id = l.BookId
                        JOIN deleted d ON d.SpaceId = i.SpaceId AND d.Id = i.Id
                        WHERE i.StorageVersion = 1 AND i.Deleted IS NULL AND d.Deleted IS NOT NULL;

                        INSERT books.SearchLines (SpaceId, BookId, PageId, Position, Summary, SearchKey)
                        SELECT p.SpaceId, p.BookId, p.PageId, hit.Position, LEFT(hit.Body, 160), dbo.SearchKey(hit.Body)
                        FROM inserted i
                        JOIN deleted d ON d.SpaceId = i.SpaceId AND d.Id = i.Id
                        JOIN books.BookPages p ON p.SpaceId = i.SpaceId AND p.BookId = i.Id
                        CROSS APPLY OPENJSON(p.CanvasJson) WITH
                            (Chapter nvarchar(200), Elements nvarchar(max) AS JSON) c
                        CROSS APPLY (
                            SELECT -1 Position, c.Chapter Body WHERE c.Chapter IS NOT NULL
                            UNION ALL
                            SELECT CONVERT(int, j.[key]), e.[Text] FROM OPENJSON(c.Elements) j
                            CROSS APPLY OPENJSON(j.value) WITH (Kind nvarchar(32), [Text] nvarchar(max)) e
                            WHERE e.Kind IN ('text', 'date') AND e.[Text] IS NOT NULL
                        ) hit
                        WHERE i.StorageVersion = 1 AND i.Deleted IS NULL AND d.Deleted IS NOT NULL;
                    END;
                END
                """;
            migrationBuilder.Sql("EXEC(N'" + bookTrigger.Replace("'", "''") + "')");

            // Per-page search projection: single-page edits touch only the edited PageId in books.SearchLines.
            const string pageTrigger = """
                CREATE OR ALTER TRIGGER books.ProjectPageSearch ON books.BookPages AFTER INSERT, UPDATE, DELETE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF EXISTS (SELECT 1 FROM inserted) AND EXISTS (SELECT 1 FROM deleted) AND NOT UPDATE(CanvasJson) RETURN;
                    DELETE l FROM books.SearchLines l
                    WHERE EXISTS (
                        SELECT 1 FROM deleted d WHERE d.SpaceId = l.SpaceId AND d.BookId = l.BookId AND d.PageId = l.PageId
                    ) OR EXISTS (
                        SELECT 1 FROM inserted i WHERE i.SpaceId = l.SpaceId AND i.BookId = l.BookId AND i.PageId = l.PageId
                    );
                    INSERT books.SearchLines (SpaceId, BookId, PageId, Position, Summary, SearchKey)
                    SELECT p.SpaceId, p.BookId, p.PageId, hit.Position, LEFT(hit.Body, 160), dbo.SearchKey(hit.Body)
                    FROM inserted p
                    JOIN books.Books b ON b.SpaceId = p.SpaceId AND b.Id = p.BookId AND b.Deleted IS NULL
                    CROSS APPLY OPENJSON(p.CanvasJson) WITH
                        (Chapter nvarchar(200), Elements nvarchar(max) AS JSON) c
                    CROSS APPLY (
                        SELECT -1 Position, c.Chapter Body WHERE c.Chapter IS NOT NULL
                        UNION ALL
                        SELECT CONVERT(int, j.[key]), e.[Text] FROM OPENJSON(c.Elements) j
                        CROSS APPLY OPENJSON(j.value) WITH (Kind nvarchar(32), [Text] nvarchar(max)) e
                        WHERE e.Kind IN ('text', 'date') AND e.[Text] IS NOT NULL
                    ) hit;
                END
                """;
            migrationBuilder.Sql("EXEC(N'" + pageTrigger.Replace("'", "''") + "')");

            // Idempotent resumable batched backfill of existing V2 books into books.BookPages and books.BookElementKeys.
            // Wrapped in EXEC(...) so SQL Server defers column resolution until after ALTER TABLE runs in idempotent scripts.
            // Legacy V1 books (Binding IS NULL) stay StorageVersion = 0 and continue operating unchanged.
            const string backfill = """
                DECLARE @cursor uniqueidentifier = NULL;
                DECLARE @batch TABLE (SpaceId uniqueidentifier NOT NULL, Id uniqueidentifier NOT NULL PRIMARY KEY);
                WHILE 1 = 1
                BEGIN
                    DELETE FROM @batch;
                    INSERT @batch (SpaceId, Id)
                    SELECT TOP (8) SpaceId, Id
                    FROM books.Books
                    WHERE StorageVersion = 0
                      AND JSON_QUERY(Snapshot, '$.Binding') IS NOT NULL
                      AND (@cursor IS NULL OR Id > @cursor)
                    ORDER BY Id;
                    IF @@ROWCOUNT = 0 BREAK;

                    DELETE k FROM books.BookElementKeys k JOIN @batch q ON k.SpaceId = q.SpaceId AND k.BookId = q.Id;
                    DELETE p FROM books.BookPages p JOIN @batch q ON p.SpaceId = q.SpaceId AND p.BookId = q.Id;

                    INSERT books.BookPages (SpaceId, BookId, PageId, Position, Width, Height, Chapter, ChapterId, CoverSide, Spread, SourceMemory, CanvasJson)
                    SELECT b.SpaceId, b.Id, p.Id, CONVERT(int, j.[key]), p.Width, p.Height, p.Chapter, p.ChapterId, p.CoverSide, p.Spread, p.SourceMemory, j.value
                    FROM books.Books b
                    JOIN @batch q ON b.SpaceId = q.SpaceId AND b.Id = q.Id
                    CROSS APPLY OPENJSON(b.Snapshot, '$.Pages') j
                    CROSS APPLY OPENJSON(j.value) WITH (
                        Id uniqueidentifier '$.Id',
                        Width int '$.Width',
                        Height int '$.Height',
                        Chapter nvarchar(200) '$.Chapter',
                        ChapterId uniqueidentifier '$.Details.ChapterId',
                        CoverSide nvarchar(16) '$.Details.CoverSide',
                        Spread uniqueidentifier '$.Details.Spread',
                        SourceMemory uniqueidentifier '$.SourceMemory'
                    ) p;

                    INSERT books.BookElementKeys (SpaceId, BookId, PageId, KeyId, IsGroup)
                    SELECT DISTINCT p.SpaceId, p.BookId, p.PageId, k.KeyId, k.IsGroup
                    FROM books.BookPages p
                    JOIN @batch q ON p.SpaceId = q.SpaceId AND p.BookId = q.Id
                    CROSS APPLY (
                        SELECT TRY_CONVERT(uniqueidentifier, JSON_VALUE(e.value, '$.Id')) AS KeyId, CAST(0 AS bit) AS IsGroup
                        FROM OPENJSON(p.CanvasJson, '$.Elements') e
                        UNION ALL
                        SELECT TRY_CONVERT(uniqueidentifier, JSON_VALUE(e.value, '$.Style.Group')) AS KeyId, CAST(1 AS bit) AS IsGroup
                        FROM OPENJSON(p.CanvasJson, '$.Elements') e
                        WHERE JSON_VALUE(e.value, '$.Style.Group') IS NOT NULL
                    ) k
                    WHERE k.KeyId IS NOT NULL;

                    UPDATE b
                    SET StorageVersion = 1,
                        PageCount = (SELECT COUNT(*) FROM books.BookPages bp WHERE bp.SpaceId = b.SpaceId AND bp.BookId = b.Id),
                        ChapterCount = (SELECT COUNT(*) FROM OPENJSON(b.Snapshot, '$.Binding.Chapters')),
                        CoverMediaId = TRY_CONVERT(uniqueidentifier, JSON_VALUE(b.Snapshot, '$.Cover')),
                        PayloadBytes = CAST(DATALENGTH(b.Snapshot) / 2 AS int),
                        Snapshot = JSON_MODIFY(b.Snapshot, '$.Pages', JSON_QUERY(N'[]'))
                    FROM books.Books b
                    JOIN @batch q ON b.SpaceId = q.SpaceId AND b.Id = q.Id;

                    SELECT TOP (1) @cursor = Id FROM @batch ORDER BY Id DESC;
                END
                """;
            migrationBuilder.Sql("EXEC(N'" + backfill.Replace("'", "''") + "')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            const string originalTrigger = """
                CREATE OR ALTER TRIGGER books.ProjectSearch ON books.Books AFTER INSERT, UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT (UPDATE(Snapshot) OR UPDATE(Deleted)) RETURN;
                    DELETE l FROM books.SearchLines l JOIN inserted b ON b.SpaceId=l.SpaceId AND b.Id=l.BookId;
                    INSERT books.SearchLines (SpaceId,BookId,PageId,Position,Summary,SearchKey)
                    SELECT b.SpaceId,b.Id,p.Id,hit.Position,LEFT(hit.Body,160),dbo.SearchKey(hit.Body)
                    FROM inserted b
                    CROSS APPLY OPENJSON(b.Snapshot,'$.Pages') WITH
                        (Id uniqueidentifier,Chapter nvarchar(200),Elements nvarchar(max) AS JSON) p
                    CROSS APPLY (
                        SELECT -1 Position,p.Chapter Body WHERE p.Chapter IS NOT NULL
                        UNION ALL
                        SELECT CONVERT(int,j.[key]),e.[Text] FROM OPENJSON(p.Elements) j
                        CROSS APPLY OPENJSON(j.value) WITH (Kind nvarchar(32),[Text] nvarchar(max)) e
                        WHERE e.Kind IN ('text','date') AND e.[Text] IS NOT NULL
                    ) hit
                    WHERE b.Deleted IS NULL;
                END
                """;
            migrationBuilder.Sql("EXEC(N'" + originalTrigger.Replace("'", "''") + "')");

            migrationBuilder.DropTable(
                name: "BookElementKeys",
                schema: "books");

            migrationBuilder.DropTable(
                name: "ReadingRooms",
                schema: "collaboration");

            migrationBuilder.DropTable(
                name: "BookPages",
                schema: "books");

            migrationBuilder.DropColumn(
                name: "ChapterCount",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "CoverMediaId",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "PageCount",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "PayloadBytes",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "StorageVersion",
                schema: "books",
                table: "Books");
        }
    }
}
