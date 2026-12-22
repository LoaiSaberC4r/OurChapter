using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TenantPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Kind",
                schema: "media",
                table: "Assets",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)");

            migrationBuilder.AddColumn<string>(
                name: "PhotoKind",
                schema: "memories",
                table: "Photos",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                computedColumnSql: "CONVERT(nvarchar(20),N'photo')",
                stored: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoKind",
                schema: "memories",
                table: "Memories",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true,
                computedColumnSql: "CONVERT(nvarchar(20),N'photo')",
                stored: true);

            migrationBuilder.CreateIndex(
                name: "IX_Assets_SpaceId_Id_Kind",
                schema: "media",
                table: "Assets",
                columns: new[] { "SpaceId", "Id", "Kind" },
                unique: true);
            // Assets may be personal and have a null SpaceId. EF alternate keys cannot
            // express this principal, so SQL Server owns these two composite FKs.
            migrationBuilder.Sql("""
                ALTER TABLE memories.Memories ADD CONSTRAINT FK_Memory_Primary_TenantPhoto
                  FOREIGN KEY (SpaceId,[Primary],PhotoKind) REFERENCES media.Assets(SpaceId,Id,Kind);
                ALTER TABLE memories.Photos ADD CONSTRAINT FK_Association_TenantPhoto
                  FOREIGN KEY (SpaceId,AssetId,PhotoKind) REFERENCES media.Assets(SpaceId,Id,Kind);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER TABLE memories.Photos DROP CONSTRAINT FK_Association_TenantPhoto;
                ALTER TABLE memories.Memories DROP CONSTRAINT FK_Memory_Primary_TenantPhoto;
                """);
            migrationBuilder.DropIndex(
                name: "IX_Assets_SpaceId_Id_Kind",
                schema: "media",
                table: "Assets");

            migrationBuilder.DropColumn(
                name: "PhotoKind",
                schema: "memories",
                table: "Photos");

            migrationBuilder.DropColumn(
                name: "PhotoKind",
                schema: "memories",
                table: "Memories");

            migrationBuilder.AlterColumn<string>(
                name: "Kind",
                schema: "media",
                table: "Assets",
                type: "nvarchar(max)",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(20)",
                oldMaxLength: 20);
        }
    }
}
