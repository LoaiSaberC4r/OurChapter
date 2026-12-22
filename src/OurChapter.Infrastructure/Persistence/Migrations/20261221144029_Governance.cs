using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Governance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Deletions",
                schema: "governance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Requester = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Due = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    State = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Closed = table.Column<bool>(type: "bit", nullable: false),
                    ProposedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Deletions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrivacyCases",
                schema: "governance",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrivacyCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Approvals",
                schema: "governance",
                columns: table => new
                {
                    RequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Approvals", x => new { x.RequestId, x.UserId });
                    table.ForeignKey(
                        name: "FK_Approvals_Deletions_RequestId",
                        column: x => x.RequestId,
                        principalSchema: "governance",
                        principalTable: "Deletions",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Deletions_SpaceId_Target",
                schema: "governance",
                table: "Deletions",
                columns: new[] { "SpaceId", "Target" },
                unique: true,
                filter: "[Closed] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_PrivacyCases_UserId_At",
                schema: "governance",
                table: "PrivacyCases",
                columns: new[] { "UserId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Approvals",
                schema: "governance");

            migrationBuilder.DropTable(
                name: "PrivacyCases",
                schema: "governance");

            migrationBuilder.DropTable(
                name: "Deletions",
                schema: "governance");
        }
    }
}
