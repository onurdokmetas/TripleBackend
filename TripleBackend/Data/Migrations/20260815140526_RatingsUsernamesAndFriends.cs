using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripleBackend.Data.Migrations
{
    /// <inheritdoc />
    public partial class RatingsUsernamesAndFriends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GamesWon",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RatedAt",
                table: "Users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Rating",
                table: "Users",
                type: "double precision",
                nullable: false,
                defaultValue: 1500.0);

            migrationBuilder.AddColumn<double>(
                name: "RatingDeviation",
                table: "Users",
                type: "double precision",
                nullable: false,
                defaultValue: 350.0);

            migrationBuilder.AddColumn<double>(
                name: "RatingVolatility",
                table: "Users",
                type: "double precision",
                nullable: false,
                defaultValue: 0.059999999999999998);

            migrationBuilder.AddColumn<int>(
                name: "SeriesDrawn",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SeriesLost",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SeriesPlayed",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SeriesWon",
                table: "Users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "Username",
                table: "Users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UsernameNormalized",
                table: "Users",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Friendships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddresseeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Friendships", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Friendships_Users_AddresseeId",
                        column: x => x.AddresseeId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Friendships_Users_RequesterId",
                        column: x => x.RequesterId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatchSeries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerAId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerBId = table.Column<Guid>(type: "uuid", nullable: false),
                    GamesA = table.Column<int>(type: "integer", nullable: false),
                    GamesB = table.Column<int>(type: "integer", nullable: false),
                    HandsPlayed = table.Column<int>(type: "integer", nullable: false),
                    ResultForA = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    EndReason = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    LeaverId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RatingABefore = table.Column<double>(type: "double precision", nullable: false),
                    RatingAAfter = table.Column<double>(type: "double precision", nullable: false),
                    RatingBBefore = table.Column<double>(type: "double precision", nullable: false),
                    RatingBAfter = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchSeries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchSeries_Users_PlayerAId",
                        column: x => x.PlayerAId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchSeries_Users_PlayerBId",
                        column: x => x.PlayerBId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_Rating_RatingDeviation",
                table: "Users",
                columns: new[] { "Rating", "RatingDeviation" });

            migrationBuilder.CreateIndex(
                name: "IX_Users_UsernameNormalized",
                table: "Users",
                column: "UsernameNormalized",
                unique: true,
                filter: "\"UsernameNormalized\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Friendships_AddresseeId_Status",
                table: "Friendships",
                columns: new[] { "AddresseeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Friendships_RequesterId_AddresseeId",
                table: "Friendships",
                columns: new[] { "RequesterId", "AddresseeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchSeries_PlayerAId_EndedAt",
                table: "MatchSeries",
                columns: new[] { "PlayerAId", "EndedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchSeries_PlayerBId_EndedAt",
                table: "MatchSeries",
                columns: new[] { "PlayerBId", "EndedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Friendships");

            migrationBuilder.DropTable(
                name: "MatchSeries");

            migrationBuilder.DropIndex(
                name: "IX_Users_Rating_RatingDeviation",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_UsernameNormalized",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "GamesWon",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RatedAt",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Rating",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RatingDeviation",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RatingVolatility",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SeriesDrawn",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SeriesLost",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SeriesPlayed",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SeriesWon",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Username",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "UsernameNormalized",
                table: "Users");
        }
    }
}
