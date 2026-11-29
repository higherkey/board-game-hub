using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddPictureBingo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Games",
                columns: new[] { "Id", "AveragePlayTime", "CodeKey", "Complexity", "DefaultRoundLengthSeconds", "Description", "Icon", "MaxPlayers", "MinPlayers", "Name", "SettingsMetadataJson", "Status", "Tags", "TimerType" },
                values: new object[] { "PictureBingo", 15, null, 1, 0, "Mark the animals and foods the TV calls. Spot them early for stars!", "🐮", 16, 1, "Picture Bingo", null, 1, "Family,Party,Pictures", 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "PictureBingo");
        }
    }
}
