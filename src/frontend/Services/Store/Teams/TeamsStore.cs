using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.Teams;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Teams;

namespace Bookennis.Client.Services.Store.Teams;

public interface ITeamsStore : ISemaphoreStore
{
    event Action? OnBoardChanged;
    event Action? OnMyTeamsChanged;

    /// <summary>The teams page of the season last loaded; <c>null</c> until loaded.</summary>
    TeamsBoardDto? Board { get; }

    /// <summary>The teams of the signed-in member; <c>null</c> until loaded.</summary>
    List<MyTeamDto>? MyTeams { get; }

    Task LoadBoard(int seasonId);
    Task LoadMyTeams();

    Task<HttpResult<TeamDto>> Create(SaveTeamModel model);
    Task<HttpResult<TeamDto>> Update(int teamId, SaveTeamModel model);
    Task<HttpResult<DeleteTeamResult>> Delete(int teamId, bool cancelUpcomingPractices);
    Task<HttpResult<TeamDto>> AddMembers(int teamId, List<int> memberIds);
    Task<HttpResult<TeamDto>> RemoveMember(int teamId, int memberId);
    Task<HttpResult<List<TeamDto>>> MoveMember(int fromTeamId, int toTeamId, int memberId);
    Task<HttpResult<TeamDto>> SetCaptain(int teamId, int? memberId);
    Task<HttpResult<TeamDto>> SetPracticeWindows(int teamId, List<PracticeWindowDto> windows);
    Task<HttpResult<CopyTeamsResult>> Copy(int sourceSeasonId, int targetSeasonId);
    Task<HttpResult> Reorder(List<int> teamIds);

    Task<HttpResult<BookTeamPracticeResult>> BookPractice(int teamId, BookTeamPracticeModel model);
    Task<HttpResult> CancelPractice(int teamId, int bookingId);
    Task<HttpResult> SetPracticePlayers(int teamId, int bookingId, List<int> memberIds);
    Task<HttpResult> AnswerPractice(int teamId, int bookingId, int memberId, bool takesPart);

    Task<HttpResult<TeamMatchSetupDto>> GetMatchSetup(DateOnly date);
    Task<HttpResult<List<TeamMatchDto>>> GetMatches(int teamId);

    /// <summary>Plans (<paramref name="matchId"/> <c>null</c>) or changes a match; with <c>DryRun</c> only checks it.</summary>
    Task<HttpResult<SaveTeamMatchResult>> SaveMatch(int teamId, int? matchId, SaveTeamMatchModel model);
    Task<HttpResult> CancelMatch(int teamId, int matchId);
    Task<HttpResult> AnswerMatch(int teamId, int matchId, int memberId, TeamMatchAnswer? answer);
    Task<HttpResult<TeamMatchLineupDto>> GetLineup(int teamId, int matchId);
    Task<HttpResult<TeamMatchDto>> SetLineup(int teamId, int matchId, SetTeamMatchLineupModel model);
    Task<HttpResult<TeamMatchDto>> EndMatchEarly(int teamId, int matchId, List<int> courtIds);
    Task<HttpResult<List<TeamMatchDto>>> GetClubMatches(DateOnly from, DateOnly to);
    Task<HttpResult<TeamMatchDto>> GetClubMatch(int matchId);
}

/// <summary>
/// Teams of the club. Changes to a team replace that team on the loaded board right away, so dragging members around needs no reload.
/// </summary>
public class TeamsStore(ITeamsHttpClient httpClient) : SemaphoreStore, ITeamsStore
{
    public event Action? OnBoardChanged;
    public event Action? OnMyTeamsChanged;

    public TeamsBoardDto? Board { get; private set; }
    public List<MyTeamDto>? MyTeams { get; private set; }

