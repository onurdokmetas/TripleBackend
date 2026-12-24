using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TripleBackend.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountDeletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MatchSeries_Users_PlayerAId",
                table: "MatchSeries");

            migrationBuilder.DropForeignKey(
                name: "FK_MatchSeries_Users_PlayerBId",
                table: "MatchSeries");

            migrationBuilder.AlterColumn<Guid>(
                name: "PlayerBId",
                table: "MatchSeries",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AlterColumn<Guid>(
                name: "PlayerAId",
                table: "MatchSeries",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddForeignKey(
                name: "FK_MatchSeries_Users_PlayerAId",
                table: "MatchSeries",
                column: "PlayerAId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_MatchSeries_Users_PlayerBId",
                table: "MatchSeries",
                column: "PlayerBId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MatchSeries_Users_PlayerAId",
                table: "MatchSeries");

            migrationBuilder.DropForeignKey(
                name: "FK_MatchSeries_Users_PlayerBId",
                table: "MatchSeries");

            migrationBuilder.AlterColumn<Guid>(
                name: "PlayerBId",
                table: "MatchSeries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "PlayerAId",
                table: "MatchSeries",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_MatchSeries_Users_PlayerAId",
                table: "MatchSeries",
                column: "PlayerAId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MatchSeries_Users_PlayerBId",
                table: "MatchSeries",
                column: "PlayerBId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
