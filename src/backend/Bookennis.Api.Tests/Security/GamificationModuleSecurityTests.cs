using System.Net;
using System.Reflection;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Controllers.Badges;
using Bookennis.Api.Controllers.Clubs;
using Bookennis.Api.Controllers.SubscriptionPlans;
using Bookennis.Domain.Billing;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// All gamification (badges, leaderboard, statistics, Wrapped) is the module Statistics, the planner is the module SubscriptionPlanner:
/// every endpoint of their controllers needs the module, also for a club admin, also the anonymous badge images of the emails.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class GamificationModuleSecurityTests(ApiSecurityFixture app)
{
    private static readonly Dictionary<Type, ClubModule> ModuleControllers = new()
    {
        [typeof(BadgeTiersController)] = ClubModule.Statistics,
        [typeof(MemberBadgesController)] = ClubModule.Statistics,
        [typeof(OneTimeBadgesController)] = ClubModule.Statistics,
        [typeof(LeaderboardsController)] = ClubModule.Statistics,
        [typeof(StatisticsController)] = ClubModule.Statistics,
        [typeof(WrappedController)] = ClubModule.Statistics,
        [typeof(SubscriptionPlansController)] = ClubModule.SubscriptionPlanner,
    };

    [Fact]
    public void EveryActionOfTheModuleControllers_RequiresTheModule()
    {
        using var scope = new AssertionScope();
        foreach (var (controller, module) in ModuleControllers)
        {
            var onController = controller.GetCustomAttributes<RequiresModuleAttribute>(inherit: true).Select(a => a.Module);
            var actions = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any())
                .ToList();
            actions.Should().NotBeEmpty(controller.Name);

            foreach (var action in actions)
                onController.Concat(action.GetCustomAttributes<RequiresModuleAttribute>().Select(a => a.Module))
                    .Should().Contain(module, $"{controller.Name}.{action.Name}");
        }
    }

    [Fact]
    public async Task WithoutStatistics_EveryReadOfTheGamificationAnswers412_AlsoForTheAdmin()
    {
        var club = app.ClubB;
        var controllers = ModuleControllers.Where(c => c.Value == ClubModule.Statistics).Select(c => c.Key.Name[..^"Controller".Length]).ToHashSet();
        var reads = ApiEndpoint.All(app.Services)
            .Where(e => e.IsClubRoute && e.IsRead && controllers.Contains(e.Controller))
            .ToList();
        reads.Count.Should().BeGreaterThan(10);

        var cookie = await app.Login(club.Admin);
        await SetModuleEnded(club, ClubModule.Statistics, ended: true);
        try
        {
            using var scope = new AssertionScope();
            foreach (var endpoint in reads)
            {
                var response = await app.Send(HttpMethod.Get, endpoint.Url(club.Id, club), configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
                response.Status.Should().Be(HttpStatusCode.PreconditionFailed, endpoint.ToString());
                response.Body.Should().Contain(nameof(BillingErrorCode.ClubModuleNotIncluded), endpoint.ToString());
            }
        }
        finally
        {
            await SetModuleEnded(club, ClubModule.Statistics, ended: false);
        }
    }

    private Task SetModuleEnded(SeededClub club, ClubModule module, bool ended) => app.Db(c =>
    {
        DateOnly? until = ended ? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2) : null;
        return c.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == club.Id && g.Module == module)
            .ExecuteUpdateAsync(u => u.SetProperty(g => g.ValidUntil, until));
    });
}
