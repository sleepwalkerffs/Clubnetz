using Bookennis.Api.Business.Teams;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Teams;

public class TeamHandlerTests(TestFixture fixture) : TestBase(fixture)
{
    // The admin of the test club (Member2) manages every team; the sports director by default too, the youth sports director youth teams only

    private const int AdminUser = TestDataSeed.AdminId;

    private async Task<Team> LoadTeam(int id)
        => await QueryAsync(ctx => ctx.Teams.Include(t => t.Members).Include(t => t.PracticeWindows).SingleAsync(t => t.Id == id));

    [Fact]
    public async Task CreateTeam_ByTheAdmin_AddsItAfterTheOtherTeams()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));

        var dto = await SendAsync(new CreateTeam(TestDataSeed.ClubId, AdminUser, season.Id, "Herren 2", Sport.Tennis, false));

        dto.Name.Should().Be("Herren 2");
        dto.SortOrder.Should().Be(1);
        dto.CanManage.Should().BeTrue();
    }

    [Fact]
    public async Task CreateTeam_YouthSportsDirector_OnlyYouthTeams()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (youthDirector, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "youth", [MemberRole.User, MemberRole.YouthSportsDirector], season.Id));

        var adult = () => SendAsync(new CreateTeam(TestDataSeed.ClubId, youthDirector, season.Id, "Herren 1", Sport.Tennis, false));
        (await adult.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamOnlyYouthAllowed));

        var youth = await SendAsync(new CreateTeam(TestDataSeed.ClubId, youthDirector, season.Id, "U15", Sport.Tennis, true));
        youth.IsYouth.Should().BeTrue();

        // ...and can't make a youth team an adult one afterwards
        var flip = () => SendAsync(new UpdateTeam(TestDataSeed.ClubId, youthDirector, youth.Id, "U15", Sport.Tennis, false));
        (await flip.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamOnlyYouthAllowed));
    }

    [Fact]
    public async Task TeamCommands_MemberWithoutPermission_AccessDenied()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (plainUser, plainMember) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "plain", [MemberRole.User], season.Id));
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));

        await FluentActions.Awaiting(() => SendAsync(new GetTeamsBoard(TestDataSeed.ClubId, plainUser, season.Id))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new CreateTeam(TestDataSeed.ClubId, plainUser, season.Id, "X", Sport.Tennis, false))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new AddTeamMembers(TestDataSeed.ClubId, plainUser, team.Id, [plainMember]))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new SetTeamCaptain(TestDataSeed.ClubId, plainUser, team.Id, null))).Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task YouthSportsDirector_CannotChangeAnAdultTeam()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (youthDirector, youthMember) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "youth", [MemberRole.User, MemberRole.YouthSportsDirector], season.Id));
        var adult = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));

        await FluentActions.Awaiting(() => SendAsync(new AddTeamMembers(TestDataSeed.ClubId, youthDirector, adult.Id, [youthMember]))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new DeleteTeam(TestDataSeed.ClubId, youthDirector, adult.Id, true))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new ReorderTeams(TestDataSeed.ClubId, youthDirector, [adult.Id]))).Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task AddTeamMembers_OnlyMembersEnrolledInTheSeason()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, enrolled) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "enrolled", [MemberRole.User], season.Id));
        var (_, notEnrolled) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "notenrolled", [MemberRole.User]));
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));

        var act = () => SendAsync(new AddTeamMembers(TestDataSeed.ClubId, AdminUser, team.Id, [enrolled, notEnrolled]));
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamMemberNotEnrolled));

        var dto = await SendAsync(new AddTeamMembers(TestDataSeed.ClubId, AdminUser, team.Id, [enrolled, enrolled]));
        dto.MemberIds.Should().Equal(enrolled);
    }

    [Fact]
    public async Task AMemberCanBeInSeveralTeams_ButEachTeamHasOneCaptain()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, anna) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "anna", [MemberRole.User], season.Id));
        var (_, ben) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "ben", [MemberRole.User], season.Id));
        var first = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Mixed 1"));
        var second = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Damen 1"));

        await SendAsync(new AddTeamMembers(TestDataSeed.ClubId, AdminUser, first.Id, [anna, ben]));
        await SendAsync(new AddTeamMembers(TestDataSeed.ClubId, AdminUser, second.Id, [anna]));
        await SendAsync(new SetTeamCaptain(TestDataSeed.ClubId, AdminUser, first.Id, anna));
        var dto = await SendAsync(new SetTeamCaptain(TestDataSeed.ClubId, AdminUser, first.Id, ben));

        dto.CaptainMemberId.Should().Be(ben, "setting a captain replaces the old one");
        (await LoadTeam(second.Id)).Members.Select(m => m.MemberId).Should().Equal(anna);

        var notInTeam = () => SendAsync(new SetTeamCaptain(TestDataSeed.ClubId, AdminUser, second.Id, ben));
        (await notInTeam.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamCaptainNotInTeam));
    }

    [Fact]
    public async Task MoveTeamMember_TheCaptainMoves_TheOldTeamHasNoCaptainAndTheNewKeepsItsOwn()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, anna) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "anna", [MemberRole.User], season.Id));
        var (_, ben) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "ben", [MemberRole.User], season.Id));
        var from = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 2", members: [anna], captain: anna));
        var to = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [ben], captain: ben));

        var result = await SendAsync(new MoveTeamMember(TestDataSeed.ClubId, AdminUser, from.Id, to.Id, anna));

        result[0].MemberIds.Should().BeEmpty();
        result[0].CaptainMemberId.Should().BeNull();
        result[1].MemberIds.Should().BeEquivalentTo([anna, ben]);
        result[1].CaptainMemberId.Should().Be(ben);
    }

    [Fact]
    public async Task RemoveTeamMember_TheCaptain_ClearsTheCaptaincy()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, anna) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "anna", [MemberRole.User], season.Id));
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [anna], captain: anna));

        var dto = await SendAsync(new RemoveTeamMember(TestDataSeed.ClubId, AdminUser, team.Id, anna));

        dto.CaptainMemberId.Should().BeNull();
        dto.MemberIds.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteTeam_WithUpcomingPractice_NeedsConfirmation_ThenCancelsItAndKeepsThePastOnes()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var playModeId = await QueryAsync(TeamSeed.AddPracticePlayMode);
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));
        var (pastId, upcomingId) = await QueryAsync(async ctx =>
        {
            var past = new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, playModeId, new DateTimeOffsetInterval(DateTimeOffset.UtcNow.AddDays(-3), DateTimeOffset.UtcNow.AddDays(-3).AddHours(2)), "UTC", [TestDataSeed.Member2Id]);
            var upcoming = new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, playModeId, new DateTimeOffsetInterval(DateTimeOffset.UtcNow.AddDays(3), DateTimeOffset.UtcNow.AddDays(3).AddHours(2)), "UTC", [TestDataSeed.Member2Id]);
            past.MarkAsTeamPractice(team.Id);
            upcoming.MarkAsTeamPractice(team.Id);
            ctx.AddRange(past, upcoming);
            await ctx.SaveChangesAsync();
            return (past.Id, upcoming.Id);
        });

        var unconfirmed = () => SendAsync(new DeleteTeam(TestDataSeed.ClubId, AdminUser, team.Id, false));
        (await unconfirmed.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("1", "0");

        var result = await SendAsync(new DeleteTeam(TestDataSeed.ClubId, AdminUser, team.Id, true));

        result.PracticesCancelled.Should().Be(1);
        (await QueryAsync(ctx => ctx.Teams.AnyAsync(t => t.Id == team.Id))).Should().BeFalse();
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == upcomingId))).Should().BeFalse();
        var kept = await QueryAsync(ctx => ctx.Bookings.SingleAsync(b => b.Id == pastId));
        kept.TeamId.Should().BeNull("the past practice stays in the statistics, without the team");
    }

    [Fact]
    public async Task SetTeamPracticeWindows_ValidatesPlayModesCourtsAndSeason()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var playModeId = await QueryAsync(TeamSeed.AddPracticePlayMode);
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));
        var from = TeamSeed.Today;

        var outside = () => SendAsync(new SetTeamPracticeWindows(TestDataSeed.ClubId, AdminUser, team.Id, [new PracticeWindowData(from, from.AddDays(400), 240, playModeId, false, [])]));
        (await outside.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeWindowOutsideSeason));

        var unknownCourt = () => SendAsync(new SetTeamPracticeWindows(TestDataSeed.ClubId, AdminUser, team.Id, [new PracticeWindowData(from, from.AddDays(60), 240, playModeId, false, [987654])]));
        await unknownCourt.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();

        var dto = await SendAsync(new SetTeamPracticeWindows(TestDataSeed.ClubId, AdminUser, team.Id, [new PracticeWindowData(from, from.AddDays(60), 240, playModeId, true, [TestDataSeed.Court1Id])]));
        dto.PracticeWindows.Should().ContainSingle().Which.Should().BeEquivalentTo(new { MinutesPerWeek = 240, PlayModeId = playModeId, ExcludePrimeTime = true, CourtIds = new[] { TestDataSeed.Court1Id } });
    }

    [Fact]
    public async Task CopyTeams_CopiesTeamsWithTheEnrolledMembersAndTheCaptain_AndListsWhoWasLeftOut()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var next = await QueryAsync(TeamSeed.AddNextSeason);
        var (_, stays) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "stays", [MemberRole.User], season.Id, next.Id));
        var (_, leaves) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "leaves", [MemberRole.User], season.Id));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [stays, leaves], captain: stays));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "U15", isYouth: true, members: [leaves], captain: leaves));

        var result = await SendAsync(new CopyTeams(TestDataSeed.ClubId, AdminUser, season.Id, next.Id));

        result.TeamsCopied.Should().Be(2);
        result.MembersSkipped.Should().Equal("leaves Player");
        var copies = await QueryAsync(ctx => ctx.Teams.Include(t => t.Members).Where(t => t.SeasonId == next.Id).OrderBy(t => t.Name).ToListAsync());
        copies.Select(t => t.Name).Should().Equal("Herren 1", "U15");
        copies[0].Members.Select(m => m.MemberId).Should().Equal(stays);
        copies[0].CaptainMemberId.Should().Be(stays);
        copies[1].Members.Should().BeEmpty();
        copies[1].CaptainMemberId.Should().BeNull();

        var again = () => SendAsync(new CopyTeams(TestDataSeed.ClubId, AdminUser, season.Id, next.Id));
        (await again.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamsAlreadyInSeason));
    }

    [Fact]
    public async Task CopyTeams_YouthSportsDirector_CopiesOnlyYouthTeams()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var next = await QueryAsync(TeamSeed.AddNextSeason);
        var (youthDirector, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "youth", [MemberRole.User, MemberRole.YouthSportsDirector], season.Id));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "U15", isYouth: true));

        var result = await SendAsync(new CopyTeams(TestDataSeed.ClubId, youthDirector, season.Id, next.Id));

        result.TeamsCopied.Should().Be(1);
        (await QueryAsync(ctx => ctx.Teams.Where(t => t.SeasonId == next.Id).Select(t => t.Name).ToListAsync())).Should().Equal("U15");

        // The sports director copies the other teams afterwards
        var rest = await SendAsync(new CopyTeams(TestDataSeed.ClubId, AdminUser, season.Id, next.Id));

        rest.TeamsCopied.Should().Be(1);
        (await QueryAsync(ctx => ctx.Teams.Where(t => t.SeasonId == next.Id).OrderBy(t => t.Name).Select(t => t.Name).ToListAsync())).Should().Equal("Herren 1", "U15");
    }

    [Fact]
    public async Task CreateAndUpdateTeam_TheNameIsTakenInTheSeason_Throws()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));
        var other = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 2"));

        var create = () => SendAsync(new CreateTeam(TestDataSeed.ClubId, AdminUser, season.Id, " herren 1 ", Sport.Tennis, false));
        var rename = () => SendAsync(new UpdateTeam(TestDataSeed.ClubId, AdminUser, other.Id, "Herren 1", Sport.Tennis, false));

        (await create.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamNameTaken));
        (await rename.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamNameTaken));
        (await SendAsync(new UpdateTeam(TestDataSeed.ClubId, AdminUser, other.Id, "Herren 2", Sport.Tennis, true))).IsYouth.Should().BeTrue("the team keeps its own name");
    }

    [Fact]
    public async Task GetClubProfile_IsInTeam_OnlyForMembersOfATeamOfTheActiveSeason()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var next = await QueryAsync(TeamSeed.AddNextSeason);
        var (playerUser, player) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "player", [MemberRole.User], season.Id));
        var (laterUser, later) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "later", [MemberRole.User], season.Id, next.Id));
        var (nobodyUser, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "nobody", [MemberRole.User], season.Id));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [player]));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, next.Id, "Herren 1", members: [later]));

        (await SendAsync(new Bookennis.Api.Business.ClubProfile.GetClubProfile(playerUser))).IsInTeam.Should().BeTrue();
        (await SendAsync(new Bookennis.Api.Business.ClubProfile.GetClubProfile(laterUser))).IsInTeam.Should().BeFalse("the team is of the next season");
        (await SendAsync(new Bookennis.Api.Business.ClubProfile.GetClubProfile(nobodyUser))).IsInTeam.Should().BeFalse();
    }

    [Fact]
    public async Task MoveTeamMember_ToTheSameTeam_KeepsTheMember()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, member) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "member", [MemberRole.User], season.Id));
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [member], captain: member));

        await SendAsync(new MoveTeamMember(TestDataSeed.ClubId, AdminUser, team.Id, team.Id, member));

        var loaded = await LoadTeam(team.Id);
        loaded.Members.Select(m => m.MemberId).Should().Equal(member);
        loaded.CaptainMemberId.Should().Be(member);
    }

    [Fact]
    public async Task GetTeamsBoard_ReturnsTeamsCandidatesAndWhatTheCallerMayChange()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var other = await QueryAsync(TeamSeed.AddNextSeason);
        var (youthDirector, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "youth", [MemberRole.User, MemberRole.YouthSportsDirector], season.Id));
        var (_, anna) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "anna", [MemberRole.User], season.Id));
        await QueryAsync(ctx => TeamSeed.AddMember(ctx, "elsewhere", [MemberRole.User], other.Id));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [anna], captain: anna));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "U15", isYouth: true));
        await QueryAsync(ctx => TeamSeed.AddTeam(ctx, other.Id, "Next season"));

        var board = await SendAsync(new GetTeamsBoard(TestDataSeed.ClubId, youthDirector, season.Id));

        board.CanManageAll.Should().BeFalse();
        board.Teams.Select(t => (t.Name, t.CanManage)).Should().Equal(("Herren 1", false), ("U15", true));
        board.Candidates.Select(c => c.FirstName).Should().BeEquivalentTo(["youth", "anna"], "only members enrolled in the season");
        board.Candidates.Single(c => c.MemberId == anna).BirthYear.Should().Be(1990);
        board.SeasonsWithTeams.Should().BeEmpty("the other season with teams comes later");
        (await SendAsync(new GetTeamsBoard(TestDataSeed.ClubId, AdminUser, other.Id))).SeasonsWithTeams.Select(s => s.Id).Should().Equal(season.Id);
        board.PlayModes.Should().NotBeEmpty();
        board.Courts.Select(c => c.Id).Should().BeEquivalentTo([TestDataSeed.Court1Id, TestDataSeed.Court2Id]);
    }

    [Fact]
    public async Task SportsDirector_ManagesEveryTeam_ByDefault()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (director, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "director", [MemberRole.User, MemberRole.SportsDirector], season.Id));
        var youth = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "U15", isYouth: true));
        var adult = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1"));

        await SendAsync(new ReorderTeams(TestDataSeed.ClubId, director, [adult.Id, youth.Id]));

        (await LoadTeam(adult.Id)).SortOrder.Should().Be(0);
        (await LoadTeam(youth.Id)).SortOrder.Should().Be(1);
    }

    [Fact]
    public async Task YouthSportsDirector_CannotMoveOrCopyMembersBetweenAYouthAndAnAdultTeam()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (youthDirector, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "youth", [MemberRole.User, MemberRole.YouthSportsDirector], season.Id));
        var (_, anna) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "anna", [MemberRole.User], season.Id));
        var (_, ben) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "ben", [MemberRole.User], season.Id));
        var youth = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "U15", isYouth: true, members: [anna]));
        var adult = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [ben], captain: ben));

        // Youth to adult, adult to youth, and a copy (Ctrl+drag) into the adult team
        await FluentActions.Awaiting(() => SendAsync(new MoveTeamMember(TestDataSeed.ClubId, youthDirector, youth.Id, adult.Id, anna))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new MoveTeamMember(TestDataSeed.ClubId, youthDirector, adult.Id, youth.Id, ben))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new AddTeamMembers(TestDataSeed.ClubId, youthDirector, adult.Id, [anna]))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new RemoveTeamMember(TestDataSeed.ClubId, youthDirector, adult.Id, ben))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new SetTeamCaptain(TestDataSeed.ClubId, youthDirector, adult.Id, null))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new SetTeamPracticeWindows(TestDataSeed.ClubId, youthDirector, adult.Id, []))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new UpdateTeam(TestDataSeed.ClubId, youthDirector, adult.Id, "U18", Sport.Tennis, true))).Should().ThrowAsync<AccessDeniedException>();

        (await LoadTeam(youth.Id)).Members.Select(m => m.MemberId).Should().Equal(anna);
        var adultAfter = await LoadTeam(adult.Id);
        adultAfter.Members.Select(m => m.MemberId).Should().Equal(ben);
        adultAfter.CaptainMemberId.Should().Be(ben);
        adultAfter.IsYouth.Should().BeFalse();
    }

    [Fact]
    public async Task UpdateTeam_AnotherSport_OnlyWhenTheMembersAreEnrolledForIt()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var (_, tennisOnly) = await QueryAsync(async ctx =>
        {
            var (user, member) = await TeamSeed.AddMember(ctx, "tennis", [MemberRole.User]);
            ctx.Add(new MemberSeason(member, season.Id, sports: [Sport.Tennis]));
            await ctx.SaveChangesAsync();
            return (user, member);
        });
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [tennisOnly]));

        var act = () => SendAsync(new UpdateTeam(TestDataSeed.ClubId, AdminUser, team.Id, "Padel 1", Sport.Padel, false));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamErrorCode.TeamMemberNotEnrolled));
        (await LoadTeam(team.Id)).Sport.Should().Be(Sport.Tennis);

        // Renaming without changing the sport is fine
        (await SendAsync(new UpdateTeam(TestDataSeed.ClubId, AdminUser, team.Id, "Herren 2", Sport.Tennis, false))).Name.Should().Be("Herren 2");
    }
}
