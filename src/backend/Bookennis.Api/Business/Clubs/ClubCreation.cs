using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Global.Intervals;

namespace Bookennis.Api.Business.Clubs;

/// <summary>
/// Creates a new club the same way for the platform administrator (<see cref="Admin.CreateAdminClub"/>) and for a club that registers itself
/// (<see cref="RegisterClub"/>): the play modes of its main sport, its region and a trial of the basis for <see cref="TrialDays"/> days.
/// </summary>
public static class ClubCreation
{
    public const int TrialDays = 30;

    public static async Task<(Club Club, DateOnly TrialEnd)> Create(AppDbContext context, string name, TimeOnlyInterval openingHours, TimeOnlyInterval primeTimeHours,
        int? bookingGracePeriodInMinutes, Domain.User.Country country, string timeZoneId, string currency, Sport mainSport, CancellationToken cancellationToken)
    {
        var club = new Club(
            name,
            openingHours,
            primeTimeHours,
            // The usual play modes of the sport (Einzel and Doppel, Pool and Snooker, ...)
            SportDefaults.PlayModes(mainSport, country),
            bookingGracePeriodInMinutes
        );

        club.SetRegion(country, timeZoneId, currency);
        club.SetMainSport(mainSport);
        context.Clubs.Add(club);
        await context.SaveChangesAsync(cancellationToken);

        // A new club tries the basis for 30 days (its own today included); then it is locked until its admin starts the subscription
        var today = ClubRegion.Of(club).Today();
        var trialEnd = TrialEnd(today);
        context.ClubModuleGrants.Add(new ClubModuleGrant(club.Id, ClubModule.Basis, ModuleGrantSource.Trial, today, trialEnd, null, null));
        await context.SaveChangesAsync(cancellationToken);
        return (club, trialEnd);
    }

    /// <summary>The last day of a trial that starts on <paramref name="today"/>.</summary>
    public static DateOnly TrialEnd(DateOnly today) => today.AddDays(TrialDays - 1);
}
