using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PricingModelB2 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Destructive on purpose (price model B2, nothing billed in production yet): the invoices made with the old line kinds
            // (minimum, first-year discount) go, the subscriptions stay
            migrationBuilder.Sql("""DELETE FROM "ClubBillingInvoices";""");

            migrationBuilder.DropColumn(
                name: "FirstYearDiscount",
                table: "ClubSubscriptions");

            migrationBuilder.DropColumn(
                name: "BasePerCourtCents",
                table: "BillingPriceLists");

            migrationBuilder.DropColumn(
                name: "FirstYearDiscountPercent",
                table: "BillingPriceLists");

            migrationBuilder.DropColumn(
                name: "MinimumCents",
                table: "BillingPriceLists");

            migrationBuilder.AddColumn<long>(
                name: "LicenseCents",
                table: "BillingPriceLists",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "CourtTiers",
                table: "BillingPriceLists",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            // Every version gets the prices of model B2 (12 December 2026, gross): license 200 €, courts 1-3 59 €, 4-6 49 €, 7-9 39 €,
            // from 10 29 €, 0.50 € per member. Module and package prices stay.
            migrationBuilder.Sql("""
                UPDATE "BillingPriceLists" SET "LicenseCents" = 20000, "PerMemberCents" = 50,
                    "CourtTiers" = '[{"fromCourt":1,"perCourtCents":5900},{"fromCourt":4,"perCourtCents":4900},{"fromCourt":7,"perCourtCents":3900},{"fromCourt":10,"perCourtCents":2900}]';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CourtTiers",
                table: "BillingPriceLists");

            migrationBuilder.DropColumn(
                name: "LicenseCents",
                table: "BillingPriceLists");

            migrationBuilder.AddColumn<long>(
                name: "MinimumCents",
                table: "BillingPriceLists",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "FirstYearDiscount",
                table: "ClubSubscriptions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "BasePerCourtCents",
                table: "BillingPriceLists",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<int>(
                name: "FirstYearDiscountPercent",
                table: "BillingPriceLists",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
