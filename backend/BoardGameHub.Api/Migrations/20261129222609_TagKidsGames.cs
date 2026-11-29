using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class TagKidsGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "AnimalSounds",
                column: "Tags",
                value: "Party,Family,Audio,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "CauldronChaos",
                column: "Tags",
                value: "Cooperative,Party,Real-Time,Family,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Farkle",
                column: "Tags",
                value: "Dice,Party,Luck,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "FourInARow",
                column: "Tags",
                value: "Strategy,Classic,Family,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "HotPotato",
                column: "Tags",
                value: "Party,Family,Real-Time,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Pictophone",
                column: "Tags",
                value: "Drawing,Party,Humor,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "PictureBingo",
                column: "Tags",
                value: "Family,Party,Pictures,Kids");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Warships",
                column: "Tags",
                value: "Strategy,Combat,Kids");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "AnimalSounds",
                column: "Tags",
                value: "Party,Family,Audio");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "CauldronChaos",
                column: "Tags",
                value: "Cooperative,Party,Real-Time,Family");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Farkle",
                column: "Tags",
                value: "Dice,Party,Luck");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "FourInARow",
                column: "Tags",
                value: "Strategy,Classic,Family");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "HotPotato",
                column: "Tags",
                value: "Party,Family,Real-Time");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Pictophone",
                column: "Tags",
                value: "Drawing,Party,Humor");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "PictureBingo",
                column: "Tags",
                value: "Family,Party,Pictures");

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "Warships",
                column: "Tags",
                value: "Strategy,Combat");
        }
    }
}
