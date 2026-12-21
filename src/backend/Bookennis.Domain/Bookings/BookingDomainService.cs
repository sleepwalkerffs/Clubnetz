using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global;
using Bookennis.Global.Intervals;

namespace Bookennis.Domain.Bookings;

public interface IBookingDomainService
{
    public Booking BookCourt(BookingDomainService.Context context, DateTimeOffsetInterval offsetInterval, string timeZoneInfoId, string? comment);
    public void EditBooking(BookingDomainService.Context context, Booking existingBooking, DateTimeOffsetInterval offsetInterval, string timeZoneInfoId, string? comment);
}

public class BookingDomainService : IBookingDomainService
{
    private const int SpontaneousBookingInAdvance = 30;

    public enum ErrorCode
    {
        InvalidAmountOfPlayers = 0,
        CourtInactive = 1,
        CourtOccupied = 2,
        InvalidTime = 3,
        OutsideClubOpeningHours = 4,
        BookingInThePast = 5,
        MaximumReservationsReached = 6,
        PlayerIsNotAllwedToPlay = 7,
        ChildMembersAreNotAllowedToPlayWithinPrimeTime = 8,
        PlayerHasActiveBookingAtBookedInterval = 9,
        CannotBookInAdvanceTwice = 10,

        // 11-13 were the rules of the removed guest system (CannotBookWithGuestMembers, CannotBookInAdvanceAsGuest,
        // CannotBookWithinPrimeTimeAsGuest). The numbers are not used again.
        NoActiveSeasonForClub = 14,
        MemberNotAllowedInSeason = 15,
        MaxBookingsPerSeasonReached = 16,
        CourtBlocked = 17,

        /// <summary>The club does not sell slots in prime time (<see cref="PrimeTimeSettings.RestrictGuests"/>).</summary>
        CannotBuyWithinPrimeTime = 18,

        /// <summary>The play mode is limited to other courts (<see cref="PlayMode.CourtIds"/>).</summary>
        PlayModeNotAllowedOnCourt = 19,

        /// <summary>The player is enrolled in the season, but not for the sport of the court (<see cref="MemberSeason.Sports"/>).</summary>
        PlayerNotEnrolledForSport = 20,
    }

    public Booking BookCourt(Context context, DateTimeOffsetInterval offsetInterval, string timeZoneInfoId, string? comment)
    {
        ValidateBooking(context, offsetInterval, comment);
        return new Booking(context.ClubId, context.Court.Id, context.PlayMode.Id, offsetInterval, timeZoneInfoId, context.Participants.ConvertAll(p => p.Member.Id), comment);
    }

    public void EditBooking(Context context, Booking existingBooking, DateTimeOffsetInterval offsetInterval, string timeZoneInfoId, string? comment)
    {
        ValidateBooking(context, offsetInterval, comment);
        existingBooking.Update(context.Court.Id, context.PlayMode.Id, offsetInterval, timeZoneInfoId, context.Participants.ConvertAll(p => p.Member.Id), comment);
    }

