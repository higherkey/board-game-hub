using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class TagKidsGames : Migration
    {
        // Each game's tags before this migration; Up appends ",Kids".
        private static readonly (string Id, string Tags)[] KidsGames =
        [
            ("AnimalSounds", "Party,Family,Audio"),
            ("CauldronChaos", "Cooperative,Party,Real-Time,Family"),
            ("Farkle", "Dice,Party,Luck"),
            ("FourInARow", "Strategy,Classic,Family"),
            ("HotPotato", "Party,Family,Real-Time"),
            ("Pictophone", "Drawing,Party,Humor"),
            ("PictureBingo", "Family,Party,Pictures"),
            ("Warships", "Strategy,Combat")
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (id, tags) in KidsGames)
                migrationBuilder.UpdateData(table: "Games", keyColumn: "Id", keyValue: id, column: "Tags", value: tags + ",Kids");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (id, tags) in KidsGames)
                migrationBuilder.UpdateData(table: "Games", keyColumn: "Id", keyValue: id, column: "Tags", value: tags);
        }
    }
}
