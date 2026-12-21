using Bookennis.Api.Business.Billing;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Booking.Shared;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

/// <summary>A booking. <see cref="AnonymousViewerUserId"/>: see <see cref="GetBookings"/>.</summary>
public record GetBooking(int Id, int? AnonymousViewerUserId = null) : IQuery<BookingResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetBooking, BookingResult>
    {
        public async Task<BookingResult> Handle(GetBooking request, CancellationToken cancellationToken)
        {
            var currentClub = await context.Clubs.SingleRequiredAsync(cancellationToken);

            var booking = await (
               from bookingEntry in context.Bookings
               join playMode in context.PlayModes on bookingEntry.PlayModeId equals playMode.Id

               let users = (from bookingEntryPlayer in context.BookingPlayers
                            join member in context.Set<Member>().IgnoreQueryFilters() on bookingEntryPlayer.MemberId equals member.Id
                            join user in context.Users on member.UserId equals user.Id
                            join club in context.Set<Club>().IgnoreQueryFilters() on member.ClubId equals club.Id
                            where bookingEntryPlayer.BookingEntryId == bookingEntry.Id
                            select new { member.Id, user.FirstName, user.LastName, UserId = user.Id, member.MemberType, IsAtpPlayer = club.IsAtpClub && member.ClubId != currentClub.Id, HasProfilePicture = context.UserProfilePictures.Any(p => p.UserId == user.Id) }
                           ).ToList()

               // IgnoreQueryFilters (needed for players of other clubs) switches the tenant filter off for the whole query, so the club is checked here
               where bookingEntry.Id == request.Id && bookingEntry.ClubId == currentClub.Id
               select new { Booking = bookingEntry, Users = users, PlayMode = playMode, IsBought = context.CourtPurchases.Any(p => p.BookingId == bookingEntry.Id), TeamName = context.Teams.Where(t => t.Id == bookingEntry.TeamId).Select(t => t.Name).FirstOrDefault(), TeamMatchOpponent = context.TeamMatches.Where(m => m.Id == bookingEntry.TeamMatchId).Select(m => m.Opponent).FirstOrDefault() }
           ).SingleRequiredAsync(cancellationToken);

            var allMemberIds = booking.Users.Select(u => u.Id).ToList();

            // Badges are the module Statistics: without it the players show no badge (its image would be refused anyway)
            var showBadges = (await context.GetActiveClubModules(currentClub.Id, cancellationToken)).Contains(ClubModule.Statistics);
            var displayBadgeByMember = await (
                from settings in context.MemberBadgeSettings
                join mb in context.MemberBadges on settings.DisplayBadgeId equals mb.Id
                join bt in context.BadgeTiers on mb.BadgeTierId equals bt.Id
                where showBadges && allMemberIds.Contains(settings.MemberId)
                select new { settings.MemberId, TierId = bt.Id, bt.ClubId, bt.Level, HasImage = context.BadgeTierImages.Any(i => i.BadgeTierId == bt.Id) }
            ).ToDictionaryAsync(x => x.MemberId, cancellationToken);

            var result =
                new BookingResult(
                    booking.Booking.Id,
                    booking.Users.Select(player =>
                    {
                        displayBadgeByMember.TryGetValue(player.Id, out var badge);
                        var badgeImageUrl = badge is { HasImage: true } ? $"/api/Clubs/{badge.ClubId}/BadgeTiers/{badge.TierId}/image" : null;
                        return new PlayerResult(player.Id, player.FirstName, player.LastName, player.MemberType == MemberType.GuestMember, player.IsAtpPlayer, player.UserId, player.HasProfilePicture ? $"/api/Profile/picture/{player.UserId}" : null, badgeImageUrl, badge?.Level);
                    }).ToList() ?? [],
                    booking.Booking.CourtId,
                    booking.Booking.Interval,
                    new PlayModeDto
                    {
                        Id = booking.PlayMode.Id,
                        AllowedRoles = booking.PlayMode.AllowedRoles.Select(x => (Bookennis.Shared.Controller.Shared.MemberRole)x).ToList(),
                        FixedDuration = booking.PlayMode.FixedDuration,
                        FixedPlayerCount = booking.PlayMode.FixedPlayerCount,
                        IsChargingBookingSubscription = booking.PlayMode.IsChargingBookingSubscription,
                        CountsInStatistics = booking.PlayMode.CountsInStatistics,
                        CountsForRanking = booking.PlayMode.CountsForRanking,
                        Color = booking.PlayMode.Color.ToArgb(),
                        Name = booking.PlayMode.Name,
                        CanOverbook = booking.PlayMode.CanOverbook,
                        CommentAllowed = booking.PlayMode.CommentAllowed,
                        MaxBookingsPerSeason = booking.PlayMode.MaxBookingsPerSeason,
                        AllowRecurring = booking.PlayMode.AllowRecurring
                    },
                    booking.Booking.Comment,
                    booking.Booking.RecurringBookingSeriesId,
                    booking.Booking.IsExcludedFromSeries,
                            IsBought: booking.IsBought,
                            TeamId: booking.Booking.TeamId,
                            TeamName: booking.TeamName,
                            TeamMatchId: booking.Booking.TeamMatchId,
                            TeamMatchOpponent: booking.TeamMatchOpponent
                );

            if (request.AnonymousViewerUserId is not { } viewerUserId)
                return result;

            return BookingAnonymizer.Anonymize(result, await BookingAnonymizer.VisibleMemberIds(context, currentClub.Id, viewerUserId, cancellationToken));
        }
    }
}