    public Task LoadBoard(int seasonId) => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetBoard(seasonId, cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            Board = response.Dto;
            OnBoardChanged?.Invoke();
        }
    }, nameof(LoadBoard));

    public Task LoadMyTeams() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetMine(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            MyTeams = response.Dto;
            OnMyTeamsChanged?.Invoke();
        }
    }, nameof(LoadMyTeams));

    public Task<HttpResult<TeamDto>> Create(SaveTeamModel model)
        => SaveTeam(cancellationToken => httpClient.Create(model, cancellationToken), nameof(Create));

    public Task<HttpResult<TeamDto>> Update(int teamId, SaveTeamModel model)
        => SaveTeam(cancellationToken => httpClient.Update(teamId, model, cancellationToken), nameof(Update));

    public async Task<HttpResult<DeleteTeamResult>> Delete(int teamId, bool cancelUpcomingPractices)
    {
        var result = (HttpResult<DeleteTeamResult>)await RunInSavingContextAsync(async cancellationToken => await httpClient.Delete(teamId, cancelUpcomingPractices, cancellationToken), nameof(Delete));
        if (result.Success && Board is not null)
        {
            Board = Board with { Teams = Board.Teams.Where(t => t.Id != teamId).ToList() };
            OnBoardChanged?.Invoke();
        }

        return result;
    }

    public Task<HttpResult<TeamDto>> AddMembers(int teamId, List<int> memberIds)
        => SaveTeam(cancellationToken => httpClient.AddMembers(teamId, new TeamMembersModel { MemberIds = memberIds }, cancellationToken), nameof(AddMembers));

    public Task<HttpResult<TeamDto>> RemoveMember(int teamId, int memberId)
        => SaveTeam(cancellationToken => httpClient.RemoveMember(teamId, memberId, cancellationToken), nameof(RemoveMember));

    public async Task<HttpResult<List<TeamDto>>> MoveMember(int fromTeamId, int toTeamId, int memberId)
    {
        var result = (HttpResult<List<TeamDto>>)await RunInSavingContextAsync(
            async cancellationToken => await httpClient.MoveMember(fromTeamId, memberId, new MoveTeamMemberModel { ToTeamId = toTeamId }, cancellationToken), nameof(MoveMember));
        if (result is { Success: true, Dto: not null })
            Replace(result.Dto.ToArray());
        return result;
    }

    public Task<HttpResult<TeamDto>> SetCaptain(int teamId, int? memberId)
        => SaveTeam(cancellationToken => httpClient.SetCaptain(teamId, new SetTeamCaptainModel { MemberId = memberId }, cancellationToken), nameof(SetCaptain));

    public Task<HttpResult<TeamDto>> SetPracticeWindows(int teamId, List<PracticeWindowDto> windows)
        => SaveTeam(cancellationToken => httpClient.SetPracticeWindows(teamId, new SetPracticeWindowsModel { Windows = windows }, cancellationToken), nameof(SetPracticeWindows));

    public async Task<HttpResult<CopyTeamsResult>> Copy(int sourceSeasonId, int targetSeasonId)
        => (HttpResult<CopyTeamsResult>)await RunInSavingContextAsync(
            async cancellationToken => await httpClient.Copy(new CopyTeamsModel { SourceSeasonId = sourceSeasonId, TargetSeasonId = targetSeasonId }, cancellationToken), nameof(Copy));

    public async Task<HttpResult> Reorder(List<int> teamIds)
    {
        var result = await RunInSavingContextAsync(async cancellationToken => await httpClient.Reorder(new ReorderTeamsModel { TeamIds = teamIds }, cancellationToken), nameof(Reorder));
        if (result.Success && Board is not null)
        {
            Board = Board with
            {
                Teams = Board.Teams.OrderBy(t => teamIds.IndexOf(t.Id) is var i and >= 0 ? i : int.MaxValue).Select((t, i) => t with { SortOrder = i }).ToList(),
            };
            OnBoardChanged?.Invoke();
        }

        return result;
    }

    public async Task<HttpResult<BookTeamPracticeResult>> BookPractice(int teamId, BookTeamPracticeModel model)
        => (HttpResult<BookTeamPracticeResult>)await RunInSavingContextAsync(async cancellationToken => await httpClient.BookPractice(teamId, model, cancellationToken), nameof(BookPractice));

    public Task<HttpResult> CancelPractice(int teamId, int bookingId)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.CancelPractice(teamId, bookingId, cancellationToken), nameof(CancelPractice));

    public Task<HttpResult> SetPracticePlayers(int teamId, int bookingId, List<int> memberIds)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.SetPracticePlayers(teamId, bookingId, new SetPracticePlayersModel { MemberIds = memberIds }, cancellationToken), nameof(SetPracticePlayers));

    public Task<HttpResult> AnswerPractice(int teamId, int bookingId, int memberId, bool takesPart)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.AnswerPractice(teamId, bookingId, memberId, takesPart, cancellationToken), nameof(AnswerPractice));

    // Matches: the pages reload what they show after a change (my teams, the team's list, the overview)

    public async Task<HttpResult<TeamMatchSetupDto>> GetMatchSetup(DateOnly date)
        => await httpClient.GetMatchSetup(date);

    public async Task<HttpResult<List<TeamMatchDto>>> GetMatches(int teamId)
        => await httpClient.GetMatches(teamId);

    public async Task<HttpResult<SaveTeamMatchResult>> SaveMatch(int teamId, int? matchId, SaveTeamMatchModel model)
        => model.DryRun
            // A check runs while the user types: it doesn't block saving
            ? await httpClient.SaveMatch(teamId, matchId, model)
            : (HttpResult<SaveTeamMatchResult>)await RunInSavingContextAsync(async cancellationToken => await httpClient.SaveMatch(teamId, matchId, model, cancellationToken), nameof(SaveMatch));

    public Task<HttpResult> CancelMatch(int teamId, int matchId)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.CancelMatch(teamId, matchId, cancellationToken), nameof(CancelMatch));

    public Task<HttpResult> AnswerMatch(int teamId, int matchId, int memberId, TeamMatchAnswer? answer)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.AnswerMatch(teamId, matchId, memberId, answer, cancellationToken), nameof(AnswerMatch));

    public async Task<HttpResult<TeamMatchLineupDto>> GetLineup(int teamId, int matchId)
        => await httpClient.GetLineup(teamId, matchId);

    public async Task<HttpResult<TeamMatchDto>> SetLineup(int teamId, int matchId, SetTeamMatchLineupModel model)
        => (HttpResult<TeamMatchDto>)await RunInSavingContextAsync(async cancellationToken => await httpClient.SetLineup(teamId, matchId, model, cancellationToken), nameof(SetLineup));

    public async Task<HttpResult<TeamMatchDto>> EndMatchEarly(int teamId, int matchId, List<int> courtIds)
        => (HttpResult<TeamMatchDto>)await RunInSavingContextAsync(
            async cancellationToken => await httpClient.EndMatchEarly(teamId, matchId, new EndTeamMatchEarlyModel { CourtIds = courtIds }, cancellationToken), nameof(EndMatchEarly));

    public async Task<HttpResult<List<TeamMatchDto>>> GetClubMatches(DateOnly from, DateOnly to)
        => await httpClient.GetClubMatches(from, to);

    public async Task<HttpResult<TeamMatchDto>> GetClubMatch(int matchId)
        => await httpClient.GetClubMatch(matchId);

    private async Task<HttpResult<TeamDto>> SaveTeam(Func<CancellationToken, Task<HttpResult<TeamDto>>> save, string name)
    {
        var result = (HttpResult<TeamDto>)await RunInSavingContextAsync(async cancellationToken => await save(cancellationToken), name);
        if (result is { Success: true, Dto: not null })
            Replace(result.Dto);
        return result;
    }

    private void Replace(params TeamDto[] teams)
    {
        if (Board is null)
            return;

        var list = Board.Teams.ToList();
        // A save that returns after the user switched the season doesn't belong on this board
        foreach (var team in teams.Where(t => t.SeasonId == Board.SeasonId))
        {
            var index = list.FindIndex(t => t.Id == team.Id);
            if (index >= 0)
                list[index] = team;
            else
                list.Add(team);
        }

        Board = Board with { Teams = list.OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToList() };
        OnBoardChanged?.Invoke();
    }
}
