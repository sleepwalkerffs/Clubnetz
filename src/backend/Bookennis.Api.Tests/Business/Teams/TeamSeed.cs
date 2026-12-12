using System.Drawing;
using Bookennis.Api.Data;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Members;
using Bookennis.Domain.Teams;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ClearExtensions;

namespace Bookennis.Api.Tests.Business.Teams;

internal static class TeamSeed
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>The active season of the test club: from a month ago to 300 days ahead.</summary>
    public static async Task<Season> AddActiveSeason(AppDbContext context)
    {
        var club = await context.Clubs.Include(c => c.Seasons).SingleAsync(c => c.Id == TestDataSeed.ClubId);
        var season = club.AddSeason(new DateOnlyInterval(Today.AddDays(-30), Today.AddDays(300)));
        await context.SaveChangesAsync();
        return season;
    }

    /// <summary>A season after the active one.</summary>
    public static async Task<Season> AddNextSeason(AppDbContext context)
    {
        var club = await context.Clubs.Include(c => c.Seasons).SingleAsync(c => c.Id == TestDataSeed.ClubId);
        var season = club.AddSeason(new DateOnlyInterval(Today.AddDays(301), Today.AddDays(600)));
        await context.SaveChangesAsync();
        return season;
    }

    /// <summary>A member of the test club with the roles, enrolled in the seasons given.</summary>
    public static async Task<(int UserId, int MemberId)> AddMember(AppDbContext context, string name, MemberRole[] roles, params int[] seasonIds)
    {
        var user = new User($"{name}@bookennis.com", $"{name}@bookennis.com", name, "Player", new DateOnly(1990, 1, 1), Gender.Female);
        context.Add(user);
        await context.SaveChangesAsync();

        var member = new ClubMember(user.Id, TestDataSeed.ClubId, roles);
        context.Add(member);
        await context.SaveChangesAsync();

        foreach (var seasonId in seasonIds)
            context.Add(new MemberSeason(member.Id, seasonId));
        await context.SaveChangesAsync();
        return (user.Id, member.Id);
    }

    public static async Task<Team> AddTeam(AppDbContext context, int seasonId, string name, bool isYouth = false, int[]? members = null, int? captain = null)
    {
        var team = new Team(TestDataSeed.ClubId, seasonId, name, Sport.Tennis, isYouth, 0);
        team.AddMembers(members ?? []);
        team.SetCaptain(captain);
        context.Add(team);
        await context.SaveChangesAsync();
        return team;
    }

    /// <summary>A play mode for team practice: no fixed players or duration, counts in the statistics, not toward the booking limits.</summary>
    public static async Task<int> AddPracticePlayMode(AppDbContext context)
    {
        var club = await context.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == TestDataSeed.ClubId);
        var playMode = club.AddPlayMode(new Club.PlayModeDto([MemberRole.Admin], Color.Teal, null, false, "Team practice", null, false, false, null, false, true, false));
        await context.SaveChangesAsync();
        return playMode.Id;
    }

    /// <summary>The substitute of the domain service applies the real rules.</summary>
    public static void UseRealBookingRules(IBookingDomainService service)
    {
        service.ClearSubstitute();
        var real = new BookingDomainService();
        service
            .BookCourt(Arg.Any<BookingDomainService.Context>(), Arg.Any<DateTimeOffsetInterval>(), Arg.Any<string>(), Arg.Any<string?>())
            .Returns(call => real.BookCourt(call.ArgAt<BookingDomainService.Context>(0), call.ArgAt<DateTimeOffsetInterval>(1), call.ArgAt<string>(2), call.ArgAt<string?>(3)));
    }
}
