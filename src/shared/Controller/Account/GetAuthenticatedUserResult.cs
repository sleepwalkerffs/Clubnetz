namespace Bookennis.Shared.Controller.Account;

/// <param name="Id">The id of the signed-in user.</param>
/// <param name="FirstName">The first name of the user.</param>
/// <param name="LastName">The last name of the user.</param>
/// <param name="Email">The email address the user signs in with.</param>
/// <param name="Name">The display name of the user.</param>
/// <param name="Roles">The application roles of the user (e.g. Administrator).</param>
/// <param name="ImpersonatorName">The application administrator who is signed in as this user, if any.</param>
public record GetAuthenticatedUserResult(int Id, string FirstName, string LastName, string Email, string Name, string[] Roles, string? ImpersonatorName = null);
