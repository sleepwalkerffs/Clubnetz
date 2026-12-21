using System.Runtime.ExceptionServices;
using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Business.Shared;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Teams;
using Fusonic.Extensions.Common.Entities;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Teams;

public enum TeamPracticeErrorCode
{
    /// <summary>The booking is not a practice of this team.</summary>
    NotAPracticeOfTeam = 0,

    /// <summary>The practice is over: members can't say "I'm in" anymore, the captain can correct the attendance for <see cref="TeamPracticeRules.AttendanceDays"/> days.</summary>
    TeamPracticeOver = 1,

    /// <summary>Only members of the team (or their parents for them) say "I'm in".</summary>
    NotInTeam = 2,

    /// <summary>A player of a practice must be an active member of the club.</summary>
    PracticePlayerNotActive = 3,

    TooManyPracticeDates = 4,

    /// <summary>The team already practices on this court at that time: a play mode that may overbook doesn't make it two practices on one court.</summary>
    TeamPracticeOverlaps = 5,

    /// <summary>No court was chosen for the practice.</summary>
    PracticeCourtRequired = 6,
}

public static class TeamPracticeRules
{
    /// <summary>Days after a practice in which the captain can still record who was there.</summary>
    public const int AttendanceDays = 7;

    /// <summary>The most dates one weekly practice series books at once.</summary>
    public const int MaxDates = 30;

    /// <summary>The minutes of team practice booked in the calendar week of the club that contains <paramref name="date"/>.</summary>
    public static async Task<int> MinutesInWeek(AppDbContext context, ClubRegion region, int teamId, DateOnly date, CancellationToken cancellationToken)
    {
        var weekStart = region.StartOfWeek(date);
        var from = region.StartOfDay(weekStart).ToUniversalTime();
        var to = region.StartOfDay(weekStart.AddDays(7)).ToUniversalTime();

        var practices = await context.Bookings
            .Where(b => b.TeamId == teamId && b.TeamMatchId == null && b.Interval.From >= from && b.Interval.From < to)
            .Select(b => new { b.Interval.From, b.Interval.To })
            .ToListAsync(cancellationToken);

        return practices.Sum(p => (int)(p.To - p.From).TotalMinutes);
    }

    /// <summary>Whether the time touches the prime time of the club (the same rule as the booking domain service).</summary>
    /// <remarks>A practice may end at midnight (00:00 of the next day): it then runs to the end of its day, not "until 00:00" (which would never intersect).</remarks>
    public static bool IntersectsPrimeTime(PrimeTimeSettings settings, DateTime localFrom, DateTime localTo)
        => settings.IsPrimeTimeActiveOn(localFrom.DayOfWeek)
           && TimeOnlyIntervalExtensions.TryCreateTimeOnlyInterval(
               TimeOnly.FromDateTime(localFrom),
               localTo.Date > localFrom.Date ? TimeOnly.MaxValue : TimeOnly.FromDateTime(localTo),
               out var interval)
           && settings.PrimeTimeHours.Intersects(interval);

    /// <summary>Loads a practice booking of the team, or throws.</summary>
    public static async Task<Booking> LoadPractice(AppDbContext context, int teamId, int bookingId, CancellationToken cancellationToken)
    {
        var booking = await context.Bookings.Include(b => b.Players).FirstOrDefaultAsync(b => b.Id == bookingId, cancellationToken)
            ?? throw new EntityNotFoundException(typeof(Booking), bookingId);

        // The courts of a match are the team's too, but they are planned with the match
        return booking.TeamId == teamId && booking.TeamMatchId is null
            ? booking
            : throw new PreconditionException(TeamPracticeErrorCode.NotAPracticeOfTeam, "The booking is not a practice of the team");
    }

