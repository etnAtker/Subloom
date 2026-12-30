using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Subloom.Server.Migrations
{
    /// <inheritdoc />
    public partial class ClientUpdateInterval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "UpdateIntervalHours",
                table: "Builds",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UpdateIntervalHours",
                table: "Builds");
        }
    }
}