    private static void ValidateBooking(Context context, DateTimeOffsetInterval offsetInterval, string? comment)
    {
        var spontaneousBookingInterval = new DateTimeOffsetInterval(DateTimeOffset.UtcNow.AddMinutes((-context.BookingGracePeriodInMinutes) ?? 0), DateTimeOffset.UtcNow.AddMinutes(SpontaneousBookingInAdvance));
        bool isSpontaneousBooking = spontaneousBookingInterval.Contains(offsetInterval.From);

        if (!context.SkipPastBookingValidation && offsetInterval.From < DateTimeOffset.UtcNow.AddMinutes((-context.BookingGracePeriodInMinutes) ?? 0))
            throw new PreconditionException(ErrorCode.BookingInThePast, "Cannot book in the past");

        if (offsetInterval.From >= offsetInterval.To)
            throw new PreconditionException(ErrorCode.InvalidTime, "Cannot play this amount of time");

        // The play mode is limited to some courts: this holds for everyone, also for staff and overbooking play modes
        if (!context.PlayMode.IsAllowedOnCourt(context.Court.Id))
            throw new PreconditionException(ErrorCode.PlayModeNotAllowedOnCourt, [context.PlayMode.Name, context.Court.Name], $"{context.PlayMode.Name} cannot be played on {context.Court.Name}");

        // Opening hours and prime time are wall-clock times of the club, so the booking is compared in the club's local time
        var localFrom = ClubTimeZone.ToLocal(offsetInterval.From, context.TimeZone);
        var localTo = ClubTimeZone.ToLocal(offsetInterval.To, context.TimeZone);

        // A booking lies within one local day: it may end at midnight (24:00), but not later, and the opening hours may end at midnight too
        var localEnd = DateOnly.FromDateTime(localTo) == DateOnly.FromDateTime(localFrom)
            ? localTo.TimeOfDay
            : localTo == localFrom.Date.AddDays(1) ? TimeSpan.FromHours(24) : TimeSpan.MaxValue;

        if (localFrom.TimeOfDay < context.OpeningHours.From.ToTimeSpan() || localEnd > context.OpeningHours.End())
        {
            var formatTime = context.FormatTime ?? (time => $"{time}");
            throw new PreconditionException(ErrorCode.OutsideClubOpeningHours,
                [formatTime(context.OpeningHours.From), formatTime(context.OpeningHours.To)],
                $"Cannot play outside the club opening hours from {context.OpeningHours.From} to {context.OpeningHours.To}");
        }

        var isWithinPrimeTime = context.PrimeTimeSettings.IsPrimeTimeActiveOn(localFrom.DayOfWeek)
            && TimeOnlyIntervalExtensions.TryCreateTimeOnlyInterval(TimeOnly.FromDateTime(localFrom), TimeOnly.FromDateTime(localTo), out var timeOnlybookingInterval)
            && context.PrimeTimeSettings.PrimeTimeHours.Intersects(timeOnlybookingInterval);

        if (isWithinPrimeTime
            && context.PrimeTimeSettings.RestrictChildren
            && context.Participants.All(i => i.IsChild) && context.Participants.Count != 0)
        {
            throw new PreconditionException(ErrorCode.ChildMembersAreNotAllowedToPlayWithinPrimeTime, "If only children play they cannot play during prime time");
        }

        // Bought slots: prime time can be closed for them (the setting of the former guests)
        if (context.IsPurchase && isWithinPrimeTime && context.PrimeTimeSettings.RestrictGuests)
            throw new PreconditionException(ErrorCode.CannotBuyWithinPrimeTime, "Slots can't be bought during prime time hours");

        // A buyer is not enrolled in the active season and needs none: the purchase is the right to play
        if (!context.IsPurchase && context.Participants.Any(p => p.Member.MemberType == MemberType.ClubMember) && context.ActiveSeasonId is null)
            throw new PreconditionException(ErrorCode.NoActiveSeasonForClub, "No active season for the club");

        foreach (var participant in context.Participants)
        {
            if (!context.IsPurchase && !participant.Member.CanParticipate && !participant.IsAtpParticipant && !participant.IsAllowedInCurrentSeason)
                throw new PreconditionException(ErrorCode.PlayerIsNotAllwedToPlay, [participant.FullName], $"User {participant.FullName} is not allowed to play");

            // Enrolled, but for other sports: the membership of a club with tennis and padel courts is sold per sport
            if (!context.IsPurchase && !participant.Member.CanParticipate && !participant.IsAtpParticipant && !Sports.Covers(participant.EnrolledSports, context.Court.Sport))
                throw new PreconditionException(ErrorCode.PlayerNotEnrolledForSport, [participant.FullName, context.Court.Sport.ToString()], $"User {participant.FullName} is not enrolled for {context.Court.Sport}");

            if (!context.IsTeamBooking && participant.ActiveBookingsAtTimeOfReservation > 0 && context.PlayMode.IsChargingBookingSubscription)
                throw new PreconditionException(ErrorCode.PlayerHasActiveBookingAtBookedInterval, [participant.FullName], $"User {participant.FullName} has already an booked at that time");

            if (!context.IsTeamBooking && !isSpontaneousBooking && participant.BookingsOnThatDay > 0 && context.PlayMode.IsChargingBookingSubscription)
                throw new PreconditionException(ErrorCode.CannotBookInAdvanceTwice, [participant.FullName], $"User {participant.FullName} cannot book twice in advance on a day");

            if (!context.IsTeamBooking && !isSpontaneousBooking && context.PlayMode.IsChargingBookingSubscription && participant.UpcomingBookingsCount >= BookingsPerWeekLimit(participant.Member, context.ClubBookingsPerWeek))
                throw new PreconditionException(ErrorCode.MaximumReservationsReached, [participant.FullName], $"User {participant.FullName} has reached the maximum amount of reservations");

            if (!context.IsTeamBooking && context.PlayMode.MaxBookingsPerSeason is not null && participant.PlayModeBookingsInSeasonCount >= context.PlayMode.MaxBookingsPerSeason.Value)
                throw new PreconditionException(ErrorCode.MaxBookingsPerSeasonReached, [participant.FullName, context.PlayMode.Name], $"User {participant.FullName} has reached the maximum bookings per season for {context.PlayMode.Name}");
        }

        if (context.Court.IsInactive(offsetInterval))
            throw new PreconditionException(ErrorCode.CourtInactive, "Court is inactive during booked time");

        if (context.CourtBlockingTitles.Count > 0)
            throw new PreconditionException(ErrorCode.CourtBlocked, [string.Join(", ", context.CourtBlockingTitles)], "Court is blocked during booked time");

        if (!context.IsPurchase && !context.IsTeamBooking && context.PlayMode.FixedPlayerCount is not null && context.PlayMode.FixedPlayerCount != context.Participants.Count)
        {
            throw new PreconditionException(ErrorCode.InvalidAmountOfPlayers, [context.PlayMode.Name, context.PlayMode.FixedPlayerCount.Value.ToString()],
                $"{context.PlayMode.Name} requires {context.PlayMode.FixedPlayerCount} players");
        }

        var duration = offsetInterval.To - offsetInterval.From;
        // A team match lasts as long as the sports director planned it, whatever the length of the play mode it books with
        if (context.PlayMode.FixedDuration is not null && context.PlayMode.FixedDuration != duration && !context.IsTeamMatch)
            throw new PreconditionException(ErrorCode.InvalidTime, [context.PlayMode.Name, duration.TotalHours.ToString()], $"Cannot play {context.PlayMode.Name} for {duration.TotalHours} hours");

        // A team match replaces what is on its courts (the sports director confirmed it, the players are told)
        if (context.IntersectingBookings.Count > 0 && !context.PlayMode.CanOverbook && !context.IsTeamMatch)
            throw new PreconditionException(ErrorCode.CourtOccupied, "Court is already occupied during booked time");

        if (!context.PlayMode.CommentAllowed && comment.CleanNullable() is not null)
            throw new InvalidOperationException("Play mode does not allow comments");
    }

