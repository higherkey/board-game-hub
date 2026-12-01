using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class PromoteSushiTrainToTesting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "SushiTrain",
                columns: new[] { "AveragePlayTime", "Description", "Status" },
                values: new object[] { 20, "Pick one dish at a time as the plates roll by, then pass your hand. Best meal after three rounds wins!", 1 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumn: "Id",
                keyValue: "SushiTrain",
                columns: new[] { "AveragePlayTime", "Description", "Status" },
                values: new object[] { 25, "Draft the best meal from the passing conveyor belt!", 2 });
        }
    }
}
