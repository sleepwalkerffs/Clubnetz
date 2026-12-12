using Microsoft.AspNetCore.Authorization;

namespace Bookennis.Api.Infrastructure.Authorization.Requirements;

/// <summary>The member may manage some teams: every team (<c>TeamsManage</c>) or youth teams (<c>YouthTeamsManage</c>).</summary>
public class TeamManagerRequirement : IAuthorizationRequirement;

/// <summary>Resource: the member may manage this team.</summary>
public class ManagesTeamRequirement : IAuthorizationRequirement;

/// <summary>Resource: the member may book practice for this team (its captain or a manager of it).</summary>
public class BooksTeamPracticeRequirement : IAuthorizationRequirement;
