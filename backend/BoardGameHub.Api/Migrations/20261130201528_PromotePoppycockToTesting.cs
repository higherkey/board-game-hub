using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class PromotePoppycockToTesting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Poppycock",
                columns: new[] { "Description", "MaxPlayers", "Status", "Tags" },
                values: new object[] { "Strange words, odd laws, weird films. Write a fake answer that sounds real, then spot the truth.", 10, 1, "Bluffing,Word,Social,Party" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Poppycock",
                columns: new[] { "Description", "MaxPlayers", "Status", "Tags" },
                values: new object[] { "Bluff your friends with fake definitions.", 8, 2, "Bluffing,Word,Social" });
        }
    }
}
