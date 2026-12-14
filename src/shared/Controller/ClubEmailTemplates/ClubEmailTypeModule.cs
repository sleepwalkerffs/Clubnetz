using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Shared.Controller.ClubEmailTemplates;

/// <summary>The module an email belongs to (none = the basis): a club without the module neither sees nor edits its template.</summary>
public static class ClubEmailTypeModule
{
    public static ClubModule? Module(this ClubEmailType type) => type switch
    {
        ClubEmailType.BadgeAwarded => ClubModule.Statistics,
        ClubEmailType.MembershipPaymentReceived or ClubEmailType.MembershipApproved or ClubEmailType.MembershipPaymentFailed
            or ClubEmailType.MembershipNeedsAttention or ClubEmailType.MemberInvitation or ClubEmailType.ClubJoinInvitation => ClubModule.MemberManagement,
        ClubEmailType.CourtPurchaseConfirmed or ClubEmailType.CourtPurchaseFailed or ClubEmailType.CourtPurchaseNeedsAttention
            or ClubEmailType.CourtPurchaseCompensated => ClubModule.OnlinePayments,
        ClubEmailType.ClubhouseTabPaid or ClubEmailType.ClubhouseTabNeedsAttention => ClubModule.Clubhouse,
        ClubEmailType.Invoice or ClubEmailType.InvoiceReminder => ClubModule.Accounting,
        _ => null,
    };
}