    /// <summary>
    /// One practice: the bookings of the team at exactly the time of the booking given, one per court (several courts at once). A player is
    /// in one of them only, so the practice counts once in their statistics however many courts the team uses.
    /// </summary>
    public static async Task<List<Booking>> LoadPracticeCourts(AppDbContext context, int teamId, int bookingId, CancellationToken cancellationToken)
    {
        var booking = await LoadPractice(context, teamId, bookingId, cancellationToken);
        var from = booking.Interval.From;
        var to = booking.Interval.To;
        return await context.Bookings
            .Include(b => b.Players)
            .Where(b => b.TeamId == teamId && b.TeamMatchId == null && b.Interval.From == from && b.Interval.To == to)
            .OrderBy(b => b.Id)
            .ToListAsync(cancellationToken);
    }

    /// <summary>Puts the member on the court of the practice with the fewest players, unless they are on one already.</summary>
    public static void Join(List<Booking> courts, int memberId)
    {
        if (courts.Any(b => b.Players.Any(p => p.MemberId == memberId)))
            return;

        courts.OrderBy(b => b.Players.Count).First().JoinPractice(memberId);
    }

    /// <summary>Takes the member off every court of the practice.</summary>
    public static void Leave(List<Booking> courts, int memberId)
    {
        foreach (var booking in courts)
            booking.LeavePractice(memberId);
    }

    public static async Task EnsureMayBook(AppDbContext context, int clubId, int userId, int teamId, CancellationToken cancellationToken)
    {
        if (!await TeamRights.MayBookPractice(context, clubId, userId, teamId, cancellationToken))
            throw new AccessDeniedException("Only the captain and the team managers book practice.");
    }

    public static async Task EnsureActive(AppDbContext context, int clubId, IReadOnlyCollection<int> memberIds, CancellationToken cancellationToken)
    {
        if (memberIds.Count == 0)
            return;

        var active = await ActiveMembership.ActiveMemberIds(context, clubId, memberIds, cancellationToken);
        if (memberIds.Any(id => !active.Contains(id)))
            throw new PreconditionException(TeamPracticeErrorCode.PracticePlayerNotActive, "Only active members can practice");
    }
}

