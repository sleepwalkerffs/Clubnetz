using Bookennis.Api.Business.Push;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Families;
using Bookennis.Domain.Members;
using Bookennis.Domain.Memberships;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.User;
using Fusonic.Extensions.Common.Security;
using Microsoft.EntityFrameworkCore;
using Bookennis.Api.Infrastructure.Audit;

namespace Bookennis.Api.Business.Profile;

/// <summary>
/// Collects the personal data stored about the current user (GDPR Art. 15 / 20) in a machine readable form. The controller hands it out
/// as a JSON download. Co-players of bookings are included by name only, because they are part of the user's own booking records.
/// </summary>
[AuditedRead]
public record ExportPersonalData : IQuery<PersonalDataExport>
{
    public class Handler(AppDbContext context, IUserAccessor userAccessor) : IRequestHandler<ExportPersonalData, PersonalDataExport>
    {
        public async Task<PersonalDataExport> Handle(ExportPersonalData request, CancellationToken cancellationToken)
        {
            if (!userAccessor.TryGetUserId(out var userId))
                throw new AuthorizationFailedException();

            var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
                ?? throw new AuthorizationFailedException();

            var hasProfilePicture = await context.UserProfilePictures.AnyAsync(p => p.UserId == userId, cancellationToken);

            var members = await (
                from member in context.Set<Member>().IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on member.ClubId equals club.Id
                where member.UserId == userId
                orderby club.Name, member.MemberType
                select new
                {
                    member.Id,
                    ClubName = club.Name,
                    member.MemberType,
                    member.UserRoles,
                    PinnedCards = context.MemberStartPageSettings.Where(s => s.MemberId == member.Id).Select(s => s.PinnedCards).FirstOrDefault(),
                }
            ).ToListAsync(cancellationToken);
            var memberIds = members.ConvertAll(m => m.Id);

            var seasons = await (
                from memberSeason in context.MemberSeasons.IgnoreQueryFilters()
                join season in context.Seasons.IgnoreQueryFilters() on memberSeason.SeasonId equals season.Id
                where memberIds.Contains(memberSeason.MemberId)
                orderby season.Period.From
                select new { memberSeason.MemberId, season.Period.From, season.Period.To, memberSeason.LeaderboardOptOut }
            ).ToListAsync(cancellationToken);

            var bookings = await (
                from bookingPlayer in context.BookingPlayers
                join booking in context.Bookings.IgnoreQueryFilters() on bookingPlayer.BookingEntryId equals booking.Id
                join club in context.Clubs.IgnoreQueryFilters() on booking.ClubId equals club.Id
                join court in context.Courts.IgnoreQueryFilters() on booking.CourtId equals court.Id
                join playMode in context.PlayModes.IgnoreQueryFilters() on booking.PlayModeId equals playMode.Id
                where memberIds.Contains(bookingPlayer.MemberId)
                orderby booking.Interval.From
                select new
                {
                    booking.Id,
                    booking.Interval.From,
                    booking.Interval.To,
                    ClubName = club.Name,
                    CourtName = court.Name,
                    PlayModeName = playMode.Name,
                    booking.Comment,
                    CoPlayers = (from otherPlayer in context.BookingPlayers
                                 join otherMember in context.Set<Member>().IgnoreQueryFilters() on otherPlayer.MemberId equals otherMember.Id
                                 join otherUser in context.Users on otherMember.UserId equals otherUser.Id
                                 where otherPlayer.BookingEntryId == booking.Id && !memberIds.Contains(otherPlayer.MemberId)
                                 select otherUser.FullName).ToList()
                }
            ).ToListAsync(cancellationToken);

            var registrations = await (
                from registration in context.ClubEventRegistrations
                join clubEvent in context.ClubEvents.IgnoreQueryFilters() on registration.ClubEventId equals clubEvent.Id
                join club in context.Clubs.IgnoreQueryFilters() on clubEvent.ClubId equals club.Id
                where memberIds.Contains(registration.MemberId)
                orderby clubEvent.StartDate
                select new
                {
                    ClubName = club.Name,
                    clubEvent.Title,
                    clubEvent.StartDate,
                    registration.HeadCount,
                    registration.Comment,
                    registration.RegisteredAt,
                    Answers = (from answer in context.ClubEventRegistrationAnswers
                               join option in context.ClubEventQuestionOptions on answer.ClubEventQuestionOptionId equals option.Id
                               join question in context.ClubEventQuestions on option.ClubEventQuestionId equals question.Id
                               where answer.ClubEventRegistrationId == registration.Id
                               orderby question.SortOrder, option.SortOrder
                               select new PersonalDataEventAnswer(question.Text, option.Label, answer.Quantity)).ToList()
                }
            ).ToListAsync(cancellationToken);

            var tierBadges = await (
                from memberBadge in context.MemberBadges
                join tier in context.BadgeTiers.IgnoreQueryFilters() on memberBadge.BadgeTierId equals tier.Id
                join club in context.Clubs.IgnoreQueryFilters() on tier.ClubId equals club.Id
                where memberIds.Contains(memberBadge.MemberId)
                orderby memberBadge.EarnedAt
                select new PersonalDataBadge(club.Name, tier.Name, memberBadge.EarnedAt)
            ).ToListAsync(cancellationToken);

            var oneTimeBadges = await (
                from award in context.MemberOneTimeBadges
                join badge in context.OneTimeBadges.IgnoreQueryFilters() on award.OneTimeBadgeId equals badge.Id
                join club in context.Clubs.IgnoreQueryFilters() on badge.ClubId equals club.Id
                where memberIds.Contains(award.MemberId)
                orderby award.AwardedAt
                select new PersonalDataBadge(club.Name, badge.Name, award.AwardedAt)
            ).ToListAsync(cancellationToken);

            // Bought court time and booking credits. The ids of the payment provider are left out.
            var courtPurchases = await (
                from purchase in context.CourtPurchases.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on purchase.ClubId equals club.Id
                join court in context.Courts.IgnoreQueryFilters() on purchase.CourtId equals court.Id
                where memberIds.Contains(purchase.MemberId ?? 0)
                orderby purchase.Interval.From
                select new PersonalDataCourtPurchase(
                    club.Name,
                    court.Name,
                    purchase.Interval.From,
                    purchase.Interval.To,
                    purchase.PriceCents / 100m,
                    purchase.AmountDueCents / 100m,
                    purchase.Currency,
                    purchase.CreditUsed,
                    purchase.Status,
                    purchase.PaymentMethod,
                    purchase.Metadata.Created,
                    purchase.PaidAt)
            ).ToListAsync(cancellationToken);

            var bookingCredits = await (
                from grant in context.BookingCreditGrants.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on grant.ClubId equals club.Id
                where memberIds.Contains(grant.MemberId)
                orderby grant.Id
                select new PersonalDataBookingCredit(club.Name, grant.Count, grant.Reason, grant.Note, grant.Metadata.Created)
            ).ToListAsync(cancellationToken);

            // Extra permissions admins gave or took (the role matrix is not personal)
            var permissionGrants = await (
                from grant in context.PermissionGrants.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on grant.ClubId equals club.Id
                where memberIds.Contains(grant.MemberId)
                orderby grant.Id
                select new PersonalDataPermissionGrant(club.Name, grant.Permission, grant.ResourceType, grant.ResourceId, grant.Effect, grant.Note, grant.Metadata.Created)
            ).ToListAsync(cancellationToken);

            // What the user wrote to the support of the platform
            var supportRequests = await (
                from supportRequest in context.SupportRequests.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on supportRequest.ClubId equals club.Id
                where supportRequest.UserId == user.Id
                orderby supportRequest.Id
                select new PersonalDataSupportRequest(supportRequest.Id, club.Name, supportRequest.Metadata.Created, supportRequest.Type, supportRequest.Subject,
                    supportRequest.Message, supportRequest.Page, supportRequest.Browser, supportRequest.DoneAt)
            ).ToListAsync(cancellationToken);

            // What the clubhouse host booked onto the own tabs
            var clubhouseTabs = await (
                from tab in context.ClubhouseTabs.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on tab.ClubId equals club.Id
                where memberIds.Contains(tab.MemberId ?? 0)
                orderby tab.OpenedAt
                select new PersonalDataClubhouseTab(
                    club.Name,
                    tab.OpenedAt,
                    tab.Status,
                    tab.PaymentMethod,
                    tab.PaidAt,
                    tab.Currency,
                    tab.Lines.OrderBy(l => l.AddedAt).Select(l => new PersonalDataClubhouseTabLine(l.Name, l.Quantity, l.UnitPriceCents / 100m, l.AddedAt)).ToList())
            ).ToListAsync(cancellationToken);

            // Entries of the club's books that name the user as who paid or was paid
            var accountingEntries = await (
                from entry in context.AccountingEntries.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on entry.ClubId equals club.Id
                where memberIds.Contains(entry.CounterpartyMemberId ?? 0)
                orderby entry.Date, entry.Number
                select new
                {
                    Club = club.Name,
                    entry.Date,
                    entry.Text,
                    entry.CounterpartyName,
                    entry.Status,
                    Lines = entry.Lines.OrderBy(l => l.Position).Select(l => new { l.CategoryId, l.AmountCents }).ToList(),
                }
            ).ToListAsync(cancellationToken);
            // Invoices of the clubs to the user (drafts are not sent yet)
            var invoices = await (
                from invoice in context.Invoices.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on invoice.ClubId equals club.Id
                where memberIds.Contains(invoice.RecipientMemberId ?? 0) && invoice.Status != Domain.Accounting.InvoiceStatus.Draft
                orderby invoice.InvoiceDate
                select new PersonalDataInvoice(club.Name, invoice.Number, invoice.InvoiceDate, invoice.DueDate, invoice.RecipientName, invoice.RecipientAddress,
                    invoice.RecipientEmail, invoice.Subject, invoice.TotalCents / 100m, invoice.Status, invoice.PaidDate,
                    invoice.Lines.OrderBy(l => l.Position).Select(l => new PersonalDataInvoiceLine(l.Text, l.Quantity, l.UnitPriceCents / 100m)).ToList())
            ).ToListAsync(cancellationToken);

            // Suggested entries of the automatic entries that name the user (booked ones are in the entries above)
            var accountingProposals = await (
                from proposal in context.AccountingProposals.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on proposal.ClubId equals club.Id
                where memberIds.Contains(proposal.CounterpartyMemberId ?? 0) && proposal.Status != Domain.Accounting.AccountingProposalStatus.Booked
                orderby proposal.Date
                select new PersonalDataAccountingProposal(club.Name, proposal.Date, proposal.Text, proposal.CounterpartyName, proposal.AmountCents / 100m, proposal.Status)
            ).ToListAsync(cancellationToken);
            // Receipts the user sent to the treasurer, and certificates for their donations
            var expenseClaims = await (
                from claim in context.ExpenseClaims.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on claim.ClubId equals club.Id
                where memberIds.Contains(claim.MemberId ?? 0)
                orderby claim.SubmittedAt
                select new PersonalDataExpenseClaim(club.Name, claim.ReceiptDate, claim.Purpose, claim.AmountCents / 100m, claim.PaidBy, claim.Iban, claim.Status, claim.Note, claim.SubmittedAt,
                    context.AccountingReceipts.IgnoreQueryFilters().Where(r => r.ExpenseClaimId == claim.Id).Select(r => r.FileName).ToList())
            ).ToListAsync(cancellationToken);
            var donationCertificates = await (
                from certificate in context.DonationCertificates.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on certificate.ClubId equals club.Id
                where memberIds.Contains(certificate.DonorMemberId ?? 0)
                orderby certificate.IssuedAt
                select new PersonalDataDonationCertificate(club.Name, certificate.Year, certificate.Sequence, certificate.DonorName, certificate.DonorAddress, certificate.AmountCents / 100m,
                    certificate.DonationDate, certificate.IssuedAt, certificate.CancelledAt)
            ).ToListAsync(cancellationToken);
            var categoryIds = accountingEntries.SelectMany(e => e.Lines.Select(l => l.CategoryId)).Distinct().ToList();
            var categoryNames = await context.AccountingCategories.IgnoreQueryFilters()
                .Where(c => categoryIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

            var subscriptionPlans = await context.SubscriptionPlans
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Include(p => p.Participants)
                .Where(p => p.OwnerUserId == userId)
                .OrderBy(p => p.StartDate)
                .ToListAsync(cancellationToken);

            var children = await context.Users
                .AsNoTracking()
                .Where(u => u.BelongsToUserId == userId)
                .OrderBy(u => u.FirstName)
                .Select(u => new PersonalDataChild(u.FirstName, u.LastName, u.Birthday, u.Gender))
                .ToListAsync(cancellationToken);

            var pushSubscriptions = await context.PushSubscriptions
                .Where(s => s.UserId == userId)
                .OrderBy(s => s.Id)
                .Select(s => new { s.Endpoint, s.Metadata.Created })
                .ToListAsync(cancellationToken);

            var notificationPreferences = await context.NotificationPreferences
                .Where(p => p.UserId == userId)
                .OrderBy(p => p.Type)
                .Select(p => new PersonalDataNotificationPreference(p.Type, p.Push, p.Email))
                .ToListAsync(cancellationToken);

            // Membership fees the user paid or is covered by. The ids of the payment provider are left out.
            var membershipOrders = await (
                from order in context.MembershipOrders.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on order.ClubId equals club.Id
                join season in context.Seasons.IgnoreQueryFilters() on order.SeasonId equals season.Id
                where memberIds.Contains(order.PayerMemberId ?? 0) || order.Members.Any(m => memberIds.Contains(m.MemberId))
                orderby order.Id
                select new PersonalDataMembershipOrder(
                    club.Name,
                    order.PlanName,
                    season.Period.From,
                    season.Period.To,
                    order.AmountCents / 100m,
                    order.Currency,
                    order.Status,
                    order.PaymentMethod,
                    memberIds.Contains(order.PayerMemberId ?? 0),
                    order.Members.Any(m => memberIds.Contains(m.MemberId)),
                    order.Metadata.Created,
                    order.ApprovedAt,
                    order.PaidAt)
            ).ToListAsync(cancellationToken);

            // Teams of the club the user plays in (and whether as captain)
            var teams = await (
                from teamMember in context.TeamMembers
                join team in context.Teams.IgnoreQueryFilters() on teamMember.TeamId equals team.Id
                join club in context.Clubs.IgnoreQueryFilters() on team.ClubId equals club.Id
                join season in context.Seasons.IgnoreQueryFilters() on team.SeasonId equals season.Id
                where memberIds.Contains(teamMember.MemberId)
                orderby season.Period.From, team.SortOrder
                select new PersonalDataTeam(club.Name, team.Name, team.Sport, season.Period.From, season.Period.To, memberIds.Contains(team.CaptainMemberId ?? 0))
            ).ToListAsync(cancellationToken);

            // Looking for players: the requests the user made and the ones the user was asked to join, with the own answer
            var playRequests = await (
                from playRequest in context.PlayRequests.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on playRequest.ClubId equals club.Id
                join playMode in context.PlayModes.IgnoreQueryFilters() on playRequest.PlayModeId equals playMode.Id
                join requester in context.Set<Member>().IgnoreQueryFilters() on playRequest.RequesterMemberId equals requester.Id
                join requesterUser in context.Users on requester.UserId equals requesterUser.Id
                let ownInvitation = context.PlayRequestInvitees.FirstOrDefault(i => i.PlayRequestId == playRequest.Id && memberIds.Contains(i.MemberId))
                where memberIds.Contains(playRequest.RequesterMemberId) || ownInvitation != null
                orderby playRequest.StartsAt
                select new PersonalDataPlayRequest(
                    club.Name,
                    playRequest.StartsAt,
                    playRequest.EndsAt,
                    playMode.Name,
                    playRequest.Comment,
                    playRequest.Status,
                    memberIds.Contains(playRequest.RequesterMemberId),
                    requesterUser.FullName,
                    ownInvitation == null ? null : ownInvitation.Status,
                    ownInvitation == null ? null : ownInvitation.RespondedAt,
                    playRequest.CreatedAt)
            ).ToListAsync(cancellationToken);

            // The own groups of players (to ask them together), with the names in them
            var playerGroups = await (
                from playerGroup in context.PlayerGroups.IgnoreQueryFilters()
                join club in context.Clubs.IgnoreQueryFilters() on playerGroup.ClubId equals club.Id
                where memberIds.Contains(playerGroup.OwnerMemberId)
                orderby club.Name, playerGroup.Name
                select new PersonalDataPlayerGroup(
                    club.Name,
                    playerGroup.Name,
                    (from groupMember in context.PlayerGroupMembers
                     join member in context.Set<Member>().IgnoreQueryFilters() on groupMember.MemberId equals member.Id
                     join memberUser in context.Users on member.UserId equals memberUser.Id
                     where groupMember.PlayerGroupId == playerGroup.Id
                     orderby memberUser.FullName
                     select memberUser.FullName).ToList())
            ).ToListAsync(cancellationToken);

            // The families the user is a parent or a child of, with the other members
            var families = await (
                from link in context.FamilyMembers.IgnoreQueryFilters()
                join family in context.Families.IgnoreQueryFilters() on link.FamilyId equals family.Id
                join club in context.Clubs.IgnoreQueryFilters() on family.ClubId equals club.Id
                where memberIds.Contains(link.MemberId)
                orderby club.Name
                select new PersonalDataFamily(
                    club.Name,
                    link is ParentFamilyMember,
                    (from other in context.FamilyMembers.IgnoreQueryFilters()
                     join member in context.Set<Member>().IgnoreQueryFilters() on other.MemberId equals member.Id
                     join memberUser in context.Users on member.UserId equals memberUser.Id
                     where other.FamilyId == family.Id && !memberIds.Contains(other.MemberId)
                     orderby memberUser.FullName
                     select new PersonalDataFamilyMember(memberUser.FullName, other is ParentFamilyMember)).ToList())
            ).ToListAsync(cancellationToken);

            return new PersonalDataExport(
                DateTimeOffset.UtcNow,
                new PersonalDataAccount(
                    user.FirstName,
                    user.LastName,
                    user.Email,
                    user.Birthday,
                    user.Gender,
                    user.Language,
                    NullIfEmpty(user.Street),
                    NullIfEmpty(user.ZipCode),
                    NullIfEmpty(user.City),
                    user.Country,
                    user.EmailConfirmed,
                    hasProfilePicture,
                    user.PrivacyPolicyAcceptedAt,
                    user.WhatsNewSeenAt),
                members.ConvertAll(m => new PersonalDataMembership(
                    m.ClubName,
                    m.MemberType,
                    m.UserRoles,
                    seasons.Where(s => s.MemberId == m.Id).Select(s => new PersonalDataSeason(s.From, s.To, s.LeaderboardOptOut)).ToList(),
                    m.PinnedCards ?? [])),
                bookings.ConvertAll(b => new PersonalDataBooking(b.From, b.To, b.ClubName, b.CourtName, b.PlayModeName, b.CoPlayers, b.Comment)),
                registrations.ConvertAll(r => new PersonalDataEventRegistration(r.ClubName, r.Title, r.StartDate, r.HeadCount, r.Comment, r.RegisteredAt, r.Answers)),
                tierBadges,
                oneTimeBadges,
                subscriptionPlans.ConvertAll(p => new PersonalDataSubscriptionPlan(
                    p.Name,
                    p.StartDate,
                    p.EndDate,
                    p.Participants.OrderBy(x => x.SortOrder).Select(x => new PersonalDataPlanParticipant(x.Name, x.Percentage)).ToList())),
                children,
                pushSubscriptions.ConvertAll(s => new PersonalDataPushDevice(PushEndpoint.Host(s.Endpoint), s.Created)),
                notificationPreferences,
                membershipOrders,
                courtPurchases,
                bookingCredits,
                clubhouseTabs,
                accountingEntries.ConvertAll(e => new PersonalDataAccountingEntry(
                    e.Club, e.Date, e.Text, e.CounterpartyName, e.Status,
                    e.Lines.ConvertAll(l => new PersonalDataAccountingLine(categoryNames.GetValueOrDefault(l.CategoryId, ""), l.AmountCents / 100m)))),
                accountingProposals,
                invoices,
                expenseClaims,
                donationCertificates,
                permissionGrants,
                supportRequests,
                teams,
                playRequests,
                playerGroups,
                families);
        }

        private static string? NullIfEmpty(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }
}

public record PersonalDataExport(
    DateTimeOffset ExportedAt,
    PersonalDataAccount Account,
    List<PersonalDataMembership> Memberships,
    List<PersonalDataBooking> Bookings,
    List<PersonalDataEventRegistration> EventRegistrations,
    List<PersonalDataBadge> Badges,
    List<PersonalDataBadge> OneTimeBadges,
    List<PersonalDataSubscriptionPlan> SubscriptionPlans,
    List<PersonalDataChild> Children,
    List<PersonalDataPushDevice> PushDevices,
    List<PersonalDataNotificationPreference> NotificationPreferences,
    List<PersonalDataMembershipOrder> MembershipOrders,
    List<PersonalDataCourtPurchase> CourtPurchases,
    List<PersonalDataBookingCredit> BookingCredits,
    List<PersonalDataClubhouseTab> ClubhouseTabs,
    List<PersonalDataAccountingEntry> AccountingEntries,
    List<PersonalDataAccountingProposal> AccountingProposals,
    List<PersonalDataInvoice> Invoices,
    List<PersonalDataExpenseClaim> ExpenseClaims,
    List<PersonalDataDonationCertificate> DonationCertificates,
    List<PersonalDataPermissionGrant> PermissionGrants,
    List<PersonalDataSupportRequest> SupportRequests,
    List<PersonalDataTeam> Teams,
    List<PersonalDataPlayRequest> PlayRequests,
    List<PersonalDataPlayerGroup> PlayerGroups,
    List<PersonalDataFamily> Families);

/// <summary>A team (Mannschaft) of a season the user plays in.</summary>
public record PersonalDataTeam(string Club, string Team, Bookennis.Domain.Courts.Sport Sport, DateOnly SeasonFrom, DateOnly SeasonTo, bool IsCaptain);

/// <summary>A search for players the user made (<c>IsRequester</c>) or was asked to join (<c>Answer</c>: the own answer).</summary>
public record PersonalDataPlayRequest(string Club, DateTimeOffset From, DateTimeOffset To, string PlayMode, string? Comment,
    Bookennis.Domain.PlayRequests.PlayRequestStatus Status, bool IsRequester, string Requester, Bookennis.Domain.PlayRequests.PlayRequestInviteeStatus? Answer,
    DateTimeOffset? AnsweredAt, DateTimeOffset CreatedAt);

/// <summary>A group of players the user keeps to ask them together.</summary>
public record PersonalDataPlayerGroup(string Club, string Name, List<string> Players);

/// <summary>A family of a club the user is a parent (<c>IsParent</c>) or a child of, with its other members.</summary>
public record PersonalDataFamily(string Club, bool IsParent, List<PersonalDataFamilyMember> Members);

public record PersonalDataFamilyMember(string Name, bool IsParent);

/// <summary>A message to the support of the platform, with the page and the browser sent along.</summary>
public record PersonalDataSupportRequest(int Number, string Club, DateTime SentAt, Bookennis.Domain.Support.SupportRequestType Type, string Subject, string Message,
    string? Page, string? Browser, DateTime? DoneAt);

/// <summary>An extra permission (or a taken one) an admin gave the member, see <c>PermissionGrant</c>.</summary>
public record PersonalDataPermissionGrant(string Club, Bookennis.Domain.Permissions.Permission Permission, Bookennis.Domain.Permissions.PermissionResourceType? ResourceType, int? ResourceId, Bookennis.Domain.Permissions.PermissionEffect Effect, string? Note, DateTime GrantedAt);

public record PersonalDataAccountingProposal(string Club, DateOnly Date, string Text, string? Counterparty, decimal Amount, Bookennis.Domain.Accounting.AccountingProposalStatus Status);

public record PersonalDataInvoice(string Club, string? Number, DateOnly Date, DateOnly DueDate, string Name, string? Address, string? Email, string? Subject, decimal Total,
    Bookennis.Domain.Accounting.InvoiceStatus Status, DateOnly? PaidDate, List<PersonalDataInvoiceLine> Lines);

/// <summary>A receipt the user sent to the treasurer.</summary>
public record PersonalDataExpenseClaim(string Club, DateOnly Date, string Purpose, decimal Amount, Bookennis.Domain.Accounting.ExpensePaidBy PaidBy, string? Iban,
    Bookennis.Domain.Accounting.ExpenseClaimStatus Status, string? Note, DateTimeOffset SentAt, List<string> Files);

public record PersonalDataDonationCertificate(string Club, int Year, int Number, string Name, string Address, decimal Amount, DateOnly DonationDate, DateTimeOffset IssuedAt, DateTimeOffset? CancelledAt);

public record PersonalDataInvoiceLine(string Text, decimal Quantity, decimal UnitPrice);

public record PersonalDataAccount(
    string FirstName,
    string LastName,
    string? Email,
    DateOnly Birthday,
    Gender Gender,
    Language Language,
    string? Street,
    string? ZipCode,
    string? City,
    Country Country,
    bool EmailConfirmed,
    bool HasProfilePicture,
    DateTimeOffset? PrivacyPolicyAcceptedAt,
    DateTimeOffset? WhatsNewSeenAt);

public record PersonalDataMembership(string Club, MemberType MemberType, MemberRole[] Roles, List<PersonalDataSeason> Seasons, MyClubCard[] PinnedCards);

public record PersonalDataSeason(DateOnly From, DateOnly To, bool LeaderboardOptOut);

public record PersonalDataBooking(DateTimeOffset From, DateTimeOffset To, string Club, string Court, string PlayMode, List<string> CoPlayers, string? Comment);

public record PersonalDataEventRegistration(
    string Club,
    string Event,
    DateOnly Date,
    int HeadCount,
    string? Comment,
    DateTimeOffset RegisteredAt,
    List<PersonalDataEventAnswer> Answers);

public record PersonalDataEventAnswer(string Question, string Option, int Quantity);

public record PersonalDataBadge(string Club, string Name, DateTimeOffset AwardedAt);

public record PersonalDataCourtPurchase(
    string Club,
    string Court,
    DateTimeOffset From,
    DateTimeOffset To,
    decimal Price,
    decimal PaidOnline,
    string Currency,
    bool CreditUsed,
    Bookennis.Domain.CourtSales.CourtPurchaseStatus Status,
    Bookennis.Domain.CourtSales.CourtPurchasePaymentMethod? PaymentMethod,
    DateTime BoughtAt,
    DateTimeOffset? PaidAt);

public record PersonalDataBookingCredit(string Club, int Count, Bookennis.Domain.CourtSales.BookingCreditReason Reason, string? Note, DateTime GrantedAt);

/// <summary>A tab of the clubhouse host: what the user ate and drank there and how it was paid.</summary>
public record PersonalDataClubhouseTab(
    string Club,
    DateTimeOffset OpenedAt,
    Bookennis.Domain.Clubhouse.ClubhouseTabStatus Status,
    Bookennis.Domain.Clubhouse.ClubhousePaymentMethod? PaymentMethod,
    DateTimeOffset? PaidAt,
    string Currency,
    List<PersonalDataClubhouseTabLine> Items);

/// <summary>An entry of the club's books that names the user as who paid or was paid (e.g. a membership fee or an expense paid back).</summary>
public record PersonalDataAccountingEntry(string Club, DateOnly Date, string Text, string? Counterparty, Bookennis.Domain.Accounting.AccountingEntryStatus Status, List<PersonalDataAccountingLine> Lines);

public record PersonalDataAccountingLine(string Category, decimal Amount);

public record PersonalDataClubhouseTabLine(string Name, int Quantity, decimal UnitPrice, DateTimeOffset AddedAt);

public record PersonalDataSubscriptionPlan(string Name, DateOnly From, DateOnly To, List<PersonalDataPlanParticipant> Participants);

public record PersonalDataPlanParticipant(string Name, int Percentage);

public record PersonalDataChild(string FirstName, string LastName, DateOnly Birthday, Gender Gender);

/// <summary>A device registered for push notifications, identified by the push service it is reached through.</summary>
public record PersonalDataPushDevice(string PushService, DateTime RegisteredAt);

/// <summary>The channels the user chose for a type of notification. Types that are missing use the defaults.</summary>
public record PersonalDataNotificationPreference(NotificationType Type, bool Push, bool Email);

/// <summary>A membership fee of a season the user paid (<c>IsPayer</c>) or is covered by (<c>IsCovered</c>).</summary>
public record PersonalDataMembershipOrder(
    string Club,
    string Plan,
    DateOnly SeasonFrom,
    DateOnly SeasonTo,
    decimal Amount,
    string Currency,
    MembershipOrderStatus Status,
    MembershipPaymentMethod? PaymentMethod,
    bool IsPayer,
    bool IsCovered,
    DateTime OrderedAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? PaidAt);
