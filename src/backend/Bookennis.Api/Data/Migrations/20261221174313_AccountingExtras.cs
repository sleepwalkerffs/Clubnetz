using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AccountingExtras : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "BudgetLines_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "DonationCertificates_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "DonationSettings_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.CreateSequence<int>(
                name: "ExpenseClaims_Id_Sequence",
                startValue: 10L,
                incrementBy: 10);

            migrationBuilder.AddColumn<string>(
                name: "LedgerNumber",
                table: "MoneyAccounts",
                type: "character varying(9)",
                maxLength: 9,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VatNumber",
                table: "InvoiceSettings",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatRateBp",
                table: "InvoiceLines",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CanteenHintDismissed",
                table: "AccountingSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ChargesVat",
                table: "AccountingSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "DatevClientNumber",
                table: "AccountingSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DatevConsultantNumber",
                table: "AccountingSettings",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ReadsReceipts",
                table: "AccountingSettings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "TaxLimitValues",
                table: "AccountingSettings",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<string>(
                name: "TaxLimits",
                table: "AccountingSettings",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExpenseClaimId",
                table: "AccountingReceipts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VatRateBp",
                table: "AccountingEntryLines",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsDonation",
                table: "AccountingCategories",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "VatRateBp",
                table: "AccountingCategories",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BudgetLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    FiscalYearId = table.Column<int>(type: "integer", nullable: false),
                    CategoryId = table.Column<int>(type: "integer", nullable: false),
                    CostCenterId = table.Column<int>(type: "integer", nullable: true),
                    AmountCents = table.Column<int>(type: "integer", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BudgetLines_AccountingCategories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "AccountingCategories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BudgetLines_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BudgetLines_CostCenters_CostCenterId",
                        column: x => x.CostCenterId,
                        principalTable: "CostCenters",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BudgetLines_FiscalYears_FiscalYearId",
                        column: x => x.FiscalYearId,
                        principalTable: "FiscalYears",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DonationCertificates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    DonorMemberId = table.Column<int>(type: "integer", nullable: true),
                    DonorName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DonorAddress = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    DonationDate = table.Column<DateOnly>(type: "date", nullable: false),
                    WaivedExpenses = table.Column<bool>(type: "boolean", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    IssuedByMemberId = table.Column<int>(type: "integer", nullable: true),
                    CancelledAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonationCertificates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DonationCertificates_AccountingEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "AccountingEntries",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DonationCertificates_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DonationCertificates_Members_DonorMemberId",
                        column: x => x.DonorMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_DonationCertificates_Members_IssuedByMemberId",
                        column: x => x.IssuedByMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DonationSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Address = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Place = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TaxOffice = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TaxNumber = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NoticeKind = table.Column<int>(type: "integer", nullable: false),
                    NoticeDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AssessmentPeriod = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Purposes = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FeesDeductible = table.Column<bool>(type: "boolean", nullable: false),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonationSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DonationSettings_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExpenseClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    MemberId = table.Column<int>(type: "integer", nullable: true),
                    MemberName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AmountCents = table.Column<int>(type: "integer", nullable: false),
                    ReceiptDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaidBy = table.Column<int>(type: "integer", nullable: false),
                    Iban = table.Column<string>(type: "character varying(34)", maxLength: 34, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DecidedByMemberId = table.Column<int>(type: "integer", nullable: true),
                    EntryId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Created = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "NOW()"),
                    Metadata_CreationUserId = table.Column<int>(type: "integer", nullable: true),
                    Metadata_Modified = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Metadata_ModificationUserId = table.Column<int>(type: "integer", nullable: true),
                    ClubId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExpenseClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExpenseClaims_AccountingEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "AccountingEntries",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ExpenseClaims_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ExpenseClaims_Members_DecidedByMemberId",
                        column: x => x.DecidedByMemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ExpenseClaims_Members_MemberId",
                        column: x => x.MemberId,
                        principalTable: "Members",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "DonationCertificateContents",
                columns: table => new
                {
                    DonationCertificateId = table.Column<int>(type: "integer", nullable: false),
                    Data = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DonationCertificateContents", x => x.DonationCertificateId);
                    table.ForeignKey(
                        name: "FK_DonationCertificateContents_DonationCertificates_DonationCe~",
                        column: x => x.DonationCertificateId,
                        principalTable: "DonationCertificates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccountingReceipts_ExpenseClaimId",
                table: "AccountingReceipts",
                column: "ExpenseClaimId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetLines_CategoryId",
                table: "BudgetLines",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetLines_ClubId",
                table: "BudgetLines",
                column: "ClubId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetLines_CostCenterId",
                table: "BudgetLines",
                column: "CostCenterId");

            migrationBuilder.CreateIndex(
                name: "UX_BudgetLines_FiscalYearId_CategoryId_CostCenterId",
                table: "BudgetLines",
                columns: new[] { "FiscalYearId", "CategoryId", "CostCenterId" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_DonationCertificates_DonorMemberId",
                table: "DonationCertificates",
                column: "DonorMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_DonationCertificates_IssuedByMemberId",
                table: "DonationCertificates",
                column: "IssuedByMemberId");

            migrationBuilder.CreateIndex(
                name: "UX_DonationCertificates_ClubId_Year_Sequence",
                table: "DonationCertificates",
                columns: new[] { "ClubId", "Year", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_DonationCertificates_EntryId",
                table: "DonationCertificates",
                column: "EntryId",
                unique: true,
                filter: "\"CancelledAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_DonationSettings_ClubId",
                table: "DonationSettings",
                column: "ClubId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_ClubId_Status",
                table: "ExpenseClaims",
                columns: new[] { "ClubId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_DecidedByMemberId",
                table: "ExpenseClaims",
                column: "DecidedByMemberId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_MemberId",
                table: "ExpenseClaims",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "UX_ExpenseClaims_EntryId",
                table: "ExpenseClaims",
                column: "EntryId",
                unique: true,
                filter: "\"EntryId\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_AccountingReceipts_ExpenseClaims_ExpenseClaimId",
                table: "AccountingReceipts",
                column: "ExpenseClaimId",
                principalTable: "ExpenseClaims",
                principalColumn: "Id");

            // Clubs with their own permission table: every member may send receipts there too (the default of the new permission; admins have all)
            foreach (var role in new[] { 0, 1, 3, 4, 5, 7, 8, 9 })
            {
                migrationBuilder.Sql($"""
                    INSERT INTO "RolePermissions" ("Id", "Role", "Permission", "ClubId")
                    SELECT nextval('"RolePermissions_Id_Sequence"'), {role}, 'ReceiptsSubmit', c."Id" FROM "Clubs" c WHERE c."HasCustomPermissions";
                    """);
            }

            // The donation category of the template
            migrationBuilder.Sql("""UPDATE "AccountingCategories" SET "IsDonation" = TRUE WHERE "Kind" = 0 AND "Name" IN ('Spenden', 'Donations');""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DELETE FROM "RolePermissions" WHERE "Permission" = 'ReceiptsSubmit';""");
            migrationBuilder.Sql("""DELETE FROM "PermissionGrants" WHERE "Permission" = 'ReceiptsSubmit';""");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountingReceipts_ExpenseClaims_ExpenseClaimId",
                table: "AccountingReceipts");

            migrationBuilder.DropTable(
                name: "BudgetLines");

            migrationBuilder.DropTable(
                name: "DonationCertificateContents");

            migrationBuilder.DropTable(
                name: "DonationSettings");

            migrationBuilder.DropTable(
                name: "ExpenseClaims");

            migrationBuilder.DropTable(
                name: "DonationCertificates");

            migrationBuilder.DropIndex(
                name: "IX_AccountingReceipts_ExpenseClaimId",
                table: "AccountingReceipts");

            migrationBuilder.DropColumn(
                name: "LedgerNumber",
                table: "MoneyAccounts");

            migrationBuilder.DropColumn(
                name: "VatNumber",
                table: "InvoiceSettings");

            migrationBuilder.DropColumn(
                name: "VatRateBp",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "CanteenHintDismissed",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "ChargesVat",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "DatevClientNumber",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "DatevConsultantNumber",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "ReadsReceipts",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "TaxLimitValues",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "TaxLimits",
                table: "AccountingSettings");

            migrationBuilder.DropColumn(
                name: "ExpenseClaimId",
                table: "AccountingReceipts");

            migrationBuilder.DropColumn(
                name: "VatRateBp",
                table: "AccountingEntryLines");

            migrationBuilder.DropColumn(
                name: "IsDonation",
                table: "AccountingCategories");

            migrationBuilder.DropColumn(
                name: "VatRateBp",
                table: "AccountingCategories");

            migrationBuilder.DropSequence(
                name: "BudgetLines_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "DonationCertificates_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "DonationSettings_Id_Sequence");

            migrationBuilder.DropSequence(
                name: "ExpenseClaims_Id_Sequence");
        }
    }
}
