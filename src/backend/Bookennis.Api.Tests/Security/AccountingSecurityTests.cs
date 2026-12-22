using System.Net;
using Bookennis.Domain.Accounting;
using FluentAssertions;
using FluentAssertions.Execution;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// The accounting over HTTP: the books are for the treasurers and admins of the club, the auditors read them and record their
/// audit, nobody else gets in, a treasurer of club B can't reach club A, and nothing is reachable with an API key.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class AccountingSecurityTests(ApiSecurityFixture app)
{
    private static string AccountingOf(SeededClub club) => $"/api/Clubs/{club.Id}/Accounting";

    private async Task<ApiResponse> Send(HttpMethod method, string url, SeededUser user, string? body = null)
    {
        var cookie = await app.Login(user);
        return await app.Send(method, url, body: body, configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
    }

    /// <summary>What the auditors may read, with the seeded ids of the club.</summary>
    private static string[] Reads(SeededClub club) =>
    [
        "",
        $"fiscal-years/{club.FiscalYearId}/summary",
        $"fiscal-years/{club.FiscalYearId}/income-statement",
        $"fiscal-years/{club.FiscalYearId}/cost-centers",
        $"fiscal-years/{club.FiscalYearId}/money-accounts/{club.MoneyAccountId}/sheet",
        $"fiscal-years/{club.FiscalYearId}/export",
        $"fiscal-years/{club.FiscalYearId}/entries",
        $"entries/{club.AccountingEntryId}",
        "receipts",
        $"receipts/{club.AccountingReceiptId}/file",
        "automation",
        "proposals",
        "bank-statements",
        $"bank-statements?moneyAccountId={club.MoneyAccountId}",
        "bank-transactions",
        "bank-rules",
        "invoice-settings",
        "invoices",
        $"invoices/{club.InvoiceId}",
        $"invoices/{club.InvoiceId}/pdf",
        $"fiscal-years/{club.FiscalYearId}/tax-limits",
        $"fiscal-years/{club.FiscalYearId}/budget",
        $"fiscal-years/{club.FiscalYearId}/budget/pdf",
        "vat-report?from=2026-01-01&to=2030-12-31",
        $"fiscal-years/{club.FiscalYearId}/export/journal",
        $"fiscal-years/{club.FiscalYearId}/export/receipts",
    ];

    /// <summary>Everything that changes the books, only for treasurers and admins.</summary>
    private static (HttpMethod Method, string Path, string? Body)[] Writes(SeededClub club) =>
    [
        (HttpMethod.Get, "members", null),
        (HttpMethod.Post, "setup", """{"fiscalYearStartMonth":1,"firstYear":2026}"""),
        (HttpMethod.Post, "fiscal-years", null),
        (HttpMethod.Put, $"fiscal-years/{club.FiscalYearId}/opening-balances", $$"""{"balances":[{"moneyAccountId":{{club.MoneyAccountId}},"amountCents":1}]}"""),
        (HttpMethod.Post, $"fiscal-years/{club.FiscalYearId}/close", null),
        (HttpMethod.Post, $"fiscal-years/{club.FiscalYearId}/reopen", null),
        (HttpMethod.Post, "money-accounts", """{"name":"Stolen","kind":"Cash"}"""),
        (HttpMethod.Put, $"money-accounts/{club.MoneyAccountId}", """{"name":"Stolen","kind":"Cash"}"""),
        (HttpMethod.Delete, $"money-accounts/{club.MoneyAccountId}", null),
        (HttpMethod.Post, "categories", """{"name":"Stolen","kind":"Income"}"""),
        (HttpMethod.Put, $"categories/{club.AccountingCategoryId}", """{"name":"Stolen","kind":"Income"}"""),
        (HttpMethod.Delete, $"categories/{club.AccountingCategoryId}", null),
        (HttpMethod.Post, "cost-centers", """{"name":"Stolen"}"""),
        (HttpMethod.Put, $"cost-centers/{club.CostCenterId}", """{"name":"Stolen"}"""),
        (HttpMethod.Delete, $"cost-centers/{club.CostCenterId}", null),
        (HttpMethod.Post, "entries", $$"""{"date":"{{DateTime.UtcNow:yyyy-MM-dd}}","text":"Stolen","kind":"Transfer","moneyAccountId":{{club.MoneyAccountId}},"toMoneyAccountId":{{club.MoneyAccountId}},"transferAmountCents":1}"""),
        (HttpMethod.Put, $"entries/{club.AccountingEntryId}", $$"""{"date":"{{DateTime.UtcNow:yyyy-MM-dd}}","text":"Stolen","kind":"Booking","moneyAccountId":{{club.MoneyAccountId}},"lines":[{"categoryId":{{club.AccountingCategoryId}},"amountCents":1}]}"""),
        (HttpMethod.Post, $"entries/{club.AccountingEntryId}/cancel", """{"reason":"Stolen"}"""),
        (HttpMethod.Delete, $"receipts/{club.AccountingInboxReceiptId}", null),
        (HttpMethod.Put, "automation", $$"""{"bankMoneyAccountId":{{club.MoneyAccountId}},"sources":[]}"""),
        (HttpMethod.Post, "proposals/sync", null),
        (HttpMethod.Post, $"proposals/{club.AccountingProposalId}/book", "{}"),
        (HttpMethod.Post, $"proposals/{club.AccountingProposalId}/dismiss", null),
        (HttpMethod.Post, "bank-statements", null),
        (HttpMethod.Post, "demo-bank-statement", null),
        (HttpMethod.Post, "demo-bank-statement/import", null),
        (HttpMethod.Post, $"bank-transactions/{club.BankTransactionId}/match", $$"""{"entryId":{{club.AccountingEntryId}}}"""),
        (HttpMethod.Post, $"bank-transactions/{club.BankTransactionId}/book", $$"""{"date":"{{DateTime.UtcNow:yyyy-MM-dd}}","text":"Stolen","kind":"Booking","moneyAccountId":{{club.MoneyAccountId}},"lines":[{"categoryId":{{club.AccountingCategoryId}},"amountCents":4200}]}"""),
        (HttpMethod.Post, $"bank-transactions/book-by-rules?moneyAccountId={club.MoneyAccountId}", null),
        (HttpMethod.Post, $"bank-transactions/{club.BankTransactionId}/ignore", null),
        (HttpMethod.Post, $"bank-transactions/{club.BankTransactionId}/reopen", null),
        (HttpMethod.Post, "bank-rules", $$"""{"matchText":"Stolen","categoryId":{{club.AccountingCategoryId}}}"""),
        (HttpMethod.Put, $"bank-rules/{club.BankRuleId}", $$"""{"matchText":"Stolen","categoryId":{{club.AccountingCategoryId}}}"""),
        (HttpMethod.Delete, $"bank-rules/{club.BankRuleId}", null),
        (HttpMethod.Put, "invoice-settings", $$"""{"address":"Stolen","moneyAccountId":{{club.MoneyAccountId}}}"""),
        (HttpMethod.Post, "invoices", InvoiceBody(club)),
        (HttpMethod.Put, $"invoices/{club.InvoiceId}", InvoiceBody(club)),
        (HttpMethod.Delete, $"invoices/{club.InvoiceId}", null),
        (HttpMethod.Post, $"invoices/{club.InvoiceId}/issue", null),
        (HttpMethod.Post, $"invoices/{club.InvoiceId}/send", """{"email":"thief@example.test"}"""),
        (HttpMethod.Post, $"invoices/{club.InvoiceId}/remind", """{"email":"thief@example.test"}"""),
        (HttpMethod.Post, $"invoices/{club.InvoiceId}/pay", $$"""{"moneyAccountId":{{club.MoneyAccountId}},"date":"{{DateTime.UtcNow:yyyy-MM-dd}}"}"""),
        (HttpMethod.Post, $"invoices/{club.InvoiceId}/cancel", """{"reason":"Stolen"}"""),
        (HttpMethod.Put, "options", """{"chargesVat":true}"""),
        (HttpMethod.Put, "tax-limits", "{}"),
        (HttpMethod.Put, "tax-limits/value", """{"key":"AustriaCanteenDays","year":2026,"value":1}"""),
        (HttpMethod.Post, "canteen-hint/dismiss", null),
        (HttpMethod.Put, $"fiscal-years/{club.FiscalYearId}/budget", """{"lines":[]}"""),
        (HttpMethod.Post, $"receipts/{club.AccountingReceiptId}/read", null),
        // IBANs, addresses and birth dates of members: not for the auditors
        (HttpMethod.Get, "expense-claims", null),
        (HttpMethod.Post, $"expense-claims/{club.ExpenseClaimId}/approve", "{}"),
        (HttpMethod.Post, $"expense-claims/{club.ExpenseClaimId}/ask", """{"note":"Stolen"}"""),
        (HttpMethod.Post, $"expense-claims/{club.ExpenseClaimId}/reject", """{"note":"Stolen"}"""),
        (HttpMethod.Post, $"expense-claims/{club.ExpenseClaimId}/book", $$"""{"date":"{{DateTime.UtcNow:yyyy-MM-dd}}","text":"Stolen","kind":"Booking","moneyAccountId":{{club.MoneyAccountId}},"lines":[{"categoryId":{{club.AccountingCategoryId}},"amountCents":1}]}"""),
        (HttpMethod.Get, "donations?year=2026", null),
        (HttpMethod.Get, "donations/donors?year=2026", null),
        (HttpMethod.Get, "donation-settings", null),
        (HttpMethod.Put, "donation-settings", """{"address":"Stolen"}"""),
        (HttpMethod.Post, "donation-certificates", $$"""{"entryId":{{club.AccountingEntryId}},"donorName":"Stolen","donorAddress":"Stolen"}"""),
        (HttpMethod.Get, $"donation-certificates/{club.DonationCertificateId}/pdf", null),
        (HttpMethod.Post, $"donation-certificates/{club.DonationCertificateId}/cancel", null),
    ];

    private static string InvoiceBody(SeededClub club)
        => $$"""{"recipientName":"Stolen","invoiceDate":"{{DateTime.UtcNow:yyyy-MM-dd}}","dueDate":"{{DateTime.UtcNow:yyyy-MM-dd}}","lines":[{"text":"X","quantity":1,"unitPriceCents":100,"categoryId":{{club.AccountingCategoryId}}}]}""";

    /// <summary>The path names something of the club (a year in the query does not).</summary>
    private static bool HasId(string path) => path.Split('?')[0].Any(char.IsDigit) || path.Contains("Id=", StringComparison.Ordinal);

    private static string AuditBody => """{"status":"Audited","comment":"Fine"}""";

    [Fact]
    public async Task ApiKey_NeverReachesTheAccounting()
    {
        var key = await app.NewKey(app.ClubA);

        using var scope = new AssertionScope();
        foreach (var path in Reads(app.ClubA))
        {
            var response = await app.Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/{path}", key.Bearer);
            response.Status.Should().Be(HttpStatusCode.Unauthorized, path);
            response.RanAsKey.Should().BeFalse(path);
        }
    }

    [Fact]
    public async Task MembersAndOtherRoles_GetNothing()
    {
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            // The plain member is the payer of the seeded entry: being named in the books gives no right to read them
            foreach (var user in new[] { app.ClubA.Member, app.MemberOfA, app.EnrolledMemberOfA, app.HostOfA, app.SportsDirectorOfA })
            {
                foreach (var path in Reads(app.ClubA))
                    (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/{path}", user)).Status.Should().Be(HttpStatusCode.Forbidden, $"{user.Email} GET {path}");
                foreach (var (method, path, body) in Writes(app.ClubA))
                    (await Send(method, $"{AccountingOf(app.ClubA)}/{path}", user, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{user.Email} {method} {path}");
                (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubA)}/fiscal-years/{app.ClubA.FiscalYearId}/audit", user, AuditBody)).Status.Should().Be(HttpStatusCode.Forbidden, user.Email);
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task Auditor_ReadsEverything_ButChangesNothing()
    {
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var path in Reads(app.ClubA))
                (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/{path}", app.AuditorOfA)).Status.Should().Be(HttpStatusCode.OK, path);
            foreach (var (method, path, body) in Writes(app.ClubA))
                (await Send(method, $"{AccountingOf(app.ClubA)}/{path}", app.AuditorOfA, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");

            var basics = await Send(HttpMethod.Get, AccountingOf(app.ClubA), app.AuditorOfA);
            basics.Body.Should().Contain("\"canManage\":false").And.Contain("\"canAudit\":true").And.NotContain(ApiSecurityFixture.Canary);

            // The year is open: the audit is refused by the rules, not by the policy
            (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubA)}/fiscal-years/{app.ClubA.FiscalYearId}/audit", app.AuditorOfA, AuditBody)).Status.Should().Be(HttpStatusCode.PreconditionFailed);

            // Being an auditor gives no other rights
            (await Send(HttpMethod.Get, $"/api/Clubs/{app.ClubA.Id}/MembershipPayments?seasonId={app.ClubA.SeasonId}", app.AuditorOfA)).Status.Should().Be(HttpStatusCode.Forbidden);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task Treasurer_KeepsTheBooks_ButDoesNotAuditThem()
    {
        var basics = await Send(HttpMethod.Get, AccountingOf(app.ClubA), app.TreasurerOfA);
        var entry = await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/entries/{app.ClubA.AccountingEntryId}", app.TreasurerOfA);
        var members = await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/members", app.TreasurerOfA);
        var audit = await Send(HttpMethod.Post, $"{AccountingOf(app.ClubA)}/fiscal-years/{app.ClubA.FiscalYearId}/audit", app.TreasurerOfA, AuditBody);

        using var scope = new AssertionScope();
        basics.Status.Should().Be(HttpStatusCode.OK);
        basics.Body.Should().Contain("\"canManage\":true").And.Contain($"Bank {ApiSecurityFixture.Marker}").And.NotContain(ApiSecurityFixture.Canary);
        entry.Status.Should().Be(HttpStatusCode.OK);
        entry.Body.Should().Contain($"Entry {ApiSecurityFixture.Marker}");
        members.Status.Should().Be(HttpStatusCode.OK);
        members.Body.Should().Contain($"First{ApiSecurityFixture.Marker}").And.NotContain("@security.test").And.NotContain("1990").And.NotContain(ApiSecurityFixture.Canary);
        audit.Status.Should().Be(HttpStatusCode.Forbidden);
    }

    // ---------- receipts members send ----------

    private static string ClaimsOf(SeededClub club) => $"/api/Clubs/{club.Id}/ExpenseClaims";

    [Fact]
    public async Task ExpenseClaims_AreOnlyForTheMemberWhoSentThem()
    {
        var before = await app.Fingerprint(app.ClubA);
        var file = $"{ClaimsOf(app.ClubA)}/{app.ClubA.ExpenseClaimId}/files/{app.ClubA.ExpenseClaimFileId}";
        var claim = $"{ClaimsOf(app.ClubA)}/{app.ClubA.ExpenseClaimId}";

        using (new AssertionScope())
        {
            var own = await Send(HttpMethod.Get, ClaimsOf(app.ClubA), app.ClubA.Member);
            own.Status.Should().Be(HttpStatusCode.OK);
            own.Body.Should().Contain($"Claim {ApiSecurityFixture.Marker}").And.NotContain(ApiSecurityFixture.Canary);
            (await Send(HttpMethod.Get, file, app.ClubA.Member)).Status.Should().Be(HttpStatusCode.OK);

            // Other members, and the treasurer on the page of the members: nothing of the claim
            foreach (var user in new[] { app.EnrolledMemberOfA, app.TreasurerOfA })
            {
                var others = await Send(HttpMethod.Get, ClaimsOf(app.ClubA), user);
                others.Status.Should().Be(HttpStatusCode.OK, user.Email);
                others.Body.Should().NotContain($"Claim {ApiSecurityFixture.Marker}", user.Email);
                (await Send(HttpMethod.Get, file, user)).Status.Should().Be(HttpStatusCode.NotFound, user.Email);
                (await Send(HttpMethod.Delete, claim, user)).Status.Should().Be(HttpStatusCode.NotFound, user.Email);
            }

            // Another club: neither through club A nor with the ids of club A through its own
            (await Send(HttpMethod.Get, ClaimsOf(app.ClubA), app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Get, file, app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Get, $"{ClaimsOf(app.ClubB)}/{app.ClubA.ExpenseClaimId}/files/{app.ClubA.ExpenseClaimFileId}", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.NotFound);
            (await Send(HttpMethod.Delete, $"{ClaimsOf(app.ClubB)}/{app.ClubA.ExpenseClaimId}", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.NotFound);

            var key = await app.NewKey(app.ClubA);
            (await app.Send(HttpMethod.Get, ClaimsOf(app.ClubA), key.Bearer)).Status.Should().Be(HttpStatusCode.Unauthorized);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    private async Task<ApiResponse> SendClaim(HttpMethod method, string url, SeededUser? user, string? bearer = null, byte[]? file = null, string fileName = "receipt.jpg", int[]? kept = null)
    {
        var cookie = user is null ? null : await app.Login(user);
        return await app.Send(method, url, bearer, configure: request =>
        {
            if (cookie is not null)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            var form = new MultipartFormDataContent
            {
                { new StringContent("Balls"), "purpose" },
                { new StringContent("2450"), "amountCents" },
                { new StringContent(DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), "receiptDate" },
                { new StringContent("Club"), "paidBy" },
            };
            foreach (var id in kept ?? [])
                form.Add(new StringContent(id.ToString(System.Globalization.CultureInfo.InvariantCulture)), "keptFileIds");
            if (file is not null)
            {
                var content = new ByteArrayContent(file);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
                form.Add(content, "files", fileName);
            }
            request.Content = form;
        });
    }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];

    [Fact]
    public async Task ExpenseClaims_NotActiveMembersAndOtherMembersAndKeys_ChangeNothing()
    {
        var before = await app.Fingerprint(app.ClubA);
        var claim = $"{ClaimsOf(app.ClubA)}/{app.ClubA.ExpenseClaimId}";
        var file = $"{claim}/files/{app.ClubA.ExpenseClaimFileId}";

        using (new AssertionScope())
        {
            // The plain member of club A is no active member: they see their receipt, but send or change none
            (await SendClaim(HttpMethod.Post, ClaimsOf(app.ClubA), app.ClubA.Member, file: Jpeg)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await SendClaim(HttpMethod.Put, claim, app.ClubA.Member, file: Jpeg)).Status.Should().Be(HttpStatusCode.Forbidden);

            // An active member can't change the receipt of another one
            (await SendClaim(HttpMethod.Put, claim, app.EnrolledMemberOfA, file: Jpeg)).Status.Should().Be(HttpStatusCode.NotFound);
            (await SendClaim(HttpMethod.Put, claim, app.EnrolledMemberOfA, kept: [app.ClubA.ExpenseClaimFileId])).Status.Should().Be(HttpStatusCode.NotFound);

            // Never with an API key, not even a key of the member's own
            var key = await app.NewKey(app.ClubA);
            (await SendClaim(HttpMethod.Post, ClaimsOf(app.ClubA), null, key.Bearer, Jpeg)).Status.Should().Be(HttpStatusCode.Unauthorized);
            (await SendClaim(HttpMethod.Put, claim, null, key.Bearer, Jpeg)).Status.Should().Be(HttpStatusCode.Unauthorized);
            (await app.Send(HttpMethod.Delete, claim, key.Bearer)).Status.Should().Be(HttpStatusCode.Unauthorized);
            (await app.Send(HttpMethod.Get, file, key.Bearer)).Status.Should().Be(HttpStatusCode.Unauthorized);
            (await app.Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/receipts/{app.ClubA.ExpenseClaimFileId}/file", key.Bearer)).Status.Should().NotBe(HttpStatusCode.OK);

            // The file of an open receipt is for the treasurer: an auditor sees it once it is booked
            (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/receipts/{app.ClubA.ExpenseClaimFileId}/file", app.AuditorOfA)).Status.Should().Be(HttpStatusCode.NotFound);
            (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/receipts/{app.ClubA.ExpenseClaimFileId}/file", app.TreasurerOfA)).Status.Should().Be(HttpStatusCode.OK);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task ExpenseClaim_IsDecidedOnlyAsSeen_AndThenTheMemberChangesItNoMore()
    {
        // A file that only claims to be a photo is refused
        var fake = await SendClaim(HttpMethod.Post, ClaimsOf(app.ClubA), app.EnrolledMemberOfA, file: "MZ\u0090\u0000 not a photo"u8.ToArray(), fileName: "receipt.jpg");
        fake.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        fake.Body.Should().Contain(nameof(AccountingErrorCode.AccountingReceiptTypeNotAllowed));

        var sent = await SendClaim(HttpMethod.Post, ClaimsOf(app.ClubA), app.EnrolledMemberOfA, file: Jpeg);
        sent.Status.Should().Be(HttpStatusCode.OK, sent.Body);
        using var json = System.Text.Json.JsonDocument.Parse(sent.Body);
        var id = json.RootElement.GetProperty("id").GetInt32();
        var submittedAt = json.RootElement.GetProperty("submittedAt").GetDateTimeOffset();
        var approve = $"{AccountingOf(app.ClubA)}/expense-claims/{id}/approve";

        using (new AssertionScope())
        {
            // A version the treasurer did not see is not approved
            var stale = await Send(HttpMethod.Post, approve, app.TreasurerOfA, $$"""{"submittedAt":"{{submittedAt.AddMinutes(-1):O}}"}""");
            stale.Status.Should().Be(HttpStatusCode.PreconditionFailed);
            stale.Body.Should().Contain(nameof(AccountingErrorCode.AccountingExpenseClaimChanged));
            (await Send(HttpMethod.Post, approve, app.TreasurerOfA, "{}")).Body.Should().Contain(nameof(AccountingErrorCode.AccountingExpenseClaimChanged));
            (await Send(HttpMethod.Post, approve, app.TreasurerOfA, $$"""{"submittedAt":"{{submittedAt:O}}"}""")).Status.Should().Be(HttpStatusCode.OK);

            // Approved, it is the club's
            var change = await SendClaim(HttpMethod.Put, $"{ClaimsOf(app.ClubA)}/{id}", app.EnrolledMemberOfA, file: Jpeg);
            change.Status.Should().Be(HttpStatusCode.PreconditionFailed);
            change.Body.Should().Contain(nameof(AccountingErrorCode.AccountingExpenseClaimNotOpen));
            (await Send(HttpMethod.Delete, $"{ClaimsOf(app.ClubA)}/{id}", app.EnrolledMemberOfA)).Body.Should().Contain(nameof(AccountingErrorCode.AccountingExpenseClaimNotOpen));
        }
    }

    /// <summary>The sample statement of the demo deletes entries: it must not exist for a real club.</summary>
    [Fact]
    public async Task DemoBankStatement_OutsideTheDemo_IsNotFoundAndChangesNothing()
    {
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var path in new[] { "demo-bank-statement", "demo-bank-statement/import" })
                (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubA)}/{path}", app.TreasurerOfA)).Status.Should().Be(HttpStatusCode.NotFound, path);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task TreasurerOfAnotherClub_CannotTouchTheBooks()
    {
        // The admin of club B keeps the books of club B
        var attacker = app.ClubB.Admin;
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            // Through the routes of club A: no member there
            foreach (var path in Reads(app.ClubA))
                (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubA)}/{path}", attacker)).Status.Should().Be(HttpStatusCode.Forbidden, path);
            foreach (var (method, path, body) in Writes(app.ClubA))
                (await Send(method, $"{AccountingOf(app.ClubA)}/{path}", attacker, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");

            // Through the routes of club B with ids of club A: not found
            foreach (var path in Reads(app.ClubA).Where(HasId))
                (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubB)}/{path}", attacker)).Status.Should().Be(HttpStatusCode.NotFound, path);
            foreach (var (method, path, body) in Writes(app.ClubA).Where(w => HasId(w.Path)))
                (await Send(method, $"{AccountingOf(app.ClubB)}/{path}", attacker, body)).Status.Should().Be(HttpStatusCode.NotFound, $"{method} {path}");

            // An entry of club B onto the bank account and the category of club A, with a receipt and a payer of club A
            var date = DateTime.UtcNow.ToString("yyyy-MM-dd");
            (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubB)}/entries", attacker,
                    $$"""{"date":"{{date}}","text":"X","kind":"Booking","moneyAccountId":{{app.ClubA.MoneyAccountId}},"lines":[{"categoryId":{{app.ClubB.AccountingCategoryId}},"amountCents":1}]}"""))
                .Status.Should().Be(HttpStatusCode.NotFound);
            (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubB)}/entries", attacker,
                    $$"""{"date":"{{date}}","text":"X","kind":"Booking","moneyAccountId":{{app.ClubB.MoneyAccountId}},"lines":[{"categoryId":{{app.ClubA.AccountingCategoryId}},"amountCents":1}]}"""))
                .Status.Should().Be(HttpStatusCode.NotFound);
            (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubB)}/entries", attacker,
                    $$"""{"date":"{{date}}","text":"X","kind":"Booking","moneyAccountId":{{app.ClubB.MoneyAccountId}},"lines":[{"categoryId":{{app.ClubB.AccountingCategoryId}},"amountCents":1}],"receiptIds":[{{app.ClubA.AccountingInboxReceiptId}}]}"""))
                .Status.Should().Be(HttpStatusCode.NotFound);
            (await Send(HttpMethod.Post, $"{AccountingOf(app.ClubB)}/entries", attacker,
                    $$"""{"date":"{{date}}","text":"X","kind":"Booking","moneyAccountId":{{app.ClubB.MoneyAccountId}},"lines":[{"categoryId":{{app.ClubB.AccountingCategoryId}},"amountCents":1}],"counterpartyMemberId":{{app.MemberOfA.MemberId}}}"""))
                .Status.Should().Be(HttpStatusCode.NotFound);

            // What club B lists: nothing of club A (not checked: the members of club B, the admin of club A who plays in B is one of them, under the name of club A)
            foreach (var path in new[] { "", "receipts", $"fiscal-years/{app.ClubB.FiscalYearId}/entries", "proposals", "bank-transactions", "bank-rules", "bank-statements", "invoices", "invoice-settings" })
                (await Send(HttpMethod.Get, $"{AccountingOf(app.ClubB)}/{path}", attacker)).Body.Should().NotContain(ApiSecurityFixture.Marker, path);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }
}
