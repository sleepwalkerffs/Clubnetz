using Bookennis.Api.Business.Billing;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Booking.Shared;
using Bookennis.Shared.Controller.Members;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members;

/// <summary>The bookings of a member in a season. With <c>ViewerUserId</c> (a member viewer asking) the history of somebody else is the module Member management.</summary>
public record GetMemberBookingHistory(int MemberId, int SeasonId, int? ViewerUserId = null) : ICommand<GetMemberBookingHistoryResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMemberBookingHistory, GetMemberBookingHistoryResult>
    {
        public async Task<GetMemberBookingHistoryResult> Handle(GetMemberBookingHistory request, CancellationToken cancellationToken)
        {
            var currentClub = await context.Clubs.SingleRequiredAsync(cancellationToken);

            // A season of another club (e.g. left over in the app after switching clubs) is not found: 404, not 500
            var season = await context.Seasons.SingleRequiredAsync(s => s.Id == request.SeasonId, cancellationToken);

            var fromUtc = DateTime.SpecifyKind(season.Period.From.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
            var toUtc = DateTime.SpecifyKind(season.Period.To.ToDateTime(TimeOnly.MaxValue), DateTimeKind.Utc);

            var userId = await context.Set<Member>()
                .Where(m => m.Id == request.MemberId)
                .Select(m => m.UserId)
                .SingleRequiredAsync(cancellationToken);

            if (request.ViewerUserId is { } viewerUserId && viewerUserId != userId
                && !(await context.GetActiveClubModules(currentClub.Id, cancellationToken)).Contains(ClubModule.MemberManagement))
                throw new PreconditionException(BillingErrorCode.ClubModuleNotIncluded, [nameof(ClubModule.MemberManagement)], "The club has not booked the module MemberManagement.");

            var bookings = await (
                from booking in context.Bookings
                join playMode in context.PlayModes on booking.PlayModeId equals playMode.Id

                let users = (
                    from bp in context.BookingPlayers
                    join member in context.Set<Member>().IgnoreQueryFilters() on bp.MemberId equals member.Id
                    join user in context.Users on member.UserId equals user.Id
                    join club in context.Set<Club>().IgnoreQueryFilters() on member.ClubId equals club.Id
                    where bp.BookingEntryId == booking.Id
                    select new { member.Id, user.FirstName, user.LastName, member.MemberType, IsAtpPlayer = club.IsAtpClub && member.ClubId != currentClub.Id, UserId = user.Id, HasProfilePicture = context.UserProfilePictures.Any(p => p.UserId == user.Id) }
                ).ToList()

                // IgnoreQueryFilters (needed for players of other clubs) switches the tenant filter off for the whole query, so the club is checked here
                where booking.ClubId == currentClub.Id
                   && users.Any(u => u.UserId == userId)
                   && fromUtc <= booking.Interval.From && booking.Interval.From <= toUtc

                orderby booking.Interval.From descending
                select new { Booking = booking, Users = users, PlayMode = playMode }
            ).ToListAsync(cancellationToken);

            return new GetMemberBookingHistoryResult
            {
                Bookings = bookings.ConvertAll(booking =>
                    new BookingResult(
                        booking.Booking.Id,
                        booking.Users.Select(player => new PlayerResult(player.Id, player.FirstName, player.LastName, player.MemberType == MemberType.GuestMember, player.IsAtpPlayer, player.UserId, player.HasProfilePicture ? $"/api/Profile/picture/{player.UserId}" : null)).ToList(),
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
                        booking.Booking.IsExcludedFromSeries
                    )
                )
            };
        }
    }
}
