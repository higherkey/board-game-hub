using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class PromoteNomDeCodeToTesting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "NomDeCode",
                columns: new[] { "AveragePlayTime", "Description", "MaxPlayers", "Status", "TimerType" },
                values: new object[] { 20, "Spymasters give one-word clues so their team finds its secret agents first. Steer clear of the assassin!", 12, 1, 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "NomDeCode",
                columns: new[] { "AveragePlayTime", "Description", "MaxPlayers", "Status", "TimerType" },
                values: new object[] { 25, "Give one-word clues to help your team guess their agents.", 8, 2, 1 });
        }
    }
}
