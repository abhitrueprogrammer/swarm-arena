using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Arena.Server.Migrations
{
    /// <inheritdoc />
    public partial class RemoveWinnerPlayerId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_matches_AspNetUsers_WinnerPlayerId",
                table: "matches");

            migrationBuilder.DropIndex(
                name: "IX_matches_WinnerPlayerId",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "WinnerPlayerId",
                table: "matches");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "WinnerPlayerId",
                table: "matches",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_matches_WinnerPlayerId",
                table: "matches",
                column: "WinnerPlayerId");

            migrationBuilder.AddForeignKey(
                name: "FK_matches_AspNetUsers_WinnerPlayerId",
                table: "matches",
                column: "WinnerPlayerId",
                principalTable: "AspNetUsers",
                principalColumn: "PlayerId",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
