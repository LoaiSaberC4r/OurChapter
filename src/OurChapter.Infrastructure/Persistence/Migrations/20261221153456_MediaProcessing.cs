using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MediaProcessing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Captured",
                schema: "media",
                table: "Assets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Digest",
                schema: "media",
                table: "Assets",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DuplicateOf",
                schema: "media",
                table: "Assets",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastActivity",
                schema: "media",
                table: "Assets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Seconds",
                schema: "media",
                table: "Assets",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Voice",
                schema: "media",
                table: "Assets",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Assets_SpaceId_Digest_Voice",
                schema: "media",
                table: "Assets",
                columns: new[] { "SpaceId", "Digest", "Voice" },
                filter: "[Scope] = N'shared' AND [Digest] IS NOT NULL AND [Deleted] IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Assets_SpaceId_Digest_Voice",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Captured",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Digest",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "DuplicateOf",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "LastActivity",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Seconds",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "Voice",
                schema: "media",
                table: "Assets");
        }
    }
}
