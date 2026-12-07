using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddClubBilling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "BillingPriceLists_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ClubBillingInvoices_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ClubModuleGrants_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ClubSubscriptions_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ClubUsageSnapshots_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateTable(
                name: "BillingPriceLists",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    BasePerCourtCents = table.Column<long>(type: "bigint", nullable: false),
                    PerMemberCents = table.Column<long>(type: "bigint", nullable: false),
                    MinimumCents = table.Column<long>(type: "bigint", nullable: false),
                    FirstYearDiscountPercent = table.Column<int>(type: "integer", nullable: false),
                    PriceGuaranteeYears = table.Column<int>(type: "integer", nullable: false),
                    ModulePrices = table.Column<string>(type: "jsonb", nullable: false),
                    Packages = table.Column<string>(type: "jsonb", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BillingPriceLists", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ClubUsageSnapshots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Courts = table.Column<int>(type: "integer", nullable: false),
                    RegisteredMembers = table.Column<int>(type: "integer", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubUsageSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubUsageSnapshots_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClubSubscriptions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    PriceListId = table.Column<int>(type: "integer", nullable: false),
                    StartYear = table.Column<int>(type: "integer", nullable: false),
                    GuaranteedUntilYear = table.Column<int>(type: "integer", nullable: false),
                    Modules = table.Column<string>(type: "jsonb", nullable: false),
                    PaidYear = table.Column<int>(type: "integer", nullable: false),
                    BilledFrom = table.Column<DateOnly>(type: "date", nullable: true),
                    PaidCourts = table.Column<int>(type: "integer", nullable: false),
                    PaidMembers = table.Column<int>(type: "integer", nullable: false),
                    DiscountPercent = table.Column<int>(type: "integer", nullable: false),
                    FirstYearDiscount = table.Column<bool>(type: "boolean", nullable: false),
                    CreditCents = table.Column<long>(type: "bigint", nullable: false),
                    Contact_Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Contact_Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Contact_Street = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Contact_ZipCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Contact_City = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Contact_CountryCode = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Contact_VatId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    StripeCustomerId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubSubscriptions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubSubscriptions_BillingPriceLists_PriceListId",
                        column: x => x.PriceListId,
                        principalTable: "BillingPriceLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClubSubscriptions_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClubBillingInvoices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    SubscriptionId = table.Column<int>(type: "integer", nullable: false),
                    PriceListId = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Lines = table.Column<string>(type: "jsonb", nullable: false),
                    TotalCents = table.Column<long>(type: "bigint", nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    IssuedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    German = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    StripeInvoiceId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    Number = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    HostedUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PdfUrl = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PaidOutsideStripe = table.Column<bool>(type: "boolean", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubBillingInvoices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubBillingInvoices_BillingPriceLists_PriceListId",
                        column: x => x.PriceListId,
                        principalTable: "BillingPriceLists",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ClubBillingInvoices_ClubSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "ClubSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ClubBillingInvoices_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ClubModuleGrants",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Module = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    GrantedByUserId = table.Column<int>(type: "integer", nullable: true),
                    SubscriptionId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubModuleGrants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubModuleGrants_ClubSubscriptions_SubscriptionId",
                        column: x => x.SubscriptionId,
                        principalTable: "ClubSubscriptions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ClubModuleGrants_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_BillingPriceLists_ValidFrom",
                table: "BillingPriceLists",
                column: "ValidFrom",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClubBillingInvoices_ClubId_Year",
                table: "ClubBillingInvoices",
                columns: new[] { "ClubId", "Year" });

            migrationBuilder.CreateIndex(
                name: "IX_ClubBillingInvoices_PriceListId",
                table: "ClubBillingInvoices",
                column: "PriceListId");

            migrationBuilder.CreateIndex(
                name: "IX_ClubBillingInvoices_SubscriptionId",
                table: "ClubBillingInvoices",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "UX_ClubBillingInvoices_StripeInvoiceId",
                table: "ClubBillingInvoices",
                column: "StripeInvoiceId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClubModuleGrants_ClubId_Module",
                table: "ClubModuleGrants",
                columns: new[] { "ClubId", "Module" });

            migrationBuilder.CreateIndex(
                name: "IX_ClubModuleGrants_SubscriptionId",
                table: "ClubModuleGrants",
                column: "SubscriptionId");

            migrationBuilder.CreateIndex(
                name: "IX_ClubSubscriptions_PriceListId",
                table: "ClubSubscriptions",
                column: "PriceListId");

            migrationBuilder.CreateIndex(
                name: "UX_ClubSubscriptions_ClubId",
                table: "ClubSubscriptions",
                column: "ClubId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ClubSubscriptions_StripeCustomerId",
                table: "ClubSubscriptions",
                column: "StripeCustomerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_ClubUsageSnapshots_ClubId_Day",
                table: "ClubUsageSnapshots",
                columns: new[] { "ClubId", "Day" },
                unique: true);

            // The prices of the strategy paper (slide 17), valid from December 2026. Later versions come from the admin panel.
            migrationBuilder.Sql("""
                INSERT INTO "BillingPriceLists" ("Id", "ValidFrom", "Currency", "BasePerCourtCents", "PerMemberCents", "MinimumCents",
                    "FirstYearDiscountPercent", "PriceGuaranteeYears", "ModulePrices", "Packages", "Metadata_Created")
                VALUES (nextval('"BillingPriceLists_Id_Sequence"'), '2026-12-01', 'eur', 4900, 100, 24900, 50, 3,
                    '[{"module":"Statistics","perCourtCents":600},{"module":"SubscriptionPlanner","perCourtCents":600},{"module":"Clubhouse","perCourtCents":600},{"module":"MemberManagement","perCourtCents":900},{"module":"OnlinePayments","perCourtCents":900},{"module":"Accounting","perCourtCents":900}]',
                    '[{"key":"clubleben","nameEn":"Club life","nameDe":"Clubleben","modules":["Statistics","SubscriptionPlanner","Clubhouse"],"perCourtCents":1500,"sortOrder":1},{"key":"verwaltung","nameEn":"Administration","nameDe":"Verwaltung","modules":["MemberManagement","OnlinePayments","Accounting"],"perCourtCents":2400,"sortOrder":2},{"key":"komplett","nameEn":"Complete","nameDe":"Komplett","modules":["Statistics","SubscriptionPlanner","Clubhouse","MemberManagement","OnlinePayments","Accounting"],"perCourtCents":3600,"sortOrder":3}]',
                    NOW());
                """);

            // Clubs that exist today keep every module they had (source Legacy, open end) until the platform admin ends it
            migrationBuilder.Sql("""
                INSERT INTO "ClubModuleGrants" ("Id", "ClubId", "Module", "Source", "ValidFrom", "ValidUntil", "Note", "Metadata_Created")
                SELECT nextval('"ClubModuleGrants_Id_Sequence"'), c."Id", m.module, 3, CURRENT_DATE, NULL, 'Before modules existed', NOW()
                FROM "Clubs" c CROSS JOIN (VALUES (0), (1), (2), (3), (4), (5)) AS m(module);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClubBillingInvoices");

            migrationBuilder.DropTable(
                name: "ClubModuleGrants");

            migrationBuilder.DropTable(
                name: "ClubUsageSnapshots");

            migrationBuilder.DropTable(
                name: "ClubSubscriptions");

            migrationBuilder.DropTable(
                name: "BillingPriceLists");

            migrationBuilder.DropSequence(
                name: "BillingPriceLists_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ClubBillingInvoices_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ClubModuleGrants_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ClubSubscriptions_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ClubUsageSnapshots_Id_Sequence");
        }
    }
}
