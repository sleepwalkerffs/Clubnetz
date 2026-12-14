using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MemberImport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "ClubJoinInvitations_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.AddColumn<bool>(
                name: "Imported",
                table: "Members",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InvitationCount",
                table: "Members",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "InvitedAt",
                table: "Members",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ClubJoinInvitations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    InvitedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    InvitationCount = table.Column<int>(type: "integer", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubJoinInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubJoinInvitations_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClubJoinInvitations_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClubJoinInvitations_UserId",
                table: "ClubJoinInvitations",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "UX_ClubJoinInvitations_ClubId_UserId",
                table: "ClubJoinInvitations",
                columns: new[] { "ClubId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClubJoinInvitations");

            migrationBuilder.DropColumn(
                name: "Imported",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "InvitationCount",
                table: "Members");

            migrationBuilder.DropColumn(
                name: "InvitedAt",
                table: "Members");

            migrationBuilder.DropSequence(
                name: "ClubJoinInvitations_Id_Sequence");
        }
    }
}
