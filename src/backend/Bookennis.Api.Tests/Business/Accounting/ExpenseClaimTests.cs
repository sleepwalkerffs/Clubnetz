using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.Permissions;
using Bookennis.Api.Tests.Business.ClubAnnouncements;
using Bookennis.Api.Tests.Business.Push;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Bookennis.Shared.Controller.Accounting;
using FluentAssertions;
using Fusonic.Extensions.Common.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;
using AccountingEntryKind = Bookennis.Shared.Controller.Accounting.AccountingEntryKind;
using ExpenseClaimStatus = Bookennis.Shared.Controller.Accounting.ExpenseClaimStatus;
using ExpensePaidBy = Bookennis.Shared.Controller.Accounting.ExpensePaidBy;
using MoneyAccountKind = Bookennis.Shared.Controller.Accounting.MoneyAccountKind;

namespace Bookennis.Api.Tests.Business.Accounting;

/// <summary>Receipts members send to the treasurer: sending, asking back, booking, and who hears of it.</summary>
public class ExpenseClaimTests(TestFixture fixture) : TestBase(fixture)
{
    private const int ClubId = TestDataSeed.ClubId;
    private const int TreasurerUserId = TestDataSeed.AdminId;
    private const int MemberUserId = TestDataSeed.UserId;
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);

    private async Task<AccountingDto> SetUp()
    {
        await SendAsync(new SetUpAccounting(ClubId, new SetUpAccountingModel { FiscalYearStartMonth = 1, FirstYear = 2026 }, Now));
        return await SendAsync(new GetAccounting(ClubId, TreasurerUserId, true, false));
    }

    private static IFormFile Photo(string name = "photo.jpg") => ClubAnnouncementSeed.File(name, [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);

    private static SaveExpenseClaimModel Model(params int[] keptFileIds) => new()
    {
        Purpose = "Balls for the youth", AmountCents = 2_450, ReceiptDate = new DateOnly(2026, 11, 5), PaidBy = ExpensePaidBy.Member, Iban = "AT61 1904 3002 3457 3201", KeptFileIds = [.. keptFileIds],
    };

    private Task<ExpenseClaimDto> Submit(int userId = MemberUserId, int files = 1)
        => SendAsync(new CreateExpenseClaim(ClubId, userId, Model(), Enumerable.Range(1, files).Select(i => Photo($"photo{i}.jpg")).ToList(), Now));

    private static SaveAccountingEntryModel Entry(AccountingDto basics, List<int>? receiptIds = null) => new()
    {
        Date = new DateOnly(2026, 11, 6),
        Text = "Balls",
        Kind = AccountingEntryKind.Booking,
        MoneyAccountId = basics.MoneyAccounts.First(a => a.Kind == MoneyAccountKind.Bank).Id,
        Lines = [new SaveAccountingEntryLineModel { CategoryId = basics.Categories.Single(c => c.Number == "5110").Id, AmountCents = 2_450 }],
        ReceiptIds = receiptIds ?? [],
    };

    private static async Task Rejected(Func<Task> act, AccountingErrorCode code)
        => (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(code.ToString());

    [Fact]
    public async Task Member_SendsAReceipt_OnlyOnceTheClubKeepsItsBooksHere()
    {
        (await SendAsync(new GetMyExpenseClaims(ClubId, MemberUserId))).IsAvailable.Should().BeFalse();
        await Rejected(() => Submit(), AccountingErrorCode.AccountingNotSetUp);
        await SetUp();

        await Rejected(() => Submit(files: 0), AccountingErrorCode.AccountingExpenseClaimFilesInvalid);
        await Rejected(() => Submit(files: 6), AccountingErrorCode.AccountingExpenseClaimFilesInvalid);
        await Rejected(() => SendAsync(new CreateExpenseClaim(ClubId, MemberUserId, Model(), [ClubAnnouncementSeed.File("virus.exe", [1, 2])], Now)), AccountingErrorCode.AccountingReceiptTypeNotAllowed);
        var claim = await Submit(files: 2);

        claim.Should().BeEquivalentTo(new { Status = ExpenseClaimStatus.Submitted, AmountCents = 2_450, Iban = "AT611904300234573201", MemberId = TestDataSeed.Member1Id }, o => o.ExcludingMissingMembers());
        claim.Files.Should().HaveCount(2);
        var mine = await SendAsync(new GetMyExpenseClaims(ClubId, MemberUserId));
        mine.IsAvailable.Should().BeTrue();
        mine.Claims.Should().ContainSingle().Which.Id.Should().Be(claim.Id);
        (await SendAsync(new GetMyExpenseClaims(ClubId, TreasurerUserId))).Claims.Should().BeEmpty("everybody only sees their own ones here");
        (await SendAsync(new GetMyExpenseClaimFile(ClubId, MemberUserId, claim.Id, claim.Files[0].Id))).Data.Should().HaveCount(7);
        await FluentActions.Awaiting(() => SendAsync(new GetMyExpenseClaimFile(ClubId, TreasurerUserId, claim.Id, claim.Files[0].Id))).Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task OpenFiles_AreNotInTheInbox_AndCantBeUsedElsewhere()
    {
        var basics = await SetUp();
        var claim = await Submit();

        (await SendAsync(new GetAccountingReceiptInbox(ClubId))).Should().BeEmpty();
        await Rejected(() => SendAsync(new DeleteAccountingReceipt(ClubId, claim.Files[0].Id)), AccountingErrorCode.AccountingReceiptOfExpenseClaim);
        await Rejected(() => SendAsync(new CreateAccountingEntry(ClubId, TreasurerUserId, Entry(basics, [claim.Files[0].Id]), Now)), AccountingErrorCode.AccountingReceiptOfExpenseClaim);
        (await SendAsync(new GetAccountingSummary(ClubId, basics.FiscalYears.Single().Id))).OpenExpenseClaims.Should().Be(1);
    }

    [Fact]
    public async Task Question_IsAnsweredByChangingIt_WithTheFilesThatStay()
    {
        await SetUp();
        var claim = await Submit(files: 2);
        await Rejected(() => SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, claim.Id, ExpenseClaimDecision.Ask, null, claim.SubmittedAt, Now)), AccountingErrorCode.AccountingExpenseClaimNoteInvalid);
        (await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, claim.Id, ExpenseClaimDecision.Ask, "For which team?", claim.SubmittedAt, Now))).Status.Should().Be(ExpenseClaimStatus.Question);
        (await SendAsync(new GetMyExpenseClaims(ClubId, MemberUserId))).Claims.Single().Note.Should().Be("For which team?");

        var kept = claim.Files[1].Id;
        var changed = await SendAsync(new UpdateExpenseClaim(ClubId, MemberUserId, claim.Id, Model(kept) with { Purpose = "Balls, U12" }, [Photo("new.jpg")], Now));

        changed.Status.Should().Be(ExpenseClaimStatus.Submitted);
        changed.Purpose.Should().Be("Balls, U12");
        changed.Files.Select(f => f.FileName).Should().Equal("photo2.jpg", "new.jpg");
        await FluentActions.Awaiting(() => SendAsync(new UpdateExpenseClaim(ClubId, MemberUserId, claim.Id, Model(claim.Files[0].Id), [], Now))).Should().ThrowAsync<EntityNotFoundException>("that file is gone");
        await FluentActions.Awaiting(() => SendAsync(new UpdateExpenseClaim(ClubId, TreasurerUserId, claim.Id, Model(kept), [], Now))).Should().ThrowAsync<EntityNotFoundException>("it belongs to somebody else");
    }

    [Fact]
    public async Task Booking_TakesTheFilesAlong_AndCancellingTheEntryOpensItAgain()
    {
        var basics = await SetUp();
        var claim = await Submit(files: 2);
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, claim.Id, ExpenseClaimDecision.Approve, null, claim.SubmittedAt, Now));

        var entry = await SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, claim.Id, Entry(basics), claim.SubmittedAt, Now));

        entry.Receipts.Should().HaveCount(2);
        var booked = (await SendAsync(new GetExpenseClaims(ClubId, false))).Single();
        booked.Should().BeEquivalentTo(new { Status = ExpenseClaimStatus.Booked, EntryId = (int?)entry.Id, EntryNumber = (int?)entry.Number }, o => o.ExcludingMissingMembers());
        (await SendAsync(new GetExpenseClaims(ClubId, true))).Should().BeEmpty();
        (await SendAsync(new GetMyExpenseClaims(ClubId, MemberUserId))).Claims.Single().Should().BeEquivalentTo(new { Status = ExpenseClaimStatus.Booked, EntryId = (int?)null }, o => o.ExcludingMissingMembers());
        await Rejected(() => SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, claim.Id, Entry(basics), claim.SubmittedAt, Now)), AccountingErrorCode.AccountingExpenseClaimNotOpen);

        await SendAsync(new CancelAccountingEntry(ClubId, TreasurerUserId, entry.Id, "Wrong account", Now));

        (await SendAsync(new GetExpenseClaims(ClubId, true))).Should().ContainSingle().Which.Files.Should().HaveCount(2);
        (await SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, claim.Id, Entry(basics), claim.SubmittedAt, Now))).Receipts.Should().HaveCount(2);
    }

    [Fact]
    public async Task Withdrawing_DeletesTheFiles_UntilItIsDecided()
    {
        await SetUp();
        var claim = await Submit();
        await FluentActions.Awaiting(() => SendAsync(new DeleteExpenseClaim(ClubId, TreasurerUserId, claim.Id))).Should().ThrowAsync<EntityNotFoundException>();
        await SendAsync(new DeleteExpenseClaim(ClubId, MemberUserId, claim.Id));
        (await QueryAsync(ctx => ctx.AccountingReceipts.CountAsync())).Should().Be(0);

        var decided = await Submit();
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, decided.Id, ExpenseClaimDecision.Reject, "Private", decided.SubmittedAt, Now));
        // A private photo sent by mistake doesn't stay with the club
        await SendAsync(new DeleteExpenseClaim(ClubId, MemberUserId, decided.Id));
        (await QueryAsync(ctx => ctx.AccountingReceipts.CountAsync())).Should().Be(0);

        var approved = await Submit();
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, approved.Id, ExpenseClaimDecision.Approve, null, approved.SubmittedAt, Now));
        await Rejected(() => SendAsync(new DeleteExpenseClaim(ClubId, MemberUserId, approved.Id)), AccountingErrorCode.AccountingExpenseClaimNotOpen);
    }

    [Fact]
    public async Task Treasurer_DecidesOnlyAboutTheVersionTheySaw()
    {
        var basics = await SetUp();
        var seen = await Submit();
        var later = Now.AddMinutes(5);
        await SendAsync(new UpdateExpenseClaim(ClubId, MemberUserId, seen.Id, Model(seen.Files[0].Id) with { AmountCents = 45_000 }, [], later));

        await Rejected(() => SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, seen.Id, ExpenseClaimDecision.Approve, null, seen.SubmittedAt, Now)), AccountingErrorCode.AccountingExpenseClaimChanged);
        await Rejected(() => SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, seen.Id, Entry(basics), seen.SubmittedAt, Now)), AccountingErrorCode.AccountingExpenseClaimChanged);
        await Rejected(() => SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, seen.Id, ExpenseClaimDecision.Approve, null, null, Now)), AccountingErrorCode.AccountingExpenseClaimChanged);

        var current = (await SendAsync(new GetExpenseClaims(ClubId, true))).Single();
        (await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, seen.Id, ExpenseClaimDecision.Approve, null, current.SubmittedAt, Now))).AmountCents.Should().Be(45_000);
    }

    [Fact]
    public async Task MemberLeaves_OnlyWhatTheClubNeedsStays()
    {
        var basics = await SetUp();
        var open = await Submit();
        var rejected = await Submit();
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, rejected.Id, ExpenseClaimDecision.Reject, "Private", rejected.SubmittedAt, Now));
        var approved = await Submit();
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, approved.Id, ExpenseClaimDecision.Approve, null, approved.SubmittedAt, Now));
        var booked = await Submit();
        await SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, booked.Id, Entry(basics), booked.SubmittedAt, Now));
        var memberId = await QueryAsync(ctx => ctx.ClubMembers.Where(m => m.ClubId == ClubId && m.UserId == MemberUserId).Select(m => m.Id).SingleAsync());

        await SendAsync(new AdminRemoveClubMember(ClubId, memberId));

        var left = await SendAsync(new GetExpenseClaims(ClubId, false));
        left.Select(c => c.Id).Should().BeEquivalentTo([approved.Id, booked.Id]).And.NotContain([open.Id, rejected.Id]);
        left.Single(c => c.Id == approved.Id).Iban.Should().NotBeNull("the money is still to be paid");
        left.Single(c => c.Id == booked.Id).Iban.Should().BeNull();
        (await QueryAsync(ctx => ctx.AccountingReceipts.CountAsync())).Should().Be(2);

        await SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, approved.Id, Entry(basics), approved.SubmittedAt, Now));
        (await SendAsync(new GetExpenseClaims(ClubId, false))).Should().OnlyContain(c => c.Iban == null);
    }

    [Fact]
    public async Task Rejecting_ForgetsTheAccount_AndOfAMemberWhoLeftTheWholeReceipt()
    {
        await SetUp();
        var rejected = await Submit();
        (await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, rejected.Id, ExpenseClaimDecision.Reject, "Private", rejected.SubmittedAt, Now))).Iban.Should().BeNull();

        var approved = await Submit();
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, approved.Id, ExpenseClaimDecision.Approve, null, approved.SubmittedAt, Now));
        var memberId = await QueryAsync(ctx => ctx.ClubMembers.Where(m => m.ClubId == ClubId && m.UserId == MemberUserId).Select(m => m.Id).SingleAsync());
        await SendAsync(new AdminRemoveClubMember(ClubId, memberId));

        // Nobody could ever delete it: it goes with its files
        await SendAsync(new DecideExpenseClaim(ClubId, TreasurerUserId, approved.Id, ExpenseClaimDecision.Reject, "Never paid", approved.SubmittedAt, Now));
        (await SendAsync(new GetExpenseClaims(ClubId, false))).Should().BeEmpty();
        (await QueryAsync(ctx => ctx.AccountingReceipts.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task Space_IsCheckedByTheDeclaredSizes_BeforeAnyFileIsRead()
    {
        await SetUp();
        var first = await Submit();
        // Five files of the largest size: with the one before, more than a member may have waiting. Reading them would fail.
        var large = Enumerable.Range(1, ExpenseClaim.MaxFiles).Select(i => (IFormFile)new FormFile(new UnreadableStream(), 0, AccountingReceipt.MaxSizeInBytes, "files", $"large{i}.jpg")).ToList();

        await Rejected(() => SendAsync(new CreateExpenseClaim(ClubId, MemberUserId, Model(), large, Now)), AccountingErrorCode.AccountingExpenseClaimStorageFull);
        await Rejected(() => SendAsync(new UpdateExpenseClaim(ClubId, MemberUserId, first.Id, Model(first.Files[0].Id), large, Now)), AccountingErrorCode.AccountingExpenseClaimFilesInvalid);
    }

    private sealed class UnreadableStream : MemoryStream
    {
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("Read before the checks.");
        public override int Read(Span<byte> buffer) => throw new InvalidOperationException("Read before the checks.");
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new InvalidOperationException("Read before the checks.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => throw new InvalidOperationException("Read before the checks.");
    }

    [Fact]
    public async Task DeletingTheClub_RemovesClaimsBudgetAndDonations()
    {
        var basics = await SetUp();
        await SendAsync(new BookExpenseClaim(ClubId, TreasurerUserId, (await Submit()).Id, Entry(basics), Now, Now));
        await Submit();
        await SendAsync(new SaveBudget(ClubId, basics.FiscalYears.Single().Id, new SaveBudgetModel { Lines = [new SaveBudgetLineModel { CategoryId = basics.Categories[0].Id, AmountCents = 5 }] }));
        await QueryAsync(async ctx =>
        {
            (await ctx.Clubs.SingleAsync(c => c.Id == ClubId)).Deactivate();
            await ctx.SaveChangesAsync();
            return 0;
        });

        await SendAsync(new DeleteAdminClub(ClubId));

        (await QueryAsync(ctx => ctx.ExpenseClaims.IgnoreQueryFilters().CountAsync())).Should().Be(0);
        (await QueryAsync(ctx => ctx.BudgetLines.IgnoreQueryFilters().CountAsync())).Should().Be(0);
    }

    // ---------- who hears of it ----------

    [Fact]
    public async Task Treasurers_AreThoseWithThePermission_ByRoleOrGrant()
    {
        Task<List<int>> Holders() => QueryAsync(ctx => PermissionHolders.MemberIds(ctx, ClubId, Permission.AccountingManage, CancellationToken.None));
        (await Holders()).Should().Equal(TestDataSeed.Member2Id);

        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubModuleGrant(ClubId, ClubModule.MemberManagement, ModuleGrantSource.Granted, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2), null, null, null));
            ctx.Add(new PermissionGrant(ClubId, TestDataSeed.Member1Id, Permission.AccountingManage, null, null, PermissionEffect.Allow, null, null));
            await ctx.SaveChangesAsync();
            return 0;
        });
        (await Holders()).Should().BeEquivalentTo([TestDataSeed.Member1Id, TestDataSeed.Member2Id]);
    }

    [Fact]
    public async Task Push_GoesToTheTreasurers_AndBackToTheMember()
    {
        await SetUp();
        var claim = await Submit();
        var service = new RecordingPushNotificationService();
        await QueryAsync(async ctx =>
        {
            var notifier = new ExpenseClaimPushNotifier(ctx, service);
            await PushTestHelper.AddSubscription(ctx, TreasurerUserId, PushTestHelper.Endpoint + "t");
            await PushTestHelper.AddSubscription(ctx, MemberUserId);

            await notifier.ClaimSent(claim.Id, MemberUserId, CancellationToken.None);
            var sent = service.Sent.Should().ContainSingle().Subject;
            sent.UserIds.Should().Equal(TreasurerUserId);
            sent.German.Title.Should().StartWith("Beleg von ");
            sent.German.Body.Should().Contain("Balls for the youth").And.Contain("24,50");
            sent.English.Title.Should().StartWith("Receipt from ");

            service.Sent.Clear();
            (await ctx.ExpenseClaims.SingleAsync(c => c.Id == claim.Id)).Ask("Why?", TestDataSeed.Member2Id, Now);
            await ctx.SaveChangesAsync();
            await notifier.ClaimDecided(claim.Id, TreasurerUserId, CancellationToken.None);
            service.Sent.Should().ContainSingle().Which.UserIds.Should().Equal(MemberUserId);
            service.Sent[0].English.Title.Should().Be("Question about your receipt");
            service.Sent[0].English.Url.Should().EndWith("/my-receipts");
            return 0;
        });
    }
}
