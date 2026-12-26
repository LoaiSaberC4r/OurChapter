using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MediaLibraryCreatedIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Assets_SpaceId_Created_Id",
                schema: "media",
                table: "Assets",
                columns: new[] { "SpaceId", "Created", "Id" },
                descending: new[] { false, true, false },
                filter: "[Scope] = N'shared' AND [State] = N'ready' AND [Deleted] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Assets_SpaceId_Created_Id",
                schema: "media",
                table: "Assets");
        }
    }
}