    /// <summary>The member's own bookings per week, or the club's when the member has none; never more than the club's.</summary>
    public static int? BookingsPerWeekLimit(Member member, int? clubBookingsPerWeek)
        => (member.BookingsPerWeek, clubBookingsPerWeek) switch
        {
            ({ } own, { } club) => Math.Min(own, club),
            ({ } own, null) => own,
            (null, var club) => club,
        };

    public record Context
    {
        public required int ClubId { get; init; }
        public required Court Court { get; init; }
        public required TimeOnlyInterval OpeningHours { get; init; }

        /// <summary>The club's time zone (<see cref="Club.TimeZone"/>): opening hours and prime time are wall-clock times of it.</summary>
        public required TimeZoneInfo TimeZone { get; init; }

        /// <summary>Writes a time of the club in an error ("18:00", "6:00 PM" in the United States); the current culture when not given.</summary>
        public Func<TimeOnly, string>? FormatTime { get; init; }
        public required PrimeTimeSettings PrimeTimeSettings { get; init; }
        public required MemberRole[] BookingMemberRole { get; init; }
        public required List<PlayerContext> Participants { get; init; }
        public required List<Booking> IntersectingBookings { get; init; }
        public required PlayMode PlayMode { get; init; }
        public required int? BookingGracePeriodInMinutes { get; init; }
        public required int? ActiveSeasonId { get; init; }
        public bool SkipPastBookingValidation { get; init; }

        /// <summary>
        /// The booking of a bought slot (court sales): the buyer plays without being enrolled in the active season, the play mode's
        /// number of players is not enforced (the buyer is the only player) and prime time may be closed for bought slots.
        /// Opening hours, inactive or blocked courts, overlaps and the grace period apply as for every booking.
        /// </summary>
        public bool IsPurchase { get; init; }

        /// <summary>
        /// A team practice (<c>Booking.TeamId</c>): it is booked within the team's practice time, so the limits of the players
        /// (bookings per week and day, same time, per season) and a fixed player count don't apply. Court, opening hours and blockings do.
        /// </summary>
        public bool IsTeamPractice { get; init; }

        /// <summary>
        /// A court of a team match (<c>Booking.TeamMatchId</c>): like a practice the limits of the players and a fixed player count don't apply,
        /// and it may be booked over other bookings whatever the play mode (the sports director confirmed deleting them). Court, opening hours
        /// and blockings apply.
        /// </summary>
        public bool IsTeamMatch { get; init; }

        /// <summary>A practice or a match of a team: the limits of the players don't apply.</summary>
        public bool IsTeamBooking => IsTeamPractice || IsTeamMatch;

        /// <summary>
        /// Bookings per week of the club (<see cref="Club.ConcurrentAllowedBookings"/>): the limit of members without an own value
        /// and the upper bound of the own values. <c>null</c>: only the members' own values apply.
        /// </summary>
        public int? ClubBookingsPerWeek { get; init; }

        /// <summary>Titles of the court blockings that intersect the booked time.</summary>
        public IReadOnlyList<string> CourtBlockingTitles { get; init; } = [];

        public record PlayerContext
        {
            public required Member Member { get; init; }
            public required string FullName { get; init; }
            public required bool IsChild { get; init; }
            public required int UpcomingBookingsCount { get; init; }
            public required int ActiveBookingsAtTimeOfReservation { get; init; }
            public required int BookingsOnThatDay { get; init; }
            public required bool IsAllowedInCurrentSeason { get; init; }

            /// <summary>The sports of the player's enrollment in the active season; empty = every sport (also when not enrolled, see <see cref="IsAllowedInCurrentSeason"/>).</summary>
            public IReadOnlyCollection<Sport> EnrolledSports { get; init; } = [];
            public required bool IsAtpParticipant { get; init; }
            public required int PlayModeBookingsInSeasonCount { get; init; }
        }
    }
}