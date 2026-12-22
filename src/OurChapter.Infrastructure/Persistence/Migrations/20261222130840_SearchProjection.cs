using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SearchProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BodyKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey(ISNULL([Description],N''))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "LocationKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey(ISNULL([Location],N''))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "TitleKey",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                computedColumnSql: "CONVERT(nvarchar(200),dbo.SearchKey([Title]))",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "NameKey",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true,
                computedColumnSql: "dbo.SearchKey([Name]+N' '+ISNULL([Arabic],N''))",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memories_SpaceId_TitleKey_Id",
                schema: "memories",
                table: "Memories",
                columns: new[] { "SpaceId", "TitleKey", "Id" },
                filter: "[Deleted] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Memories_SpaceId_TitleKey_Id",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "BodyKey",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "LocationKey",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "TitleKey",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "NameKey",
                schema: "memories",
                table: "Categories");
        }
    }
}
