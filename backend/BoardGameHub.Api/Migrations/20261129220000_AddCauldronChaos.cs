using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddCauldronChaos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Games",
                columns: new[] { "Id", "AveragePlayTime", "CodeKey", "Complexity", "DefaultRoundLengthSeconds", "Description", "Icon", "MaxPlayers", "MinPlayers", "Name", "SettingsMetadataJson", "Status", "Tags", "TimerType" },
                values: new object[] { "CauldronChaos", 15, null, 1, 0, "Shout potion orders across the room before they fizzle. Readers and little ones play together.", "🧪", 12, 2, "Cauldron Chaos", null, 1, "Cooperative,Party,Real-Time,Family", 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "CauldronChaos");
        }
    }
}
