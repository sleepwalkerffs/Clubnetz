using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookennis.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClubBillingBasisAndReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "LastReminderOn",
                table: "ClubBillingInvoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ModulesPausedOn",
                table: "ClubBillingInvoices",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "PaymentProcessing",
                table: "ClubBillingInvoices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReadyEmailSentAt",
                table: "ClubBillingInvoices",
                type: "timestamp with time zone",
                nullable: true);

            // Free grants (Granted, Founding, Legacy, Demo; Trial is new) of a module may no longer overlap. Going from the oldest: a newer
            // grant that overlaps a kept older one starts the day after the older one ends; one that is covered completely (the older one
            // has no end, or ends on or after it) is revoked (it ends the day before it starts). Revoked grants are left as they are.
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    g RECORD;
                    start_on DATE;
                    older_end DATE;
                    older_open BOOLEAN;
                BEGIN
                    FOR g IN SELECT "Id", "ClubId", "Module", "ValidFrom", "ValidUntil" FROM "ClubModuleGrants"
                             WHERE "Source" <> 0 AND ("ValidUntil" IS NULL OR "ValidUntil" >= "ValidFrom")
                             ORDER BY "Id"
                    LOOP
                        start_on := g."ValidFrom";
                        LOOP
                            SELECT bool_or(o."ValidUntil" IS NULL), max(o."ValidUntil") INTO older_open, older_end
                            FROM "ClubModuleGrants" o
                            WHERE o."ClubId" = g."ClubId" AND o."Module" = g."Module" AND o."Source" <> 0 AND o."Id" < g."Id"
                              AND (o."ValidUntil" IS NULL OR o."ValidUntil" >= o."ValidFrom")
                              AND o."ValidFrom" <= COALESCE(g."ValidUntil", DATE '9999-12-31')
                              AND start_on <= COALESCE(o."ValidUntil", DATE '9999-12-31');
                            EXIT WHEN older_open IS NULL;
                            IF older_open OR older_end >= COALESCE(g."ValidUntil", DATE '9999-12-31') THEN
                                UPDATE "ClubModuleGrants" SET "ValidUntil" = g."ValidFrom" - 1, "Metadata_Modified" = NOW() WHERE "Id" = g."Id";
                                EXIT;
                            END IF;
                            start_on := older_end + 1;
                            UPDATE "ClubModuleGrants" SET "ValidFrom" = start_on, "Metadata_Modified" = NOW() WHERE "Id" = g."Id";
                        END LOOP;
                    END LOOP;
                END $$;
                """);

            // The basis (booking, courts, members) became a module too: every club that exists today keeps it (source Legacy, open end)
            // until the platform admin ends it or the club subscribes
            migrationBuilder.Sql("""
                INSERT INTO "ClubModuleGrants" ("Id", "ClubId", "Module", "Source", "ValidFrom", "ValidUntil", "Note", "Metadata_Created")
                SELECT nextval('"ClubModuleGrants_Id_Sequence"'), c."Id", 6, 3, DATE '2020-01-01', NULL, 'Before the basis was a module', NOW()
                FROM "Clubs" c
                WHERE NOT EXISTS (SELECT 1 FROM "ClubModuleGrants" g WHERE g."ClubId" = c."Id" AND g."Module" = 6);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The basis was no module before: its grants (legacy, trial, demo and purchased) go. The trimmed or revoked overlapping free grants
            // stay as they are (the older code reads them fine).
            migrationBuilder.Sql("""DELETE FROM "ClubModuleGrants" WHERE "Module" = 6;""");

            migrationBuilder.DropColumn(
                name: "LastReminderOn",
                table: "ClubBillingInvoices");

            migrationBuilder.DropColumn(
                name: "ModulesPausedOn",
                table: "ClubBillingInvoices");

            migrationBuilder.DropColumn(
                name: "PaymentProcessing",
                table: "ClubBillingInvoices");

            migrationBuilder.DropColumn(
                name: "ReadyEmailSentAt",
                table: "ClubBillingInvoices");
        }
    }
}
