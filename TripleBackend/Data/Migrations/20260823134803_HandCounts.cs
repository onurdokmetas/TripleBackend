using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripleBackend.Data.Migrations
{
    /// <inheritdoc />
    public partial class HandCounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "HandsDrawn",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "HandsLost",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "HandsPlayed",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "HandsWon",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "HandsWonA",
                table: "MatchSeries",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "HandsWonB",
                table: "MatchSeries",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HandsDrawn",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HandsLost",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HandsPlayed",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HandsWon",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "HandsWonA",
                table: "MatchSeries");

            migrationBuilder.DropColumn(
                name: "HandsWonB",
                table: "MatchSeries");
        }
    }
}
