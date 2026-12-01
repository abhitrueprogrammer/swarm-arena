using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Arena.Server.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_AspNetUsers_PlayerId",
                table: "AspNetUsers",
                column: "PlayerId");

            migrationBuilder.CreateTable(
                name: "matches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ServerRunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ArenaMatchId = table.Column<int>(type: "INTEGER", nullable: false),
                    Seed = table.Column<int>(type: "INTEGER", nullable: false),
                    WinnerPlayerId = table.Column<int>(type: "INTEGER", nullable: true),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    EndTick = table.Column<int>(type: "INTEGER", nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_matches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_matches_AspNetUsers_WinnerPlayerId",
                        column: x => x.WinnerPlayerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "PlayerId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "kill_events",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MatchId = table.Column<int>(type: "INTEGER", nullable: false),
                    Tick = table.Column<int>(type: "INTEGER", nullable: false),
                    KillerPlayerId = table.Column<int>(type: "INTEGER", nullable: false),
                    VictimPlayerId = table.Column<int>(type: "INTEGER", nullable: false),
                    KillerEntityId = table.Column<int>(type: "INTEGER", nullable: false),
                    VictimEntityId = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_kill_events", x => x.Id);
                    table.ForeignKey(
                        name: "FK_kill_events_AspNetUsers_KillerPlayerId",
                        column: x => x.KillerPlayerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "PlayerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_kill_events_AspNetUsers_VictimPlayerId",
                        column: x => x.VictimPlayerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "PlayerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_kill_events_matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "match_participants",
                columns: table => new
                {
                    MatchId = table.Column<int>(type: "INTEGER", nullable: false),
                    PlayerId = table.Column<int>(type: "INTEGER", nullable: false),
                    Kills = table.Column<int>(type: "INTEGER", nullable: false),
                    Deaths = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_match_participants", x => new { x.MatchId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_match_participants_AspNetUsers_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "PlayerId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_match_participants_matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_kill_events_KillerPlayerId",
                table: "kill_events",
                column: "KillerPlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_kill_events_MatchId_Tick",
                table: "kill_events",
                columns: new[] { "MatchId", "Tick" });

            migrationBuilder.CreateIndex(
                name: "IX_kill_events_VictimPlayerId",
                table: "kill_events",
                column: "VictimPlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_match_participants_PlayerId",
                table: "match_participants",
                column: "PlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_matches_ServerRunId_ArenaMatchId",
                table: "matches",
                columns: new[] { "ServerRunId", "ArenaMatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_matches_Status_StartedAt",
                table: "matches",
                columns: new[] { "Status", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_matches_WinnerPlayerId",
                table: "matches",
                column: "WinnerPlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "kill_events");

            migrationBuilder.DropTable(
                name: "match_participants");

            migrationBuilder.DropTable(
                name: "matches");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_AspNetUsers_PlayerId",
                table: "AspNetUsers");
        }
    }
}
