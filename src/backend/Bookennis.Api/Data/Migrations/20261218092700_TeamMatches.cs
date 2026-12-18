using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TeamMatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "TeamMatchAvailabilities_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "TeamMatches_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "TeamMatchLineupEntries_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.AddColumn<int>(
                name: "TeamMatchId",
                table: "Bookings",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TeamMatches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    TeamId = table.Column<int>(type: "integer", nullable: false),
                    Opponent = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    IsHome = table.Column<bool>(type: "boolean", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CourtIds = table.Column<int[]>(type: "integer[]", nullable: false, defaultValueSql: "'{}'::integer[]"),
                    PlayModeId = table.Column<int>(type: "integer", nullable: true),
                    LineupSize = table.Column<int>(type: "integer", nullable: false),
                    Round = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Location = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    Comment = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    LineupPublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AvailabilityReminderSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMatches_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamMatches_PlayModes_PlayModeId",
                        column: x => x.PlayModeId,
                        principalTable: "PlayModes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_TeamMatches_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeamMatchAvailabilities",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    TeamMatchId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    Answer = table.Column<int>(type: "integer", nullable: false),
                    AnsweredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMatchAvailabilities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMatchAvailabilities_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamMatchAvailabilities_TeamMatches_TeamMatchId",
                        column: x => x.TeamMatchId,
                        principalTable: "TeamMatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeamMatchLineupEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    TeamMatchId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    IsSubstitute = table.Column<bool>(type: "boolean", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMatchLineupEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMatchLineupEntries_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamMatchLineupEntries_TeamMatches_TeamMatchId",
                        column: x => x.TeamMatchId,
                        principalTable: "TeamMatches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_TeamMatchId",
                table: "Bookings",
                column: "TeamMatchId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMatchAvailabilities_MemberId",
                table: "TeamMatchAvailabilities",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "UX_TeamMatchAvailabilities_TeamMatchId_MemberId",
                table: "TeamMatchAvailabilities",
                columns: new[] { "TeamMatchId", "MemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeamMatches_ClubId_StartsAt",
                table: "TeamMatches",
                columns: new[] { "ClubId", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMatches_PlayModeId",
                table: "TeamMatches",
                column: "PlayModeId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMatches_TeamId_StartsAt",
                table: "TeamMatches",
                columns: new[] { "TeamId", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMatchLineupEntries_MemberId",
                table: "TeamMatchLineupEntries",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "UX_TeamMatchLineupEntries_TeamMatchId_MemberId",
                table: "TeamMatchLineupEntries",
                columns: new[] { "TeamMatchId", "MemberId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_TeamMatches_TeamMatchId",
                table: "Bookings",
                column: "TeamMatchId",
                principalTable: "TeamMatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_TeamMatches_TeamMatchId",
                table: "Bookings");

            migrationBuilder.DropTable(
                name: "TeamMatchAvailabilities");

            migrationBuilder.DropTable(
                name: "TeamMatchLineupEntries");

            migrationBuilder.DropTable(
                name: "TeamMatches");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_TeamMatchId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "TeamMatchId",
                table: "Bookings");

            migrationBuilder.DropSequence(
                name: "TeamMatchAvailabilities_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "TeamMatches_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "TeamMatchLineupEntries_Id_Sequence");
        }
    }
}
