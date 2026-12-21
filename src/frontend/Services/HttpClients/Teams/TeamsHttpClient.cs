using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Teams;

namespace Bookennis.Client.Services.HttpClients.Teams;

public interface ITeamsHttpClient
{
    Task<HttpResult<TeamsBoardDto>> GetBoard(int seasonId, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> Create(SaveTeamModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> Update(int teamId, SaveTeamModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<DeleteTeamResult>> Delete(int teamId, bool cancelUpcomingPractices, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> AddMembers(int teamId, TeamMembersModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> RemoveMember(int teamId, int memberId, CancellationToken cancellationToken = default);
    Task<HttpResult<List<TeamDto>>> MoveMember(int teamId, int memberId, MoveTeamMemberModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> SetCaptain(int teamId, SetTeamCaptainModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamDto>> SetPracticeWindows(int teamId, SetPracticeWindowsModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<CopyTeamsResult>> Copy(CopyTeamsModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> Reorder(ReorderTeamsModel model, CancellationToken cancellationToken = default);

    Task<HttpResult<List<MyTeamDto>>> GetMine(CancellationToken cancellationToken = default);
    Task<HttpResult<MyTeamDto>> GetPractice(int teamId, CancellationToken cancellationToken = default);
    Task<HttpResult<BookTeamPracticeResult>> BookPractice(int teamId, BookTeamPracticeModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> CancelPractice(int teamId, int bookingId, CancellationToken cancellationToken = default);
    Task<HttpResult> SetPracticePlayers(int teamId, int bookingId, SetPracticePlayersModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> AnswerPractice(int teamId, int bookingId, int memberId, bool takesPart, CancellationToken cancellationToken = default);

    Task<HttpResult<TeamMatchSetupDto>> GetMatchSetup(DateOnly date, CancellationToken cancellationToken = default);
    Task<HttpResult<List<TeamMatchDto>>> GetMatches(int teamId, CancellationToken cancellationToken = default);
    Task<HttpResult<SaveTeamMatchResult>> SaveMatch(int teamId, int? matchId, SaveTeamMatchModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> CancelMatch(int teamId, int matchId, CancellationToken cancellationToken = default);
    Task<HttpResult> AnswerMatch(int teamId, int matchId, int memberId, TeamMatchAnswer? answer, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamMatchLineupDto>> GetLineup(int teamId, int matchId, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamMatchDto>> SetLineup(int teamId, int matchId, SetTeamMatchLineupModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<TeamMatchDto>> EndMatchEarly(int teamId, int matchId, EndTeamMatchEarlyModel model, CancellationToken cancellationToken = default);

    /// <summary>The matches of all teams of the club between the local dates (the overview).</summary>
    Task<HttpResult<List<TeamMatchDto>>> GetClubMatches(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary>One match of the club, as the overview shows it.</summary>
    Task<HttpResult<TeamMatchDto>> GetClubMatch(int matchId, CancellationToken cancellationToken = default);
}

public class TeamsHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : ITeamsHttpClient
{
    public async Task<HttpResult<TeamsBoardDto>> GetBoard(int seasonId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"?seasonId={seasonId}", cancellationToken)).AsHttpResult<TeamsBoardDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> Create(SaveTeamModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("", model, jsonOptions, cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> Update(int teamId, SaveTeamModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}", model, jsonOptions, cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<DeleteTeamResult>> Delete(int teamId, bool cancelUpcomingPractices, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"{teamId}?cancelUpcomingPractices={cancelUpcomingPractices}", cancellationToken)).AsHttpResult<DeleteTeamResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> AddMembers(int teamId, TeamMembersModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"{teamId}/members", model, jsonOptions, cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> RemoveMember(int teamId, int memberId, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"{teamId}/members/{memberId}", cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<List<TeamDto>>> MoveMember(int teamId, int memberId, MoveTeamMemberModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"{teamId}/members/{memberId}/move", model, jsonOptions, cancellationToken)).AsHttpResult<List<TeamDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> SetCaptain(int teamId, SetTeamCaptainModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}/captain", model, jsonOptions, cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamDto>> SetPracticeWindows(int teamId, SetPracticeWindowsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}/practice-windows", model, jsonOptions, cancellationToken)).AsHttpResult<TeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<CopyTeamsResult>> Copy(CopyTeamsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("copy", model, jsonOptions, cancellationToken)).AsHttpResult<CopyTeamsResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult> Reorder(ReorderTeamsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("order", model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<List<MyTeamDto>>> GetMine(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("mine", cancellationToken)).AsHttpResult<List<MyTeamDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<MyTeamDto>> GetPractice(int teamId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"{teamId}/practice", cancellationToken)).AsHttpResult<MyTeamDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<BookTeamPracticeResult>> BookPractice(int teamId, BookTeamPracticeModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"{teamId}/practices", model, jsonOptions, cancellationToken)).AsHttpResult<BookTeamPracticeResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult> CancelPractice(int teamId, int bookingId, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"{teamId}/practices/{bookingId}", cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> SetPracticePlayers(int teamId, int bookingId, SetPracticePlayersModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}/practices/{bookingId}/players", model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> AnswerPractice(int teamId, int bookingId, int memberId, bool takesPart, CancellationToken cancellationToken = default)
    {
        var url = $"{teamId}/practices/{bookingId}/players/{memberId}";
        var response = takesPart ? await httpClient.PostAsync(url, null, cancellationToken) : await httpClient.DeleteAsync(url, cancellationToken);
        return await response.AsHttpResult(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult<TeamMatchSetupDto>> GetMatchSetup(DateOnly date, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"match-setup?date={date:yyyy-MM-dd}", cancellationToken)).AsHttpResult<TeamMatchSetupDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<List<TeamMatchDto>>> GetMatches(int teamId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"{teamId}/matches", cancellationToken)).AsHttpResult<List<TeamMatchDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<SaveTeamMatchResult>> SaveMatch(int teamId, int? matchId, SaveTeamMatchModel model, CancellationToken cancellationToken = default)
    {
        var response = matchId is { } id
            ? await httpClient.PutAsJsonAsync($"{teamId}/matches/{id}", model, jsonOptions, cancellationToken)
            : await httpClient.PostAsJsonAsync($"{teamId}/matches", model, jsonOptions, cancellationToken);
        return await response.AsHttpResult<SaveTeamMatchResult>(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult> CancelMatch(int teamId, int matchId, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"{teamId}/matches/{matchId}", cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> AnswerMatch(int teamId, int matchId, int memberId, TeamMatchAnswer? answer, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}/matches/{matchId}/answers/{memberId}", new AnswerTeamMatchModel { Answer = answer }, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamMatchLineupDto>> GetLineup(int teamId, int matchId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"{teamId}/matches/{matchId}/lineup", cancellationToken)).AsHttpResult<TeamMatchLineupDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamMatchDto>> SetLineup(int teamId, int matchId, SetTeamMatchLineupModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"{teamId}/matches/{matchId}/lineup", model, jsonOptions, cancellationToken)).AsHttpResult<TeamMatchDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamMatchDto>> EndMatchEarly(int teamId, int matchId, EndTeamMatchEarlyModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"{teamId}/matches/{matchId}/end", model, jsonOptions, cancellationToken)).AsHttpResult<TeamMatchDto>(jsonOptions, cancellationToken);

    // The overview has its own controller next to the teams
    public async Task<HttpResult<List<TeamMatchDto>>> GetClubMatches(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"../TeamMatches?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", cancellationToken)).AsHttpResult<List<TeamMatchDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TeamMatchDto>> GetClubMatch(int matchId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"../TeamMatches/{matchId}", cancellationToken)).AsHttpResult<TeamMatchDto>(jsonOptions, cancellationToken);
}