/// <summary>
/// The captain (or a team manager) books practice for the team on one or more courts at once: once, or every week on the same day and time
/// until a date. Every court counts toward the minutes per week (court hours). The players from the start are put on the first court. Every date follows
/// the practice time of the team (window, courts, prime time, minutes per week, <see cref="Team.EnsurePracticeAllowed"/>) and the normal
/// booking rules with the window's play mode. Dates that break a rule are skipped and listed, like occurrences of a recurring booking;
/// a single date that breaks a rule is an error. The team gets one push for all dates.
/// </summary>
public record BookTeamPractice(
    int ClubId,
    int UserId,
    int TeamId,
    IReadOnlyCollection<int> CourtIds,
    DateTimeOffsetInterval Interval,
    DateOnly? RepeatWeeklyUntil,
    IReadOnlyCollection<int> PlayerIds,
    bool DryRun) : ICommand<BookTeamPracticeResult>
{
    public class Handler(AppDbContext context, IBookingDomainService bookingService, ITeamPracticePushNotifier pushNotifier)
        : IRequestHandler<BookTeamPractice, BookTeamPracticeResult>
    {
        public async Task<BookTeamPracticeResult> Handle(BookTeamPractice request, CancellationToken cancellationToken)
        {
            await TeamPracticeRules.EnsureMayBook(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var players = request.PlayerIds.Distinct().ToList();
            await TeamPracticeRules.EnsureActive(context, request.ClubId, players, cancellationToken);
            var courtIds = request.CourtIds.Distinct().ToList();
            if (courtIds.Count == 0)
                throw new PreconditionException(TeamPracticeErrorCode.PracticeCourtRequired, "Choose at least one court");

            // Bookings of the club one after the other, so the minutes of the week are counted with every practice saved before
            await context.LockCourts(request.ClubId, cancellationToken);

            var team = await TeamRights.LoadTeam(context, request.ClubId, request.TeamId, cancellationToken);
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var club = await context.Clubs.AsNoTracking().SingleRequiredAsync(cancellationToken);
            var courtNames = await context.Courts
                .Where(c => courtIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

            var intervals = Dates(request, region);
            var builders = new Dictionary<int, BookingContextBuilder>();
            var pending = new List<(DateTimeOffsetInterval Interval, int CourtId)>();
            var pendingMinutesByWeek = new Dictionary<DateOnly, int>();
            var bookings = new List<Booking>();
            var dates = new List<DateOnly>();
            var skipped = new List<SkippedPracticeDto>();
            PreconditionException? firstError = null;

            foreach (var interval in intervals)
            {
                var localFrom = region.ToLocal(interval.From);
                var localTo = region.ToLocal(interval.To);
                var date = DateOnly.FromDateTime(localFrom);
                var playersPlaced = false;
                foreach (var courtId in courtIds)
                try
                {
                    var week = region.StartOfWeek(date);
                    var used = await TeamPracticeRules.MinutesInWeek(context, region, team.Id, date, cancellationToken) + pendingMinutesByWeek.GetValueOrDefault(week);
                    var minutes = (int)(interval.To - interval.From).TotalMinutes;
                    var window = team.EnsurePracticeAllowed(
                        date,
                        DateOnly.FromDateTime(localTo.AddTicks(-1)),
                        courtId,
                        TeamPracticeRules.IntersectsPrimeTime(club.PrimeTimeSettings, localFrom, localTo),
                        minutes,
                        used);

                    // Several courts at once are fine, the same court twice is not (a play mode that may overbook would allow it)
                    if (pending.Any(p => p.CourtId == courtId && p.Interval.Intersects(interval))
                        || await context.Bookings.AnyAsync(b => b.TeamId == team.Id && b.CourtId == courtId && b.Interval.Intersects(interval), cancellationToken))
                        throw new PreconditionException(TeamPracticeErrorCode.TeamPracticeOverlaps, "The team already practices on this court at this time");

                    if (!builders.TryGetValue(window.PlayModeId, out var builder))
                    {
                        builder = await BookingContextBuilder.Load(context, window.PlayModeId, courtIds, players, request.UserId, intervals, cancellationToken, userMayBookForPlayers: true);
                        builders[window.PlayModeId] = builder;
                    }

                    // The players from the start go on the first court that is booked: a player is on one court of a practice only
                    var bookingContext = await builder.BuildContext(courtId, interval, pending.ConvertAll(p => p.Interval), cancellationToken) with { IsTeamPractice = true };
                    if (playersPlaced)
                        bookingContext = bookingContext with { Participants = [] };

                    // Its own interval: EF stores the interval as an owned value, which two bookings can't share
                    var booking = bookingService.BookCourt(bookingContext, new DateTimeOffsetInterval(interval.From, interval.To), region.TimeZoneId, null);
                    booking.MarkAsTeamPractice(team.Id);

                    bookings.Add(booking);
                    playersPlaced = true;
                    pending.Add((interval, courtId));
                    pendingMinutesByWeek[week] = pendingMinutesByWeek.GetValueOrDefault(week) + minutes;
                    if (!dates.Contains(date))
                        dates.Add(date);
                }
                catch (PreconditionException exception)
                {
                    skipped.Add(new SkippedPracticeDto(date, exception.ErrorCode ?? "", exception.ErrorDetails?.ToList() ?? [], courtNames.GetValueOrDefault(courtId)));
                    firstError ??= exception;
                }
            }

            // One date that can't be booked is an error the captain sees at once; a series books what fits
            if (!request.DryRun && firstError is not null && bookings.Count == 0)
                ExceptionDispatchInfo.Throw(firstError);

            if (request.DryRun)
                return new BookTeamPracticeResult { BookingIds = [], Skipped = skipped, Dates = dates };

            context.Bookings.AddRange(bookings);
            await context.SaveChangesAsync(cancellationToken);

            var ids = bookings.ConvertAll(b => b.Id);
            await pushNotifier.PracticesBooked(team.Id, ids, request.UserId, cancellationToken);

            return new BookTeamPracticeResult { BookingIds = ids, Skipped = skipped, Dates = dates };
        }

        /// <summary>The first time and, for a weekly practice, the same local day and time every week until the last date.</summary>
        private static List<DateTimeOffsetInterval> Dates(BookTeamPractice request, ClubRegion region)
        {
            // The database stores UTC only, whatever offset the client sent
            var from = request.Interval.From.ToUniversalTime();
            var to = request.Interval.To.ToUniversalTime();
            if (to <= from)
                throw new PreconditionException(BookingDomainService.ErrorCode.InvalidTime, "Cannot play this amount of time");

            var first = new DateTimeOffsetInterval(from, to);
            if (request.RepeatWeeklyUntil is not { } until)
                return [first];

            var localFrom = region.ToLocal(first.From);
            var duration = first.To - first.From;
            var startDate = DateOnly.FromDateTime(localFrom);
            var startTime = TimeOnly.FromDateTime(localFrom);

            var result = new List<DateTimeOffsetInterval>();
            for (var date = startDate; date <= until; date = date.AddDays(7))
            {
                if (result.Count == TeamPracticeRules.MaxDates)
                    throw new PreconditionException(TeamPracticeErrorCode.TooManyPracticeDates, [TeamPracticeRules.MaxDates.ToString()], "Too many practice dates at once");

                // Wall-clock time of the club, so a weekly practice keeps its time across daylight saving time
                var start = region.At(date, startTime).ToUniversalTime();
                result.Add(new DateTimeOffsetInterval(start, start + duration));
            }

            return result;
        }
    }
}

/// <summary>Cancels a practice that has not started, on all its courts. The players are told like for any deleted booking.</summary>
public record CancelTeamPractice(int ClubId, int UserId, int TeamId, int BookingId) : ICommand
{
    public class Handler(AppDbContext context, IBookingPushNotifier pushNotifier, IBookingEmailNotifier emailNotifier) : IRequestHandler<CancelTeamPractice>
    {
        public async Task<Unit> Handle(CancelTeamPractice request, CancellationToken cancellationToken)
        {
            await TeamPracticeRules.EnsureMayBook(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var courts = await TeamPracticeRules.LoadPracticeCourts(context, request.TeamId, request.BookingId, cancellationToken);

            var gracePeriod = await context.Clubs.Select(x => x.BookingGracePeriodInMinutes).SingleRequiredAsync(cancellationToken);
            if (courts[0].Interval.From < DateTimeOffset.UtcNow.AddMinutes((-gracePeriod) ?? 0))
                throw new PreconditionException(DeleteBooking.ErrorCode.CannotDeleteBookingFromThePast, "Cannot delete booking in the past");

            foreach (var booking in courts)
            {
                await pushNotifier.BookingDeleted(booking.Id, cancellationToken);
                await emailNotifier.BookingDeleted(booking.Id, cancellationToken);
            }

            context.Bookings.RemoveRange(courts);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// "I'm in" / "I'm out": a member of the team says whether they take part in a practice that is not over, for themself or a child of their
/// family. A player of a practice counts it in the statistics when its play mode counts there.
/// </summary>
public record AnswerTeamPractice(int ClubId, int UserId, int TeamId, int BookingId, int MemberId, bool TakesPart) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AnswerTeamPractice>
    {
        public async Task<Unit> Handle(AnswerTeamPractice request, CancellationToken cancellationToken)
        {
            var own = await ActiveMembership.OwnAndChildMemberIds(context, request.ClubId, request.UserId, cancellationToken);
            if (!own.Contains(request.MemberId))
                throw new AccessDeniedException("Members answer for themselves and the children of their family.");

            var team = await TeamRights.LoadTeam(context, request.ClubId, request.TeamId, cancellationToken);
            if (!team.HasMember(request.MemberId))
                throw new PreconditionException(TeamPracticeErrorCode.NotInTeam, "Only members of the team take part in its practice");

            var courts = await TeamPracticeRules.LoadPracticeCourts(context, team.Id, request.BookingId, cancellationToken);
            if (courts[0].Interval.To <= DateTimeOffset.UtcNow)
                throw new PreconditionException(TeamPracticeErrorCode.TeamPracticeOver, "The practice is over");

            if (request.TakesPart)
            {
                await TeamPracticeRules.EnsureActive(context, request.ClubId, [request.MemberId], cancellationToken);
                TeamPracticeRules.Join(courts, request.MemberId);
            }
            else
            {
                TeamPracticeRules.Leave(courts, request.MemberId);
            }

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// The captain (or a team manager) sets who takes part, also for a practice of the last <see cref="TeamPracticeRules.AttendanceDays"/> days
/// to record who was there. Any active member of the club can be a player (e.g. a sparring partner), not only members of the team.
/// </summary>
public record SetTeamPracticePlayers(int ClubId, int UserId, int TeamId, int BookingId, IReadOnlyCollection<int> MemberIds) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<SetTeamPracticePlayers>
    {
        public async Task<Unit> Handle(SetTeamPracticePlayers request, CancellationToken cancellationToken)
        {
            await TeamPracticeRules.EnsureMayBook(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var courts = await TeamPracticeRules.LoadPracticeCourts(context, request.TeamId, request.BookingId, cancellationToken);

            if (courts[0].Interval.To < DateTimeOffset.UtcNow.AddDays(-TeamPracticeRules.AttendanceDays))
                throw new PreconditionException(TeamPracticeErrorCode.TeamPracticeOver, "The practice is too long ago");

            var ids = request.MemberIds.Distinct().ToList();
            var current = courts.SelectMany(b => b.Players).Select(p => p.MemberId).ToHashSet();
            var newIds = ids.Where(id => !current.Contains(id)).ToList();
            await TeamPracticeRules.EnsureActive(context, request.ClubId, newIds, cancellationToken);

            foreach (var gone in current.Where(id => !ids.Contains(id)))
                TeamPracticeRules.Leave(courts, gone);
            foreach (var id in newIds)
                TeamPracticeRules.Join(courts, id);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// The teams of the caller and of the children of their family in the active season, with roster, practice time and practices. With a team id:
/// that one team, also for a team manager who is not in it.
/// </summary>
public record GetMyTeams(int ClubId, int UserId, int? TeamId = null) : IQuery<List<MyTeamDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMyTeams, List<MyTeamDto>>
    {
        public async Task<List<MyTeamDto>> Handle(GetMyTeams request, CancellationToken cancellationToken)
        {
            var own = await ActiveMembership.OwnAndChildMemberIds(context, request.ClubId, request.UserId, cancellationToken);
            var self = await context.ClubMembers
                .Where(m => m.UserId == request.UserId && m.ClubId == request.ClubId)
                .Select(m => m.Id)
                .ToListAsync(cancellationToken);

            IQueryable<Team> query = context.Teams
                .Include(t => t.Members)
                .Include(t => t.PracticeWindows)
                .AsSplitQuery()
                .Where(t => t.ClubId == request.ClubId);

            if (request.TeamId is { } teamId)
            {
                if (!await TeamRights.MayBookPractice(context, request.ClubId, request.UserId, teamId, cancellationToken)
                    && !await context.TeamMembers.AnyAsync(m => m.TeamId == teamId && own.Contains(m.MemberId), cancellationToken))
                    throw new AccessDeniedException("Only members and managers of the team see it.");

                query = query.Where(t => t.Id == teamId);
            }
            else
            {
                var season = await context.GetActiveSeason(request.ClubId, cancellationToken);
                if (season is null || own.Count == 0)
                    return [];

                query = query.Where(t => t.SeasonId == season.Id && t.Members.Any(m => own.Contains(m.MemberId)));
            }

            var teams = await query.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToListAsync(cancellationToken);
            if (teams.Count == 0)
                return [];

            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var now = DateTimeOffset.UtcNow;
            var recentFrom = now.AddDays(-TeamPracticeRules.AttendanceDays);

            var memberIds = teams.SelectMany(t => t.Members).Select(m => m.MemberId).ToHashSet();
            var teamIds = teams.ConvertAll(t => t.Id);

            var practices = await (
                from booking in context.Bookings
                join court in context.Courts on booking.CourtId equals court.Id
                where booking.TeamId != null && booking.TeamMatchId == null && teamIds.Contains(booking.TeamId.Value) && booking.Interval.To > recentFrom
                orderby booking.Interval.From
                select new PracticeRow(
                    booking.TeamId!.Value,
                    booking.Id,
                    booking.CourtId,
                    court.Name,
                    court.SortOrder,
                    booking.Interval.From,
                    booking.Interval.To,
                    booking.Players.Select(p => p.MemberId).ToList())
            ).ToListAsync(cancellationToken);

            memberIds.UnionWith(practices.SelectMany(p => p.PlayerIds));
            var names = await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where memberIds.Contains(member.Id)
                select new { member.Id, user.FullName, user.LastName, user.FirstName }
            ).ToDictionaryAsync(m => m.Id, cancellationToken);

            // Matches that are not over (an away match without an end until the day after it)
            var matches = (await TeamMatchRules.Read(
                    context,
                    request.ClubId,
                    request.UserId,
                    context.TeamMatches.Where(m => teamIds.Contains(m.TeamId) && (m.EndsAt != null ? m.EndsAt > now : m.StartsAt > now.AddDays(-1))),
                    cancellationToken))
                .ToLookup(m => m.TeamId);

            TeamRosterEntryDto Entry(int memberId) => new(memberId, names.TryGetValue(memberId, out var name) ? name.FullName : "");

            var result = new List<MyTeamDto>();
            foreach (var team in teams)
            {
                var canBook = await TeamRights.MayBookPractice(context, request.ClubId, request.UserId, team.Id, cancellationToken);
                var window = team.PracticeWindowOn(today);
                var ofTeam = practices.Where(p => p.TeamId == team.Id).ToList();

                PracticeBudgetDto? thisWeek = window is null
                    ? null
                    : new PracticeBudgetDto(region.StartOfWeek(today), window.MinutesPerWeek, await TeamPracticeRules.MinutesInWeek(context, region, team.Id, today, cancellationToken));

                // The courts the team uses at the same time are one practice
                var ofTeamPractices = ofTeam
                    .GroupBy(p => (p.From, p.To))
                    .Select(g => g.OrderBy(p => p.CourtSortOrder).ThenBy(p => p.CourtId).ToList())
                    .OrderBy(g => g[0].From)
                    .ToList();

                TeamPracticeDto ToDto(List<PracticeRow> courts) => new()
                {
                    BookingId = courts[0].Id,
                    Courts = courts.ConvertAll(p => new PracticeCourtDto(p.Id, p.CourtId, p.CourtName, p.PlayerIds.Count)),
                    From = courts[0].From,
                    To = courts[0].To,
                    Players = courts.SelectMany(p => p.PlayerIds).Distinct().Select(Entry).OrderBy(e => e.Name).ToList(),
                };

                result.Add(new MyTeamDto
                {
                    Id = team.Id,
                    Name = team.Name,
                    Sport = team.Sport.ToDto(),
                    IsYouth = team.IsYouth,
                    CaptainMemberId = team.CaptainMemberId,
                    Roster = team.Members
                        .Select(m => m.MemberId)
                        .OrderBy(id => names.TryGetValue(id, out var n) ? n.LastName : "")
                        .ThenBy(id => names.TryGetValue(id, out var n) ? n.FirstName : "")
                        .Select(Entry)
                        .ToList(),
                    CanBookPractice = canBook,
                    OwnMemberIds = team.Members.Select(m => m.MemberId).Where(own.Contains).ToList(),
                    SelfMemberId = team.Members.Select(m => (int?)m.MemberId).FirstOrDefault(id => self.Contains(id!.Value)),
                    PracticeWindows = team.PracticeWindows.OrderBy(w => w.From).Select(TeamMapper.ToDto).ToList(),
                    ThisWeek = thisWeek,
                    UpcomingPractices = ofTeamPractices.Where(p => p[0].To > now).Select(ToDto).ToList(),
                    RecentPractices = canBook ? ofTeamPractices.Where(p => p[0].To <= now).OrderByDescending(p => p[0].From).Select(ToDto).ToList() : [],
                    UpcomingMatches = matches[team.Id].ToList(),
                });
            }

            return result;
        }
    }
}

/// <summary>A practice as <see cref="GetMyTeams"/> reads it.</summary>
internal sealed record PracticeRow(int TeamId, int Id, int CourtId, string CourtName, int CourtSortOrder, DateTimeOffset From, DateTimeOffset To, List<int> PlayerIds);
