using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MemoryCollaboration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Interactions_SpaceId_Target_Kind_Owner",
                schema: "collaboration",
                table: "Interactions");

            migrationBuilder.AddColumn<double>(
                name: "Latitude",
                schema: "memories",
                table: "Memories",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Longitude",
                schema: "memories",
                table: "Memories",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Edited",
                schema: "collaboration",
                table: "Interactions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                schema: "collaboration",
                table: "Interactions",
                type: "int",
                nullable: false,
                defaultValue: 1);

            // Earlier versions allowed multiple reactions. Keep the most recent
            // choice per actor, breaking equal timestamps deterministically.
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT *, ROW_NUMBER() OVER (
                        PARTITION BY SpaceId, Target, UserId ORDER BY [At] DESC, Id DESC
                    ) AS rn FROM collaboration.Interactions WHERE Kind = 'reaction'
                )
                DELETE FROM ranked WHERE rn > 1;
                UPDATE collaboration.Interactions SET Owner = UserId WHERE Kind = 'reaction';
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Interactions_SpaceId_Target_Kind_Owner",
                schema: "collaboration",
                table: "Interactions",
                columns: new[] { "SpaceId", "Target", "Kind", "Owner" },
                unique: true,
                filter: "[Kind] IN ('favorite','shared-favorite','reaction')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Interactions_SpaceId_Target_Kind_Owner",
                schema: "collaboration",
                table: "Interactions");

            migrationBuilder.DropColumn(
                name: "Latitude",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Longitude",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Edited",
                schema: "collaboration",
                table: "Interactions");

            migrationBuilder.DropColumn(
                name: "Version",
                schema: "collaboration",
                table: "Interactions");

            migrationBuilder.CreateIndex(
                name: "IX_Interactions_SpaceId_Target_Kind_Owner",
                schema: "collaboration",
                table: "Interactions",
                columns: new[] { "SpaceId", "Target", "Kind", "Owner" },
                unique: true,
                filter: "[Kind] IN ('favorite','shared-favorite')");
        }
    }
}
