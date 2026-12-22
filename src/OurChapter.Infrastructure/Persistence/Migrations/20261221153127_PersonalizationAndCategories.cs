using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalizationAndCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemoryCategories_SpaceId_CategoryId",
                schema: "memories",
                table: "MemoryCategories");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "Since",
                schema: "couple",
                table: "Spaces",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "couple",
                table: "Spaces",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "Engagement",
                schema: "couple",
                table: "Spaces",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "Wedding",
                schema: "couple",
                table: "Spaces",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Position",
                schema: "memories",
                table: "Photos",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Created",
                schema: "memories",
                table: "Memories",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "Creator",
                schema: "memories",
                table: "Memories",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "LastEditor",
                schema: "memories",
                table: "Memories",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Updated",
                schema: "memories",
                table: "Memories",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultArabic",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultName",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DefaultPosition",
                schema: "memories",
                table: "Categories",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultStyle",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Deleted",
                schema: "memories",
                table: "Categories",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Icon",
                schema: "memories",
                table: "Categories",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MemoryCategories_SpaceId_CategoryId_MemoryId",
                schema: "memories",
                table: "MemoryCategories",
                columns: new[] { "SpaceId", "CategoryId", "MemoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Memories_SpaceId_Creator_Date",
                schema: "memories",
                table: "Memories",
                columns: new[] { "SpaceId", "Creator", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MemoryCategories_SpaceId_CategoryId_MemoryId",
                schema: "memories",
                table: "MemoryCategories");

            migrationBuilder.DropIndex(
                name: "IX_Memories_SpaceId_Creator_Date",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "couple",
                table: "Spaces");

            migrationBuilder.DropColumn(
                name: "Engagement",
                schema: "couple",
                table: "Spaces");

            migrationBuilder.DropColumn(
                name: "Wedding",
                schema: "couple",
                table: "Spaces");

            migrationBuilder.DropColumn(
                name: "Position",
                schema: "memories",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "Created",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Creator",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "LastEditor",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Updated",
                schema: "memories",
                table: "Memories");

            migrationBuilder.DropColumn(
                name: "Color",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "DefaultArabic",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "DefaultName",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "DefaultPosition",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "DefaultStyle",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "Deleted",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "Description",
                schema: "memories",
                table: "Categories");

            migrationBuilder.DropColumn(
                name: "Icon",
                schema: "memories",
                table: "Categories");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "Since",
                schema: "couple",
                table: "Spaces",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MemoryCategories_SpaceId_CategoryId",
                schema: "memories",
                table: "MemoryCategories",
                columns: new[] { "SpaceId", "CategoryId" });
        }
    }
}
