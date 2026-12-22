using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class NotificationsAndSupport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "Resource",
                schema: "notifications",
                table: "Notices",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Muted",
                schema: "identity",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.CreateTable(
                name: "PushAttempts",
                schema: "notifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Device = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Notice = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PushAttempts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Support",
                schema: "administration",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Closed = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Support", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PushAttempts_Notice_Device",
                schema: "notifications",
                table: "PushAttempts",
                columns: new[] { "Notice", "Device" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Support_UserId_Closed",
                schema: "administration",
                table: "Support",
                columns: new[] { "UserId", "Closed" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PushAttempts",
                schema: "notifications");

            migrationBuilder.DropTable(
                name: "Support",
                schema: "administration");

            migrationBuilder.DropColumn(
                name: "Resource",
                schema: "notifications",
                table: "Notices");

            migrationBuilder.DropColumn(
                name: "Muted",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
