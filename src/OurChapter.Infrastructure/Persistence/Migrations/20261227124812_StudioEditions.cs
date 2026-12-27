using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class StudioEditions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Recorded",
                schema: "books",
                table: "Revisions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Books_SpaceId_Deleted_Final_Updated_Id",
                schema: "books",
                table: "Books",
                columns: new[] { "SpaceId", "Deleted", "Final", "Updated", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Books_SpaceId_Deleted_Final_Updated_Id",
                schema: "books",
                table: "Books");

            migrationBuilder.DropColumn(
                name: "Recorded",
                schema: "books",
                table: "Revisions");
        }
    }
}
