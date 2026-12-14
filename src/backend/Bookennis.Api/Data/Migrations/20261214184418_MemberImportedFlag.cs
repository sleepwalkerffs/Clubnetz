using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MemberImportedFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Imported",
                table: "Members",
                type: "boolean",
                nullable: true);

            // Members is one table for club and guest members (TPH), so these columns are nullable; club members that existed before
            // MemberImport have NULL in them, which EF can't read into the non-nullable properties.
            migrationBuilder.Sql("""
                UPDATE "Members" SET "Imported" = false WHERE "MemberType" = 0 AND "Imported" IS NULL;
                UPDATE "Members" SET "InvitationCount" = 0 WHERE "MemberType" = 0 AND "InvitationCount" IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Imported",
                table: "Members");
        }
    }
}
