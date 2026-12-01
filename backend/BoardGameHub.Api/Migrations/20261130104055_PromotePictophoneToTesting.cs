using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class PromotePictophoneToTesting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Pictophone",
                columns: new[] { "Description", "MinPlayers", "Status" },
                values: new object[] { "Telephone with drawings: write it, draw it, guess it, then laugh at how far it drifted.", 3, 1 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Pictophone",
                columns: new[] { "Description", "MinPlayers", "Status" },
                values: new object[] { "Telephone with drawings.", 4, 2 });
        }
    }
}
