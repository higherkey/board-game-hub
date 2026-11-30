using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class PromoteDeepfakeToTesting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Deepfake",
                columns: new[] { "Description", "MinPlayers", "Status", "Tags", "TimerType" },
                values: new object[] { "Draw one line at a time while the AI, who doesn't know the word, tries to blend in.", 3, 1, "Social Deduction,Drawing,Party", 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Deepfake",
                columns: new[] { "Description", "MinPlayers", "Status", "Tags", "TimerType" },
                values: new object[] { "A generative AI tries to blend in with human artists.", 4, 2, "Social Deduction,Drawing,AI", 1 });
        }
    }
}
