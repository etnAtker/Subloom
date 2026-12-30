using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Subloom.Server.Migrations
{
    /// <inheritdoc />
    public partial class SharingOrigins : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "Links",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Automatic",
                table: "Grants",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 旧版无法识别接收者链接，回滚时不能将它们转给配置所有者。
            migrationBuilder.Sql("DELETE FROM Links WHERE UserId IS NOT NULL");
            migrationBuilder.Sql("ALTER TABLE Links DROP COLUMN UserId");
            migrationBuilder.Sql("ALTER TABLE Grants DROP COLUMN Automatic");
        }
    }
}
