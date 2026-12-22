using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StorageAccounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PreviewKey",
                schema: "media",
                table: "Assets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Orphans",
                schema: "media",
                columns: table => new
                {
                    ObjectId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Variant = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Seen = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orphans", x => new { x.ObjectId, x.Variant });
                });

            migrationBuilder.CreateTable(
                name: "Usage",
                schema: "media",
                columns: table => new
                {
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Originals = table.Column<long>(type: "bigint", nullable: false),
                    Derivatives = table.Column<long>(type: "bigint", nullable: false),
                    Temporary = table.Column<long>(type: "bigint", nullable: false),
                    Artifacts = table.Column<long>(type: "bigint", nullable: false),
                    Retained = table.Column<long>(type: "bigint", nullable: false),
                    Referenced = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Usage", x => new { x.SpaceId, x.UserId, x.Day });
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Orphans",
                schema: "media");

            migrationBuilder.DropTable(
                name: "Usage",
                schema: "media");

            migrationBuilder.DropColumn(
                name: "PreviewKey",
                schema: "media",
                table: "Assets");
        }
    }
}
