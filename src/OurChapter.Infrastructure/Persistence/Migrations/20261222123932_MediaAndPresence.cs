using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MediaAndPresence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastActive",
                schema: "identity",
                table: "Sessions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "FilenameDate",
                schema: "media",
                table: "Assets",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HashVersion",
                schema: "media",
                table: "Assets",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "ImageHash",
                schema: "media",
                table: "Assets",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Metadata",
                schema: "media",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Presence",
                schema: "collaboration",
                columns: table => new
                {
                    Instance = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Connection = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Session = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Memory = table.Column<bool>(type: "bit", nullable: false),
                    Expires = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Presence", x => new { x.Instance, x.Connection });
                    table.ForeignKey(
                        name: "FK_Presence_Sessions_Session",
                        column: x => x.Session,
                        principalSchema: "identity",
                        principalTable: "Sessions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Presence_Expires",
                schema: "collaboration",
                table: "Presence",
                column: "Expires");

            migrationBuilder.CreateIndex(
                name: "IX_Presence_Session",
                schema: "collaboration",
                table: "Presence",
                column: "Session");

            migrationBuilder.CreateIndex(
                name: "IX_Presence_SpaceId_Target_Expires",
                schema: "collaboration",
                table: "Presence",
                columns: new[] { "SpaceId", "Target", "Expires" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Presence",
                schema: "collaboration");

            migrationBuilder.DropColumn(
                name: "LastActive",
                schema: "identity",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "FilenameDate",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "HashVersion",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "ImageHash",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Metadata",
                schema: "media",
                table: "Assets");
        }
    }
}
