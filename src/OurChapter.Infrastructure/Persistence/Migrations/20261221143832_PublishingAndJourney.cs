using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PublishingAndJourney : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "capsules");

            migrationBuilder.EnsureSchema(
                name: "publishing");

            migrationBuilder.EnsureSchema(
                name: "collaboration");

            migrationBuilder.EnsureSchema(
                name: "notifications");

            migrationBuilder.CreateTable(
                name: "Capsules",
                schema: "capsules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Author = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Recipient = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Opens = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Sealed = table.Column<bool>(type: "bit", nullable: false),
                    Contents = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Capsules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Exports",
                schema: "publishing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Session = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Operation = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: true),
                    Options = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Warning = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Exports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Interactions",
                schema: "collaboration",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Resource = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Parent = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Owner = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Body = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Interactions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Notices",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Read = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Notices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "References",
                schema: "publishing",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Revoked = table.Column<bool>(type: "bit", nullable: false),
                    Scale = table.Column<int>(type: "int", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_References", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Capsules_SpaceId_Recipient_Opens",
                schema: "capsules",
                table: "Capsules",
                columns: new[] { "SpaceId", "Recipient", "Opens" });

            migrationBuilder.CreateIndex(
                name: "IX_Exports_SpaceId_Until",
                schema: "publishing",
                table: "Exports",
                columns: new[] { "SpaceId", "Until" });

            migrationBuilder.CreateIndex(
                name: "IX_Exports_UserId_Operation",
                schema: "publishing",
                table: "Exports",
                columns: new[] { "UserId", "Operation" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Interactions_SpaceId_Target_At",
                schema: "collaboration",
                table: "Interactions",
                columns: new[] { "SpaceId", "Target", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Interactions_SpaceId_Target_Kind_Owner",
                schema: "collaboration",
                table: "Interactions",
                columns: new[] { "SpaceId", "Target", "Kind", "Owner" },
                unique: true,
                filter: "[Kind] IN ('favorite','shared-favorite')");

            migrationBuilder.CreateIndex(
                name: "IX_Notices_UserId_At",
                schema: "notifications",
                table: "Notices",
                columns: new[] { "UserId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Notices_UserId_Source_Kind",
                schema: "notifications",
                table: "Notices",
                columns: new[] { "UserId", "Source", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_References_SpaceId_Target",
                schema: "publishing",
                table: "References",
                columns: new[] { "SpaceId", "Target" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Capsules",
                schema: "capsules");

            migrationBuilder.DropTable(
                name: "Exports",
                schema: "publishing");

            migrationBuilder.DropTable(
                name: "Interactions",
                schema: "collaboration");

            migrationBuilder.DropTable(
                name: "Notices",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "References",
                schema: "publishing");
        }
    }
}
