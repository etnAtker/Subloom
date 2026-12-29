using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Subloom.Server.Migrations
{
    /// <inheritdoc />
    public partial class SnapshotDigest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT OR IGNORE INTO Resources (Id,OwnerId,Source,Enabled,Change,Format,Zone,RetryOnConnect)
                SELECT Id,OwnerId,1,1,0,'auto','UTC',0 FROM Sources UNION ALL
                SELECT Id,OwnerId,0,1,0,'auto','UTC',0 FROM Rulesets;
                WITH docs AS (
                  SELECT Id AS P, Draft AS D, 0 AS Published FROM Profiles
                  UNION ALL
                  SELECT p.Id, r.Document, 1 FROM Profiles p JOIN Revisions r ON p.PublishedRevisionId=r.Id
                )
                INSERT OR IGNORE INTO Dependencies (ProfileId,ResourceId,Published)
                SELECT P,upper(j.value),Published FROM docs, json_each(D,'$.SourceIds') j
                UNION ALL
                SELECT P,upper(json_extract(j.value,'$.RulesetId')),Published
                FROM docs, json_each(D,'$.RuleBindings') j;
                """);

            migrationBuilder.AddColumn<string>(
                name: "Digest",
                table: "Snapshots",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Snapshots_ResourceId_Digest",
                table: "Snapshots",
                columns: new[] { "ResourceId", "Digest" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Snapshots_ResourceId_Digest",
                table: "Snapshots");

            migrationBuilder.DropColumn(
                name: "Digest",
                table: "Snapshots");
        }
    }
}
