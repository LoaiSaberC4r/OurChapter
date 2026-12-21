using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Library : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "media");

            migrationBuilder.EnsureSchema(
                name: "administration");

            migrationBuilder.EnsureSchema(
                name: "memories");

            migrationBuilder.CreateTable(
                name: "Assets",
                schema: "media",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Scope = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Mime = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Size = table.Column<long>(type: "bigint", nullable: false),
                    Received = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Deleted = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Width = table.Column<int>(type: "int", nullable: false),
                    Height = table.Column<int>(type: "int", nullable: false),
                    CapsuleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Assets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Assets_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Assets_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Catalog",
                schema: "administration",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    English = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Arabic = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Definition = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Published = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Catalog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Categories",
                schema: "memories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Arabic = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Image = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Position = table.Column<int>(type: "int", nullable: false),
                    Hidden = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Categories", x => x.Id);
                    table.UniqueConstraint("AK_Categories_SpaceId_Id", x => new { x.SpaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_Categories_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Invitations",
                schema: "couple",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Digest = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Until = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invitations_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Chunks",
                schema: "media",
                columns: table => new
                {
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Offset = table.Column<long>(type: "bigint", nullable: false),
                    Key = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Size = table.Column<int>(type: "int", nullable: false),
                    Hash = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Chunks", x => new { x.AssetId, x.Offset });
                    table.ForeignKey(
                        name: "FK_Chunks_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "media",
                        principalTable: "Assets",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Memories",
                schema: "memories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Primary = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Location = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Tags = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Links = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Extras = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Deleted = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memories", x => x.Id);
                    table.UniqueConstraint("AK_Memories_SpaceId_Id", x => new { x.SpaceId, x.Id });
                    table.CheckConstraint("CK_Memory_Required", "LEN(LTRIM([Title]))>0 AND [Date]>'00010101'");
                    table.ForeignKey(
                        name: "FK_Memories_Assets_Primary",
                        column: x => x.Primary,
                        principalSchema: "media",
                        principalTable: "Assets",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Memories_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "MemoryCategories",
                schema: "memories",
                columns: table => new
                {
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemoryCategories", x => new { x.MemoryId, x.CategoryId });
                    table.ForeignKey(
                        name: "FK_MemoryCategories_Categories_SpaceId_CategoryId",
                        columns: x => new { x.SpaceId, x.CategoryId },
                        principalSchema: "memories",
                        principalTable: "Categories",
                        principalColumns: new[] { "SpaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_MemoryCategories_Memories_SpaceId_MemoryId",
                        columns: x => new { x.SpaceId, x.MemoryId },
                        principalSchema: "memories",
                        principalTable: "Memories",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "Photos",
                schema: "memories",
                columns: table => new
                {
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AssetId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Photos", x => new { x.MemoryId, x.AssetId });
                    table.ForeignKey(
                        name: "FK_Photos_Assets_AssetId",
                        column: x => x.AssetId,
                        principalSchema: "media",
                        principalTable: "Assets",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Photos_Memories_SpaceId_MemoryId",
                        columns: x => new { x.SpaceId, x.MemoryId },
                        principalSchema: "memories",
                        principalTable: "Memories",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Assets_SpaceId_State_Deleted",
                schema: "media",
                table: "Assets",
                columns: new[] { "SpaceId", "State", "Deleted" });

            migrationBuilder.CreateIndex(
                name: "IX_Assets_UserId_Scope",
                schema: "media",
                table: "Assets",
                columns: new[] { "UserId", "Scope" });

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_Digest",
                schema: "couple",
                table: "Invitations",
                column: "Digest",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invitations_SpaceId",
                schema: "couple",
                table: "Invitations",
                column: "SpaceId",
                unique: true,
                filter: "[State] = N'pending'");

            migrationBuilder.CreateIndex(
                name: "IX_Memories_Primary",
                schema: "memories",
                table: "Memories",
                column: "Primary");

            migrationBuilder.CreateIndex(
                name: "IX_Memories_SpaceId_Deleted_Date",
                schema: "memories",
                table: "Memories",
                columns: new[] { "SpaceId", "Deleted", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_MemoryCategories_SpaceId_CategoryId",
                schema: "memories",
                table: "MemoryCategories",
                columns: new[] { "SpaceId", "CategoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_MemoryCategories_SpaceId_MemoryId",
                schema: "memories",
                table: "MemoryCategories",
                columns: new[] { "SpaceId", "MemoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_Photos_AssetId",
                schema: "memories",
                table: "Photos",
                column: "AssetId");

            migrationBuilder.CreateIndex(
                name: "IX_Photos_SpaceId_MemoryId",
                schema: "memories",
                table: "Photos",
                columns: new[] { "SpaceId", "MemoryId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Catalog",
                schema: "administration");

            migrationBuilder.DropTable(
                name: "Chunks",
                schema: "media");

            migrationBuilder.DropTable(
                name: "Invitations",
                schema: "couple");

            migrationBuilder.DropTable(
                name: "MemoryCategories",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Photos",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Categories",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Memories",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Assets",
                schema: "media");
        }
    }
}
