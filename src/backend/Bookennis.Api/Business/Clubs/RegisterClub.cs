using Bookennis.Api.Data;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

/// <summary>
/// A signed-in user with a confirmed email registers a new club and becomes its first admin. The club is created like the platform
/// administrator creates one (<see cref="ClubCreation"/>: play modes of the sport, region, a trial of the basis for 30 days) and gets
/// <see cref="CourtCount"/> courts of its main sport and a first season. The answers that only help the platform (members, current system,
/// phone) are not stored: they go to the platform administrators by email (<see cref="IClubRegistrationNotifier"/>), and the user gets a welcome email.
/// </summary>
public record RegisterClub(
    int UserId,
    string Name,
    Sport MainSport,
    Domain.User.Country Country,
    string TimeZoneId,
    string Currency,
    TimeOnlyInterval OpeningHours,
    TimeOnlyInterval PrimeTimeHours,
    int CourtCount,
    DateOnly SeasonStart,
    DateOnly SeasonEnd,
    int? MemberCount,
    string? CurrentSystem,
    string? ContactPhone) : ICommand<int>
{
    public const int MaxNameLength = 80;
    public const int MaxCourts = 40;
    public const int MaxMembers = 100_000;
    public const int MaxTextLength = 200;
    public const int MaxPhoneLength = 40;

    /// <summary>A user registers at most one club in this many days; more clubs are set up by the platform administrator.</summary>
    public const int DaysBetweenRegistrations = 7;

    public enum ErrorCode
    {
        /// <summary>Only a user with a confirmed email registers a club.</summary>
        ClubRegistrationEmailNotConfirmed = 0,

        /// <summary>The user became admin of a club in the last <see cref="DaysBetweenRegistrations"/> days.</summary>
        ClubRegistrationTooSoon = 1,

        /// <summary>An answer is out of range; detail 0 names the field.</summary>
        ClubRegistrationInvalid = 2,
    }

    public class Handler(AppDbContext context, IClubRegistrationNotifier notifier) : IRequestHandler<RegisterClub, int>
    {
        private const long LockNamespace = 0x43524547L << 32; // "CREG"

        public async Task<int> Handle(RegisterClub request, CancellationToken cancellationToken)
        {
            Validate(request);

            var user = await context.Users.SingleOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(Domain.User.User), request.UserId);
            if (!user.EmailConfirmed)
                throw new PreconditionException(ErrorCode.ClubRegistrationEmailNotConfirmed, "The email address of the user is not confirmed.");

            // Requests of one user go one after the other until the transaction ends, so two at once never both pass the check below
            var lockKey = LockNamespace + request.UserId;
            await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);

            // There is no club route, so no tenant filter; the user is filtered explicitly
            var since = DateTime.UtcNow.AddDays(-DaysBetweenRegistrations);
            var recentlyAdmin = await context.ClubMembers.IgnoreQueryFilters()
                .AnyAsync(m => m.UserId == request.UserId && m.MemberType == MemberType.ClubMember
                               && m.UserRoles.Contains(MemberRole.Admin) && m.Metadata.Created > since, cancellationToken);
            if (recentlyAdmin)
                throw new PreconditionException(ErrorCode.ClubRegistrationTooSoon, $"The user became admin of a club in the last {DaysBetweenRegistrations} days.");

            var (club, trialEnd) = await ClubCreation.Create(context, request.Name, request.OpeningHours, request.PrimeTimeHours, null,
                request.Country, request.TimeZoneId, request.Currency, request.MainSport, cancellationToken);

            var english = request.Country == Domain.User.Country.UnitedStates;
            var term = ClubRegion.TermOf(request.MainSport);
            for (var number = 1; number <= request.CourtCount; number++)
            {
                var court = new Court(club.Id, CourtName(term, english, number), number.ToString(System.Globalization.CultureInfo.InvariantCulture), number);
                court.SetSport(request.MainSport);
                court.SetIndoor(request.MainSport.IsIndoorSport());
                context.Courts.Add(court);
            }

            club.AddSeason(new DateOnlyInterval(request.SeasonStart, request.SeasonEnd));
            context.ClubMembers.Add(new ClubMember(user.Id, club.Id, [MemberRole.Admin]));
            await context.SaveChangesAsync(cancellationToken);

            await notifier.ClubRegistered(club, user, request, trialEnd, cancellationToken);
            return club.Id;
        }

        /// <summary>"Platz 1", "Court 1", "Tisch 1", "Table 1": the clubs in the United States get English names like their play modes.</summary>
        public static string CourtName(Bookennis.Shared.Controller.Shared.CourtTerm term, bool english, int number)
            => (term, english) switch
            {
                (Bookennis.Shared.Controller.Shared.CourtTerm.Table, true) => $"Table {number}",
                (Bookennis.Shared.Controller.Shared.CourtTerm.Table, false) => $"Tisch {number}",
                (_, true) => $"Court {number}",
                _ => $"Platz {number}",
            };

        private static void Validate(RegisterClub request)
        {
            // JSON accepts null for a required property
            if (request.TimeZoneId is null || request.Currency is null)
                Invalid("Region");
            if (request.OpeningHours is null)
                Invalid(nameof(OpeningHours));
            if (request.PrimeTimeHours is null)
                Invalid(nameof(PrimeTimeHours));
            if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > MaxNameLength)
                Invalid(nameof(Name));
            if (!Enum.IsDefined(request.MainSport))
                Invalid(nameof(MainSport));
            if (request.CourtCount is < 1 or > MaxCourts)
                Invalid(nameof(CourtCount));
            // 00:00 as the end is midnight (TimeOnlyInterval.EndOfDay)
            var (openFrom, openTo) = Hours(request.OpeningHours);
            var (primeFrom, primeTo) = Hours(request.PrimeTimeHours);
            if (openFrom >= openTo)
                Invalid(nameof(OpeningHours));
            if (primeFrom >= primeTo || primeFrom < openFrom || primeTo > openTo)
                Invalid(nameof(PrimeTimeHours));
            // A season of at most a year that ends in the future, and starts no later than a year from now
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (request.SeasonEnd <= request.SeasonStart || request.SeasonEnd > request.SeasonStart.AddYears(1)
                || request.SeasonEnd < today || request.SeasonStart > today.AddYears(1))
                Invalid("Season");
            if (request.MemberCount is < 0 or > MaxMembers)
                Invalid(nameof(MemberCount));
            if (request.CurrentSystem?.Length > MaxTextLength)
                Invalid(nameof(CurrentSystem));
            if (request.ContactPhone?.Length > MaxPhoneLength)
                Invalid(nameof(ContactPhone));
        }

        private static (TimeSpan From, TimeSpan To) Hours(TimeOnlyInterval hours)
            => (hours.From.ToTimeSpan(), hours.To == TimeOnlyInterval.EndOfDay ? TimeSpan.FromHours(24) : hours.To.ToTimeSpan());

        [System.Diagnostics.CodeAnalysis.DoesNotReturn]
        private static void Invalid(string field)
            => throw new PreconditionException(ErrorCode.ClubRegistrationInvalid, [field], $"Invalid club registration: {field}.");
    }
}
