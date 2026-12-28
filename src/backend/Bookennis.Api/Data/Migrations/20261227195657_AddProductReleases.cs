using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProductReleases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "ProductReleaseEntries_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ProductReleases_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WhatsNewSeenAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProductReleases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ReleasedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedByUserId = table.Column<int>(type: "integer", nullable: true),
                    EmailSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EmailRecipientCount = table.Column<int>(type: "integer", nullable: true),
                    PushSentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductReleases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProductReleaseEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    ReleaseId = table.Column<int>(type: "integer", nullable: false),
                    Key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Audience = table.Column<int>(type: "integer", nullable: false),
                    Permissions = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Module = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Link = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    IsHighlight = table.Column<bool>(type: "boolean", nullable: false),
                    IsIncluded = table.Column<bool>(type: "boolean", nullable: false),
                    IsEdited = table.Column<bool>(type: "boolean", nullable: false),
                    TitleEn = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                    TextEn = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    TitleDe = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                    TextDe = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductReleaseEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductReleaseEntries_ProductReleases_ReleaseId",
                        column: x => x.ReleaseId,
                        principalTable: "ProductReleases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProductReleaseEntries_ReleaseId",
                table: "ProductReleaseEntries",
                column: "ReleaseId");

            migrationBuilder.CreateIndex(
                name: "UX_ProductReleaseEntries_Key",
                table: "ProductReleaseEntries",
                column: "Key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ProductReleases_Version",
                table: "ProductReleases",
                column: "Version",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductReleaseEntries");

            migrationBuilder.DropTable(
                name: "ProductReleases");

            migrationBuilder.DropColumn(
                name: "WhatsNewSeenAt",
                table: "AspNetUsers");

            migrationBuilder.DropSequence(
                name: "ProductReleaseEntries_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ProductReleases_Id_Sequence");
        }
    }
}
