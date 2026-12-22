using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ImportStaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StagedParts",
                schema: "media",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Preview = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Expires = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StagedParts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StagedParts_Operations_SpaceId_Preview",
                        columns: x => new { x.SpaceId, x.Preview },
                        principalSchema: "system",
                        principalTable: "Operations",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_StagedParts_Expires",
                schema: "media",
                table: "StagedParts",
                column: "Expires");

            migrationBuilder.CreateIndex(
                name: "IX_StagedParts_SpaceId_Preview",
                schema: "media",
                table: "StagedParts",
                columns: new[] { "SpaceId", "Preview" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StagedParts",
                schema: "media");
        }
    }
}
