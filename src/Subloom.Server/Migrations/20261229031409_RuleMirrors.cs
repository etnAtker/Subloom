using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Subloom.Server.Migrations
{
    /// <inheritdoc />
    public partial class RuleMirrors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MirrorName",
                table: "Tasks",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Mirrors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Original = table.Column<string>(type: "TEXT", nullable: false),
                    Replacement = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Mirrors", x => x.Id);
                });

            // 内联可空外键，避免 EF 为 AddForeignKey 重建表并在事务外切换外键检查。
            migrationBuilder.Sql("""
                ALTER TABLE "Resources" ADD COLUMN "MirrorId" TEXT NULL
                    CONSTRAINT "FK_Resources_Mirrors_MirrorId" REFERENCES "Mirrors" ("Id");
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Resources_MirrorId",
                table: "Resources",
                column: "MirrorId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 旧版已升级的库使用表级外键，直接 DROP COLUMN 会留下无效约束。
            // 此版本没有其他表引用 Resources，可在同一事务中恢复原表结构。
            migrationBuilder.Sql("""
                CREATE TABLE "Resources_before_mirrors" (
                    "Id" TEXT NOT NULL CONSTRAINT "PK_Resources" PRIMARY KEY,
                    "OwnerId" TEXT NOT NULL, "Source" INTEGER NOT NULL, "Enabled" INTEGER NOT NULL,
                    "Change" INTEGER NOT NULL, "Url" TEXT, "Headers" TEXT, "UserAgent" TEXT,
                    "AgentId" TEXT, "Format" TEXT NOT NULL, "Detected" TEXT, "Cron" TEXT,
                    "Zone" TEXT NOT NULL, "NextFetchAt" TEXT, "LastCheckAt" TEXT,
                    "LastSuccessAt" TEXT, "LastChangedAt" TEXT, "ETag" TEXT, "Error" TEXT,
                    "RetryOnConnect" INTEGER NOT NULL
                );
                INSERT INTO "Resources_before_mirrors"
                SELECT Id, OwnerId, Source, Enabled, Change, Url, Headers, UserAgent, AgentId,
                       Format, Detected, Cron, Zone, NextFetchAt, LastCheckAt, LastSuccessAt,
                       LastChangedAt, ETag, Error, RetryOnConnect
                FROM "Resources";
                DROP TABLE "Resources";
                ALTER TABLE "Resources_before_mirrors" RENAME TO "Resources";
                CREATE INDEX "IX_Resources_NextFetchAt" ON "Resources" ("NextFetchAt");
                ALTER TABLE "Tasks" DROP COLUMN "MirrorName";
                """);

            migrationBuilder.DropTable(
                name: "Mirrors");
        }
    }
}
