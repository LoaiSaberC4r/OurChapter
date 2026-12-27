using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReadingPositions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Bookmarks",
                schema: "books",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Bookmarks", x => new { x.BookId, x.UserId, x.Revision });
                    table.ForeignKey(
                        name: "FK_Bookmarks_Books_SpaceId_BookId",
                        columns: x => new { x.SpaceId, x.BookId },
                        principalSchema: "books",
                        principalTable: "Books",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bookmarks_SpaceId_BookId",
                schema: "books",
                table: "Bookmarks",
                columns: new[] { "SpaceId", "BookId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Bookmarks",
                schema: "books");
        }
    }
}
