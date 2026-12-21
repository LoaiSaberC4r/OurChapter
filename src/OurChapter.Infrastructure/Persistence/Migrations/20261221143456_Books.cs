using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Books : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "books");

            migrationBuilder.CreateTable(
                name: "Books",
                schema: "books",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Snapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Final = table.Column<bool>(type: "bit", nullable: false),
                    Cursor = table.Column<int>(type: "int", nullable: false),
                    Redo = table.Column<int>(type: "int", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Deleted = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Books", x => x.Id);
                    table.UniqueConstraint("AK_Books_SpaceId_Id", x => new { x.SpaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_Books_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Revisions",
                schema: "books",
                columns: table => new
                {
                    BookId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Author = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Operation = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Snapshot = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Parent = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Revisions", x => new { x.BookId, x.Number });
                    table.ForeignKey(
                        name: "FK_Revisions_Books_SpaceId_BookId",
                        columns: x => new { x.SpaceId, x.BookId },
                        principalSchema: "books",
                        principalTable: "Books",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Revisions_SpaceId_BookId",
                schema: "books",
                table: "Revisions",
                columns: new[] { "SpaceId", "BookId" });

            migrationBuilder.CreateIndex(
                name: "IX_Revisions_SpaceId_Operation",
                schema: "books",
                table: "Revisions",
                columns: new[] { "SpaceId", "Operation" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Revisions",
                schema: "books");

            migrationBuilder.DropTable(
                name: "Books",
                schema: "books");
        }
    }
}
