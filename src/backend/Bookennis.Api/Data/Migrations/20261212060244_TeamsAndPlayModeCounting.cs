using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class TeamsAndPlayModeCounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "TeamMembers_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "TeamPracticeWindows_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "Teams_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.AddColumn<bool>(
                name: "CountsForRanking",
                table: "PlayModes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "CountsInStatistics",
                table: "PlayModes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "TeamId",
                table: "Bookings",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Teams",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    SeasonId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Sport = table.Column<int>(type: "integer", nullable: false),
                    IsYouth = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CaptainMemberId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Teams", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Teams_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Teams_Members_CaptainMemberId",
                        column: x => x.CaptainMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Teams_Seasons_SeasonId",
                        column: x => x.SeasonId,
                        principalTable: "Seasons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeamMembers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    TeamId = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamMembers_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_TeamMembers_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TeamPracticeWindows",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    TeamId = table.Column<int>(type: "integer", nullable: false),
                    From = table.Column<DateOnly>(type: "date", nullable: false),
                    To = table.Column<DateOnly>(type: "date", nullable: false),
                    MinutesPerWeek = table.Column<int>(type: "integer", nullable: false),
                    PlayModeId = table.Column<int>(type: "integer", nullable: false),
                    ExcludePrimeTime = table.Column<bool>(type: "boolean", nullable: false),
                    CourtIds = table.Column<int[]>(type: "integer[]", nullable: false, defaultValueSql: "'{}'::integer[]"),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeamPracticeWindows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeamPracticeWindows_PlayModes_PlayModeId",
                        column: x => x.PlayModeId,
                        principalTable: "PlayModes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TeamPracticeWindows_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_TeamId",
                table: "Bookings",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamMembers_MemberId",
                table: "TeamMembers",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "UX_TeamMembers_TeamId_MemberId",
                table: "TeamMembers",
                columns: new[] { "TeamId", "MemberId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TeamPracticeWindows_PlayModeId",
                table: "TeamPracticeWindows",
                column: "PlayModeId");

            migrationBuilder.CreateIndex(
                name: "IX_TeamPracticeWindows_TeamId",
                table: "TeamPracticeWindows",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_CaptainMemberId",
                table: "Teams",
                column: "CaptainMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_ClubId_SeasonId_SortOrder",
                table: "Teams",
                columns: new[] { "ClubId", "SeasonId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Teams_SeasonId",
                table: "Teams",
                column: "SeasonId");

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Teams_TeamId",
                table: "Bookings",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // The single flag "counts as match" was split: a play mode counted everywhere exactly when it counted toward the booking limits
            migrationBuilder.Sql("""UPDATE "PlayModes" SET "CountsInStatistics" = "IsChargingBookingSubscription", "CountsForRanking" = "IsChargingBookingSubscription";""");

            // Clubs with their own permission matrix get the new permissions for the roles that have them by default
            migrationBuilder.Sql("""
                INSERT INTO "RolePermissions" ("Id", "Role", "Permission", "ClubId")
                SELECT nextval('"RolePermissions_Id_Sequence"'), 3, 'TeamsManage', c."Id" FROM "Clubs" c WHERE c."HasCustomPermissions";
                INSERT INTO "RolePermissions" ("Id", "Role", "Permission", "ClubId")
                SELECT nextval('"RolePermissions_Id_Sequence"'), 4, 'YouthTeamsManage', c."Id" FROM "Clubs" c WHERE c."HasCustomPermissions";
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "RolePermissions" WHERE "Permission" IN ('TeamsManage', 'YouthTeamsManage');""");
            migrationBuilder.Sql("""DELETE FROM "PermissionGrants" WHERE "Permission" IN ('TeamsManage', 'YouthTeamsManage');""");

            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Teams_TeamId",
                table: "Bookings");

            migrationBuilder.DropTable(
                name: "TeamMembers");

            migrationBuilder.DropTable(
                name: "TeamPracticeWindows");

            migrationBuilder.DropTable(
                name: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_TeamId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "CountsForRanking",
                table: "PlayModes");

            migrationBuilder.DropColumn(
                name: "CountsInStatistics",
                table: "PlayModes");

            migrationBuilder.DropColumn(
                name: "TeamId",
                table: "Bookings");

            migrationBuilder.DropSequence(
                name: "TeamMembers_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "TeamPracticeWindows_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "Teams_Id_Sequence");
        }
    }
}
