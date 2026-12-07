using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddClubMainSport : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MainSport",
                table: "Clubs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Until now tennis and padel were every sport there is. Lists that spell both out meant "every sport" and keep meaning it,
            // also now that there are more sports: an empty list again, and the added sports of an order spelled out with every sport.
            migrationBuilder.Sql("""
                UPDATE "MemberSeasons" SET "Sports" = '{}' WHERE "Sports" @> '{0,1}';
                UPDATE "MembershipPlans" SET "Sports" = '{}' WHERE "Sports" @> '{0,1}';
                UPDATE "MembershipOrders" SET "Sports" = '{}' WHERE "Sports" @> '{0,1}';
                UPDATE "MembershipOrderMembers" SET "AddedSports" = '{0,1,2,3,4,5,6}' WHERE "AddedSports" @> '{0,1}';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MainSport",
                table: "Clubs");
        }
    }
}
