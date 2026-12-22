using Bookennis.Domain.Permissions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Bookennis.Api.Data.EntityConfigurations;

/// <summary>
/// Permissions are stored by name. A name this version does not know (a row written by a newer version: while a release
/// starts, or after going back to the previous image) must give nobody anything. The built-in conversion would read it
/// as the first value of the enum, <see cref="Permission.MembersView"/>, and so open the member list.
/// </summary>
public sealed class PermissionTextConverter() : ValueConverter<Permission, string>(permission => permission.ToString(), text => Parse(text))
{
    /// <summary>What an unknown name becomes: no check asks for it, so it gives nothing.</summary>
    public const Permission Unknown = (Permission)(-1);

    public static Permission Parse(string text)
        => Enum.TryParse<Permission>(text, ignoreCase: false, out var permission) && Enum.IsDefined(permission) ? permission : Unknown;
}
