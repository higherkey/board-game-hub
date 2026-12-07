using BoardGameHub.Api.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BoardGameHub.Api.Migrations
{
    /// <summary>One &amp; Only: the Draw clues setting and its catalogue text. Data only, no schema change.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261201120000_AddOneAndOnlyDrawClues")]
    public partial class AddOneAndOnlyDrawClues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // This hand-authored data-only migration has no target-model designer, so specify store types.
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumns: new[] { "Id" },
                keyColumnTypes: new[] { "text" },
                keyValues: new object[] { "OneAndOnly" },
                columns: new[] { "Description" },
                columnTypes: new[] { "text" },
                values: new object[] { "Work together to guess the mystery word from unique one-word clues, drawn or written." });

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumns: new[] { "Id" },
                keyColumnTypes: new[] { "text" },
                keyValues: new object[] { "OneAndOnly" },
                columns: new[] { "SettingsMetadataJson" },
                columnTypes: new[] { "text" },
                values: new object[] { "[{\"id\":\"oneAndOnlyDrawClues\",\"label\":\"Draw clues instead of typing\",\"type\":\"checkbox\",\"default\":true}]" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Games",
                keyColumns: new[] { "Id" },
                keyColumnTypes: new[] { "text" },
                keyValues: new object[] { "OneAndOnly" },
                columns: new[] { "Description" },
                columnTypes: new[] { "text" },
                values: new object[] { "Work together to guess the mystery word by writing unique one-word clues." });

            migrationBuilder.UpdateData(
                table: "Games",
                keyColumns: new[] { "Id" },
                keyColumnTypes: new[] { "text" },
                keyValues: new object[] { "OneAndOnly" },
                columns: new[] { "SettingsMetadataJson" },
                columnTypes: new[] { "text" },
                values: new object[] { null });
        }
    }
}
