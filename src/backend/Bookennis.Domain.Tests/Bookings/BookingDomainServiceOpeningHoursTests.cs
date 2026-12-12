using System.Drawing;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Bookings;

/// <summary>
/// Opening hours and prime time can end at midnight (<see cref="TimeOnlyInterval.EndOfDay"/>, 00:00), and a booking lies within one local day:
/// it can't run past midnight or over several days to get around the opening hours.
/// </summary>
public class BookingDomainServiceOpeningHoursTests
{
    private static readonly TimeZoneInfo Vienna = ClubTimeZone.Default;
    private static readonly TimeOnlyInterval UntilMidnight = new(new TimeOnly(7, 0), TimeOnlyInterval.EndOfDay);
    private static readonly TimeOnlyInterval UntilTen = new(new TimeOnly(7, 0), new TimeOnly(22, 0));

    [Fact]
    public void OpenUntilMidnight_EveningBooking_IsInsideTheOpeningHours()
    {
        var act = () => Book(UntilMidnight, At(NextMonday(), 20, 0, 21, 0));

        act.Should().NotThrow();
    }

    [Fact]
    public void OpenUntilMidnight_BookingEndingAtMidnight_IsInsideTheOpeningHours()
    {
        var day = NextMonday();
        var from = ClubTimeZone.At(day, new TimeOnly(23, 0), Vienna);
        var to = ClubTimeZone.At(day.AddDays(1), TimeOnly.MinValue, Vienna);

        var act = () => Book(UntilMidnight, new DateTimeOffsetInterval(from, to));

        act.Should().NotThrow();
    }

    [Fact]
    public void OpenUntilMidnight_BookingPastMidnight_IsOutsideTheOpeningHours()
    {
        var day = NextMonday();
        var from = ClubTimeZone.At(day, new TimeOnly(23, 0), Vienna);
        var to = ClubTimeZone.At(day.AddDays(1), new TimeOnly(1, 0), Vienna);

        var act = () => Book(UntilMidnight, new DateTimeOffsetInterval(from, to));

        act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.OutsideClubOpeningHours));
    }

    [Fact]
    public void BookingFromTheEveningIntoTheNextDay_IsOutsideTheOpeningHours()
    {
        // 21:00 is after opening and 08:00 of the next day is before closing: the times alone look fine
        var day = NextMonday();
        var from = ClubTimeZone.At(day, new TimeOnly(21, 0), Vienna);
        var to = ClubTimeZone.At(day.AddDays(1), new TimeOnly(8, 0), Vienna);

        var act = () => Book(UntilTen, new DateTimeOffsetInterval(from, to));

        act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.OutsideClubOpeningHours));
    }

    [Fact]
    public void BookingOverSeveralDays_IsOutsideTheOpeningHours()
    {
        var day = NextMonday();
        var from = ClubTimeZone.At(day, new TimeOnly(8, 0), Vienna);
        var to = ClubTimeZone.At(day.AddDays(6), new TimeOnly(20, 0), Vienna);

        var act = () => Book(UntilTen, new DateTimeOffsetInterval(from, to));

        act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.OutsideClubOpeningHours));
    }

    [Fact]
    public void BookingUntilClosing_IsInsideTheOpeningHours()
    {
        var act = () => Book(UntilTen, At(NextMonday(), 21, 0, 22, 0));

        act.Should().NotThrow();
    }

    [Fact]
    public void PrimeTimeUntilMidnight_OnlyChildrenInTheLateEvening_AreRejected()
    {
        var primeTime = new PrimeTimeSettings(true, new TimeOnlyInterval(new TimeOnly(20, 0), TimeOnlyInterval.EndOfDay),
            [NextMonday().DayOfWeek], restrictChildren: true, restrictGuests: false, childAgeThreshold: 18);

        var act = () => Book(UntilMidnight, At(NextMonday(), 21, 0, 22, 0), primeTime, isChild: true);

        act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.ChildMembersAreNotAllowedToPlayWithinPrimeTime));
    }

    [Fact]
    public void PrimeTimeUntilMidnight_ChildrenBeforePrimeTime_MayPlay()
    {
        var primeTime = new PrimeTimeSettings(true, new TimeOnlyInterval(new TimeOnly(20, 0), TimeOnlyInterval.EndOfDay),
            [NextMonday().DayOfWeek], restrictChildren: true, restrictGuests: false, childAgeThreshold: 18);

        var act = () => Book(UntilMidnight, At(NextMonday(), 18, 0, 20, 0), primeTime, isChild: true);

        act.Should().NotThrow();
    }

    private static void Book(TimeOnlyInterval openingHours, DateTimeOffsetInterval interval, PrimeTimeSettings? primeTime = null, bool isChild = false)
        => new BookingDomainService().BookCourt(Context(openingHours, primeTime, isChild), interval, Vienna.Id, null);

    private static DateOnly NextMonday()
    {
        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);
        while (date.DayOfWeek != DayOfWeek.Monday)
            date = date.AddDays(1);
        return date;
    }

    private static DateTimeOffsetInterval At(DateOnly date, int fromHour, int fromMinute, int toHour, int toMinute)
        => new(ClubTimeZone.At(date, new TimeOnly(fromHour, fromMinute), Vienna), ClubTimeZone.At(date, new TimeOnly(toHour, toMinute), Vienna));

    private static BookingDomainService.Context Context(TimeOnlyInterval openingHours, PrimeTimeSettings? primeTime, bool isChild)
    {
        var club = new Club("Club", UntilTen, new TimeOnlyInterval(new TimeOnly(18, 0), new TimeOnly(20, 0)), []);
        var playMode = club.AddPlayMode(new Club.PlayModeDto([MemberRole.User], Color.Gray, null, false, "Singles", null, false, false));

        var court = new Court(1, "Court 1", "C1");
        typeof(Base.DomainEntity).GetProperty(nameof(court.Id))!.SetValue(court, 5);

        var player = new ClubMember(70, 1, [MemberRole.User]);
        typeof(Base.DomainEntity).GetProperty(nameof(player.Id))!.SetValue(player, 7);

        return new BookingDomainService.Context
        {
            ClubId = 1,
            Court = court,
            OpeningHours = openingHours,
            TimeZone = Vienna,
            PrimeTimeSettings = primeTime ?? new PrimeTimeSettings(false, new TimeOnlyInterval(new TimeOnly(18, 0), new TimeOnly(20, 0)), [],
                restrictChildren: false, restrictGuests: false, childAgeThreshold: 18),
            BookingMemberRole = [MemberRole.User],
            Participants =
            [
                new BookingDomainService.Context.PlayerContext
                {
                    Member = player,
                    FullName = "Player",
                    IsChild = isChild,
                    UpcomingBookingsCount = 0,
                    ActiveBookingsAtTimeOfReservation = 0,
                    BookingsOnThatDay = 0,
                    IsAllowedInCurrentSeason = true,
                    IsAtpParticipant = false,
                    PlayModeBookingsInSeasonCount = 0,
                },
            ],
            IntersectingBookings = [],
            PlayMode = playMode,
            BookingGracePeriodInMinutes = null,
            ActiveSeasonId = 1,
        };
    }
}
