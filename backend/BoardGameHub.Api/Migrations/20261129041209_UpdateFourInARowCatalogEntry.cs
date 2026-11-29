using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class UpdateFourInARowCatalogEntry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "FourInARow",
                columns: new[] { "Description", "Tags" },
                values: new object[] { "Drop discs in turn and line up four before your rival does.", "Strategy,Classic,Family" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "FourInARow",
                columns: new[] { "Description", "Tags" },
                values: new object[] { "Connect four of your checkers in a row.", "Strategy,Puzzle" });
        }
    }
}
