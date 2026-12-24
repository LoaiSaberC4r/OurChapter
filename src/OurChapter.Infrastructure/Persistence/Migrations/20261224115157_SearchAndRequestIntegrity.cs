using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SearchAndRequestIntegrity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                schema: "books",
                table: "Revisions",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RequestHash",
                schema: "publishing",
                table: "Exports",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ArabicKey",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey(ISNULL([Arabic],N''))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "EnglishKey",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey([Name])",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleKey",
                schema: "capsules",
                table: "Capsules",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey([Title])",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleKey",
                schema: "books",
                table: "Books",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey([Title])",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "MediaKey",
                schema: "media",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey([Mime]+N' '+[Kind])",
                stored: true);

            // SQL-only read projection. Store only the searchable fields of
            // the current book, never a revision, link, note or fallback.
            migrationBuilder.Sql("""
                CREATE TABLE books.SearchLines (
                    SpaceId uniqueidentifier NOT NULL,
                    BookId uniqueidentifier NOT NULL,
                    PageId uniqueidentifier NOT NULL,
                    Position int NOT NULL,
                    Summary nvarchar(160) NOT NULL,
                    SearchKey nvarchar(max) NOT NULL,
                    CONSTRAINT PK_SearchLines PRIMARY KEY (SpaceId, BookId, PageId, Position),
                    CONSTRAINT FK_SearchLines_Books FOREIGN KEY (SpaceId, BookId)
                        REFERENCES books.Books (SpaceId, Id) ON DELETE CASCADE
                )
                """);
            // CREATE TRIGGER must start its own batch even inside an idempotent script.
            const string trigger = """
                CREATE TRIGGER books.ProjectSearch ON books.Books AFTER INSERT, UPDATE AS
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
            migrationBuilder.Sql("EXEC(N'" + trigger.Replace("'", "''") + "')");
            migrationBuilder.Sql("""
                DECLARE @cursor uniqueidentifier=NULL;
                DECLARE @batch TABLE (Id uniqueidentifier PRIMARY KEY);
                WHILE 1=1
                BEGIN
                    DELETE FROM @batch;
                    INSERT @batch SELECT TOP (8) Id FROM books.Books
                        WHERE Deleted IS NULL AND (@cursor IS NULL OR Id>@cursor) ORDER BY Id;
                    IF @@ROWCOUNT=0 BREAK;
                    UPDATE b SET Snapshot=b.Snapshot FROM books.Books b JOIN @batch q ON b.Id=q.Id;
                    SELECT TOP(1) @cursor=Id FROM @batch ORDER BY Id DESC;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER books.ProjectSearch; DROP TABLE books.SearchLines;");
            migrationBuilder.DropColumn(
                name: "ArabicKey",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "EnglishKey",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "TitleKey",
                schema: "capsules",
                table: "Capsules");

            migrationBuilder.DropColumn(
                name: "TitleKey",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "MediaKey",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                schema: "books",
                table: "Revisions");

            migrationBuilder.DropColumn(
                name: "RequestHash",
                schema: "publishing",
                table: "Exports");
        }
    }
}
