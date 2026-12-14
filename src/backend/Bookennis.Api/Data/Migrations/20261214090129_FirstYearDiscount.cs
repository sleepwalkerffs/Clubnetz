using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FirstYearDiscount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FirstYearDiscountPercent",
                table: "ClubSubscriptions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FirstYearDiscountPercent",
                table: "BillingPriceLists",
                type: "integer",
                nullable: false,
                defaultValue: 20);

            // Subscriptions that exist already started without a first-year discount: 0 keeps it that way (null would take the
            // price list's 20 %). The platform admin can change it in the terms of a subscription.
            migrationBuilder.Sql("""UPDATE "ClubSubscriptions" SET "FirstYearDiscountPercent" = 0;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FirstYearDiscountPercent",
                table: "ClubSubscriptions");

            migrationBuilder.DropColumn(
                name: "FirstYearDiscountPercent",
                table: "BillingPriceLists");
        }
    }
}
