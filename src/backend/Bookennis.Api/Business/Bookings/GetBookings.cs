using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Booking;
using Bookennis.Shared.Controller.Booking.Shared;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

/// <summary>
/// The bookings of the calendar. <see cref="AnonymousViewerUserId"/>: the caller is not an active member; bookings they and their
/// children don't play in are anonymized (<see cref="BookingAnonymizer"/>).
/// </summary>
public record GetBookings(DateOnly DayFrom, DateOnly DayTo, int? AnonymousViewerUserId = null) : ICommand<GetBookingsResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetBookings, GetBookingsResult>
    {
        public async Task<GetBookingsResult> Handle(GetBookings request, CancellationToken cancellationToken)
        {
            var currentClub = await context.Clubs.SingleRequiredAsync(cancellationToken);

            // The days are local days of the club (an evening booking in New York starts on the next UTC day)
            var region = ClubRegion.Of(currentClub);
            var fromUtc = region.StartOfDay(request.DayFrom).ToUniversalTime();
            var toUtc = region.StartOfDay(request.DayTo.AddDays(1)).ToUniversalTime();
            var bookings = await (
                from booking in context.Bookings
                join playMode in context.PlayModes on booking.PlayModeId equals playMode.Id

                let users = (
                    from bookingEntryPlayer in context.BookingPlayers
                    join member in context.Set<Member>().IgnoreQueryFilters() on bookingEntryPlayer.MemberId equals member.Id
                    join user in context.Users on member.UserId equals user.Id
                    join club in context.Set<Club>().IgnoreQueryFilters() on member.ClubId equals club.Id
                    where bookingEntryPlayer.BookingEntryId == booking.Id
                    select new { member.Id, user.FirstName, user.LastName, UserId = user.Id, member.MemberType, IsAtpPlayer = club.IsAtpClub && member.ClubId != currentClub.Id, HasProfilePicture = context.UserProfilePictures.Any(p => p.UserId == user.Id) }
                ).ToList()

                // IgnoreQueryFilters (needed for players of other clubs) switches the tenant filter off for the whole query, so the club is checked here
                where booking.ClubId == currentClub.Id
                   && fromUtc <= booking.Interval.From && booking.Interval.From < toUtc
                select new { Booking = booking, Users = users, PlayMode = playMode, IsBought = context.CourtPurchases.Any(p => p.BookingId == booking.Id), TeamName = context.Teams.Where(t => t.Id == booking.TeamId).Select(t => t.Name).FirstOrDefault(), TeamMatchOpponent = context.TeamMatches.Where(m => m.Id == booking.TeamMatchId).Select(m => m.Opponent).FirstOrDefault() }
            ).ToListAsync(cancellationToken);

            var allMemberIds = bookings.SelectMany(b => b.Users.Select(u => u.Id)).Distinct().ToList();

            // Badges are the module Statistics: without it the players show no badge (its image would be refused anyway)
            var showBadges = (await context.GetActiveClubModules(currentClub.Id, cancellationToken)).Contains(ClubModule.Statistics);
            var displayBadgeByMember = await (
                from settings in context.MemberBadgeSettings
                join mb in context.MemberBadges on settings.DisplayBadgeId equals mb.Id
                join bt in context.BadgeTiers on mb.BadgeTierId equals bt.Id
                where showBadges && allMemberIds.Contains(settings.MemberId)
                select new { settings.MemberId, TierId = bt.Id, bt.ClubId, bt.Level, HasImage = context.BadgeTierImages.Any(i => i.BadgeTierId == bt.Id) }
            ).ToDictionaryAsync(x => x.MemberId, cancellationToken);

            var visibleMemberIds = request.AnonymousViewerUserId is { } viewerUserId
                ? await BookingAnonymizer.VisibleMemberIds(context, currentClub.Id, viewerUserId, cancellationToken)
                : null;

            var result = new GetBookingsResult(
                bookings.ConvertAll(
                    booking =>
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
                                AllowRecurring = booking.PlayMode.AllowRecurring,
                            },
                            booking.Booking.Comment,
                            booking.Booking.RecurringBookingSeriesId,
                            booking.Booking.IsExcludedFromSeries,
                            IsBought: booking.IsBought,
                            TeamId: booking.Booking.TeamId,
                            TeamName: booking.TeamName,
                            TeamMatchId: booking.Booking.TeamMatchId,
                            TeamMatchOpponent: booking.TeamMatchOpponent
                        )
                )
            );

            return visibleMemberIds is null
                ? result
                : new GetBookingsResult(result.Bookings.ConvertAll(b => BookingAnonymizer.Anonymize(b, visibleMemberIds)));
        }
    }
}
