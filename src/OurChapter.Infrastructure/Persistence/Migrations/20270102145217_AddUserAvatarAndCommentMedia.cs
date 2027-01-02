using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAvatarAndCommentMedia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "MediaId",
                schema: "collaboration",
                table: "Interactions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AvatarMediaId",
                schema: "identity",
                table: "AspNetUsers",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MediaId",
                schema: "collaboration",
                table: "Interactions");

            migrationBuilder.DropColumn(
                name: "AvatarMediaId",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
