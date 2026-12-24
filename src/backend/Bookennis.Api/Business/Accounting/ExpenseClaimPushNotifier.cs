using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Permissions;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Accounting;

/// <summary>
/// Tells the treasurers that a member sent a receipt, and the member what the treasurer decided. <b>Push only</b>; both see it in the app too.
/// </summary>
public interface IExpenseClaimPushNotifier
{
    Task ClaimSent(int expenseClaimId, int byUserId, CancellationToken cancellationToken);

    Task ClaimDecided(int expenseClaimId, int byUserId, CancellationToken cancellationToken);
}

public class ExpenseClaimPushNotifier(AppDbContext context, IPushNotificationService pushNotificationService) : IExpenseClaimPushNotifier
{
    public async Task ClaimSent(int expenseClaimId, int byUserId, CancellationToken cancellationToken)
    {
        var claim = await Load(expenseClaimId, cancellationToken);
        var treasurers = await PermissionHolders.MemberIds(context, claim.ClubId, Permission.AccountingManage, cancellationToken);
        await Notify(claim, treasurers, byUserId, "ExpenseClaimSent_Title", $"/clubs/{claim.ClubId}/finances?tab=receipts", cancellationToken);
    }

    public async Task ClaimDecided(int expenseClaimId, int byUserId, CancellationToken cancellationToken)
    {
        var claim = await Load(expenseClaimId, cancellationToken);
        if (claim.MemberId is { } memberId)
            await Notify(claim, [memberId], byUserId, $"ExpenseClaim{claim.Status}_Title", $"/clubs/{claim.ClubId}/my-receipts", cancellationToken);
    }

    private Task<ExpenseClaim> Load(int expenseClaimId, CancellationToken cancellationToken)
        => context.ExpenseClaims.IgnoreQueryFilters().AsNoTracking().SingleAsync(c => c.Id == expenseClaimId, cancellationToken);

    private async Task Notify(ExpenseClaim claim, IReadOnlyCollection<int> memberIds, int byUserId, string titleKey, string url, CancellationToken cancellationToken)
    {
        var region = await context.GetClubRegion(claim.ClubId, cancellationToken);
        var money = await context.GetAccountingRegion(claim.ClubId, cancellationToken, ignoreFilters: true);
        var recipients = await PushRecipients.ForMembers(context, NotificationType.ExpenseClaim, memberIds, byUserId, cancellationToken);
        await pushNotificationService.Notify(
            recipients,
            region.InCulture(culture => new PushNotification(
                PushTexts.Get(culture, titleKey, claim.MemberName),
                PushTexts.Get(culture, "ExpenseClaim_Body", claim.Purpose, money.Culture(culture.TwoLetterISOLanguageName == "de").Money(claim.AmountCents)),
                url,
                Tag: $"expense-claim-{claim.Id}")),
            cancellationToken);
    }
}
