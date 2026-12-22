using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GalleryProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Memories_SpaceId_Deleted_Date",
                schema: "memories",
                table: "Memories");

            migrationBuilder.CreateIndex(
                name: "IX_Memories_SpaceId_Deleted_Date_Id",
                schema: "memories",
                table: "Memories",
                columns: new[] { "SpaceId", "Deleted", "Date", "Id" })
                .Annotation("SqlServer:Include", new[] { "Title", "Primary", "Location", "Version" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Memories_SpaceId_Deleted_Date_Id",
                schema: "memories",
                table: "Memories");

            migrationBuilder.CreateIndex(
                name: "IX_Memories_SpaceId_Deleted_Date",
                schema: "memories",
                table: "Memories",
                columns: new[] { "SpaceId", "Deleted", "Date" });
        }
    }
}
