using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OurChapter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkerAndLibrary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "journey");

            migrationBuilder.AddColumn<bool>(
                name: "CancelRequested",
                schema: "system",
                table: "Jobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Cancelled",
                schema: "system",
                table: "Jobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Completed",
                schema: "system",
                table: "Jobs",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Created",
                schema: "system",
                table: "Jobs",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Failure",
                schema: "system",
                table: "Jobs",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxAttempts",
                schema: "system",
                table: "Jobs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "OperationId",
                schema: "system",
                table: "Jobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Progress",
                schema: "system",
                table: "Jobs",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SessionId",
                schema: "system",
                table: "Jobs",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Started",
                schema: "system",
                table: "Jobs",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Correlation",
                schema: "governance",
                table: "Audit",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Fields",
                schema: "governance",
                table: "Audit",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResourceType",
                schema: "governance",
                table: "Audit",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ResourceVersion",
                schema: "governance",
                table: "Audit",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SpaceId",
                schema: "governance",
                table: "Audit",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Artifacts",
                schema: "media",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    JobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Lease = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Target = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Temporary = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Variant = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Bytes = table.Column<long>(type: "bigint", nullable: false),
                    Digest = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Verified = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Fault = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Published = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Artifacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Artifacts_Jobs_JobId",
                        column: x => x.JobId,
                        principalSchema: "system",
                        principalTable: "Jobs",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Operations",
                schema: "system",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Key = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Parameters = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Expires = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Output = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Result = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultVersion = table.Column<int>(type: "int", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Operations", x => x.Id);
                    table.UniqueConstraint("AK_Operations_SpaceId_Id", x => new { x.SpaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_Operations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Operations_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ReminderCheckpoints",
                schema: "journey",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReminderCheckpoints", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_ReminderCheckpoints_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "SavedSearches",
                schema: "memories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Filter = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Updated = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedSearches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedSearches_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SavedSearches_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Tags",
                schema: "memories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Normalized = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false, collation: "Latin1_General_100_BIN2"),
                    Author = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tags", x => x.Id);
                    table.UniqueConstraint("AK_Tags_SpaceId_Id", x => new { x.SpaceId, x.Id });
                    table.ForeignKey(
                        name: "FK_Tags_Spaces_SpaceId",
                        column: x => x.SpaceId,
                        principalSchema: "couple",
                        principalTable: "Spaces",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OperationItems",
                schema: "system",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Source = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Expected = table.Column<int>(type: "int", nullable: false),
                    Input = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Result = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ResultVersion = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OperationItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OperationItems_Operations_SpaceId_OperationId",
                        columns: x => new { x.SpaceId, x.OperationId },
                        principalSchema: "system",
                        principalTable: "Operations",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateTable(
                name: "MemoryTags",
                schema: "memories",
                columns: table => new
                {
                    MemoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TagId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SpaceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MemoryTags", x => new { x.MemoryId, x.TagId });
                    table.ForeignKey(
                        name: "FK_MemoryTags_Memories_SpaceId_MemoryId",
                        columns: x => new { x.SpaceId, x.MemoryId },
                        principalSchema: "memories",
                        principalTable: "Memories",
                        principalColumns: new[] { "SpaceId", "Id" });
                    table.ForeignKey(
                        name: "FK_MemoryTags_Tags_SpaceId_TagId",
                        columns: x => new { x.SpaceId, x.TagId },
                        principalSchema: "memories",
                        principalTable: "Tags",
                        principalColumns: new[] { "SpaceId", "Id" });
                });

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_Kind_Lease_Due",
                schema: "system",
                table: "Jobs",
                columns: new[] { "Kind", "Lease", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Audit_SpaceId_At_Id",
                schema: "governance",
                table: "Audit",
                columns: new[] { "SpaceId", "At", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Audit_SpaceId_ResourceType_Target_At",
                schema: "governance",
                table: "Audit",
                columns: new[] { "SpaceId", "ResourceType", "Target", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_Artifacts_JobId_Lease_Temporary",
                schema: "media",
                table: "Artifacts",
                columns: new[] { "JobId", "Lease", "Temporary" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Artifacts_Published_Verified",
                schema: "media",
                table: "Artifacts",
                columns: new[] { "Published", "Verified" });

            migrationBuilder.CreateIndex(
                name: "IX_Artifacts_Target_Variant",
                schema: "media",
                table: "Artifacts",
                columns: new[] { "Target", "Variant" },
                unique: true,
                filter: "[Published] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_MemoryTags_SpaceId_MemoryId",
                schema: "memories",
                table: "MemoryTags",
                columns: new[] { "SpaceId", "MemoryId" });

            migrationBuilder.CreateIndex(
                name: "IX_MemoryTags_SpaceId_TagId",
                schema: "memories",
                table: "MemoryTags",
                columns: new[] { "SpaceId", "TagId" });

            migrationBuilder.CreateIndex(
                name: "IX_OperationItems_OperationId_Outcome_Id",
                schema: "system",
                table: "OperationItems",
                columns: new[] { "OperationId", "Outcome", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_OperationItems_OperationId_Source",
                schema: "system",
                table: "OperationItems",
                columns: new[] { "OperationId", "Source" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OperationItems_SpaceId_OperationId",
                schema: "system",
                table: "OperationItems",
                columns: new[] { "SpaceId", "OperationId" });

            migrationBuilder.CreateIndex(
                name: "IX_Operations_SpaceId_UserId_Key",
                schema: "system",
                table: "Operations",
                columns: new[] { "SpaceId", "UserId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Operations_UserId",
                schema: "system",
                table: "Operations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedSearches_SpaceId_UserId_Updated",
                schema: "memories",
                table: "SavedSearches",
                columns: new[] { "SpaceId", "UserId", "Updated" });

            migrationBuilder.CreateIndex(
                name: "IX_SavedSearches_UserId",
                schema: "memories",
                table: "SavedSearches",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Tags_SpaceId_Normalized",
                schema: "memories",
                table: "Tags",
                columns: new[] { "SpaceId", "Normalized" },
                unique: true);
            migrationBuilder.Sql("""
                EXEC(N'CREATE FUNCTION dbo.SearchKey(@text nvarchar(max)) RETURNS nvarchar(max) WITH SCHEMABINDING AS
                BEGIN
                    DECLARE @value nvarchar(max) = UPPER(TRANSLATE(@text COLLATE Latin1_General_100_BIN2,
                      N''أإآٱ''+NCHAR(9)+NCHAR(13)+NCHAR(10)+NCHAR(160),N''اااا    ''));
                    IF @value COLLATE Latin1_General_100_BIN2 LIKE N''%[ـً-ٰٟ]%''
                    BEGIN
                    DECLARE @i int=1611;
                    WHILE @i<=1631 BEGIN SET @value=REPLACE(@value,NCHAR(@i),N''''); SET @i+=1; END
                    SET @value=REPLACE(REPLACE(@value,NCHAR(1648),N''''),NCHAR(1600),N'''');
                    END
                    WHILE CHARINDEX(N''  '',@value)>0 SET @value=REPLACE(@value,N''  '',N'' '');
                    RETURN TRIM(@value);
                END');
                """);
            // Idempotent scripts group conditional DDL and the backfill in one batch.
            // Compile this fixed SQL only after the new columns and function exist.
            const string backfill = """
                UPDATE [system].Jobs SET MaxAttempts=5, Progress=CASE WHEN Done=1 THEN 100 ELSE 0 END;
                UPDATE a SET SpaceId=s.Id, ResourceType=SUBSTRING(a.Action,41,CHARINDEX('.',a.Action+'.',41)-41)
                FROM governance.Audit a JOIN couple.Spaces s
                  ON LEFT(a.Action,40)=N'shared.'+REPLACE(CONVERT(nvarchar(36),s.Id),'-','')+'.'
                WHERE a.Action LIKE N'shared.%' AND CHARINDEX('.',a.Action+'.',41) BETWEEN 42 AND 73;
                SELECT m.SpaceId,m.Id AS MemoryId,j.value AS DisplayName,
                       dbo.SearchKey(j.value) COLLATE Latin1_General_100_BIN2 AS Normalized
                INTO #legacyTags FROM memories.Memories m CROSS APPLY OPENJSON(m.Tags) j;
                INSERT memories.Tags (Id,SpaceId,Name,Normalized,Version)
                SELECT NEWID(),SpaceId,MIN(DisplayName),Normalized,1
                FROM #legacyTags GROUP BY SpaceId,Normalized;
                INSERT memories.MemoryTags (SpaceId,MemoryId,TagId)
                SELECT DISTINCT l.SpaceId,l.MemoryId,t.Id FROM #legacyTags l
                    JOIN memories.Tags t ON t.SpaceId=l.SpaceId AND t.Normalized=l.Normalized;
                DROP TABLE #legacyTags;
                """;
            migrationBuilder.Sql("EXEC sys.sp_executesql N'" + backfill.Replace("'", "''") + "';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION dbo.SearchKey");
            migrationBuilder.DropTable(
                name: "Artifacts",
                schema: "media");

            migrationBuilder.DropTable(
                name: "MemoryTags",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "OperationItems",
                schema: "system");

            migrationBuilder.DropTable(
                name: "ReminderCheckpoints",
                schema: "journey");

            migrationBuilder.DropTable(
                name: "SavedSearches",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Tags",
                schema: "memories");

            migrationBuilder.DropTable(
                name: "Operations",
                schema: "system");

            migrationBuilder.DropIndex(
                name: "IX_Jobs_Kind_Lease_Due",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropIndex(
                name: "IX_Audit_SpaceId_At_Id",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropIndex(
                name: "IX_Audit_SpaceId_ResourceType_Target_At",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "CancelRequested",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Cancelled",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Completed",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Created",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Failure",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "MaxAttempts",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "OperationId",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Progress",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "SessionId",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Started",
                schema: "system",
                table: "Jobs");

            migrationBuilder.DropColumn(
                name: "Correlation",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "Fields",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "ResourceType",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "ResourceVersion",
                schema: "governance",
                table: "Audit");

            migrationBuilder.DropColumn(
                name: "SpaceId",
                schema: "governance",
                table: "Audit");
        }
    }
}
