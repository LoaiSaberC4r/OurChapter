using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MaterializeMemoryKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "TitleKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true,
                oldComputedColumnSql: "CONVERT(nvarchar(200),dbo.SearchKey([Title]))");

            migrationBuilder.AlterColumn<string>(
                name: "LocationKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true,
                oldComputedColumnSql: "dbo.SearchKey(ISNULL([Location],N''))");

            migrationBuilder.AlterColumn<string>(
                name: "BodyKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true,
                oldComputedColumnSql: "dbo.SearchKey(ISNULL([Description],N''))");

            const string trigger = """
                CREATE TRIGGER memories.ProjectSearch ON memories.Memories AFTER INSERT, UPDATE AS
                BEGIN
                    SET NOCOUNT ON;
                    IF NOT (UPDATE(Title) OR UPDATE(Location) OR UPDATE(Description)) RETURN;
                    UPDATE m SET TitleKey=CONVERT(nvarchar(200),dbo.SearchKey(i.Title)),
                        LocationKey=dbo.SearchKey(ISNULL(i.Location,N'')),
                        BodyKey=dbo.SearchKey(ISNULL(i.Description,N''))
                    FROM memories.Memories m JOIN inserted i ON m.SpaceId=i.SpaceId AND m.Id=i.Id;
                END
                """;
            migrationBuilder.Sql("EXEC(N'" + trigger.Replace("'", "''") + "')");
            migrationBuilder.Sql("""
                DECLARE @cursor uniqueidentifier=NULL;
                DECLARE @batch TABLE (Id uniqueidentifier PRIMARY KEY);
                WHILE 1=1
                BEGIN
                    DELETE FROM @batch;
                    INSERT @batch SELECT TOP (100) Id FROM memories.Memories
                        WHERE @cursor IS NULL OR Id>@cursor ORDER BY Id;
                    IF @@ROWCOUNT=0 BREAK;
                    UPDATE m SET Title=m.Title FROM memories.Memories m JOIN @batch q ON m.Id=q.Id;
                    SELECT TOP(1) @cursor=Id FROM @batch ORDER BY Id DESC;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER memories.ProjectSearch");
            migrationBuilder.AlterColumn<string>(
                name: "TitleKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                computedColumnSql: "CONVERT(nvarchar(200),dbo.SearchKey([Title]))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LocationKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey(ISNULL([Location],N''))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "BodyKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey(ISNULL([Description],N''))",
                stored: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);
        }
    }
}
