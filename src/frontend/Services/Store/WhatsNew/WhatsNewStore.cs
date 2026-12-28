using System.Globalization;
using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.WhatsNew;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Client.Services.Store.ClubProfile;
using Bookennis.Shared.Controller.Shared;
using Bookennis.Shared.Controller.WhatsNew;

namespace Bookennis.Client.Services.Store.WhatsNew;

/// <summary>
/// "What's new": the published release notes. They are the same for everybody; <see cref="WhatsNewVisibility"/> picks what the reader
/// sees with their role in the open club.
/// </summary>
public interface IWhatsNewStore : ISemaphoreStore
{
    event Action? OnChanged;

    /// <summary>Newest first; empty until loaded.</summary>
    IReadOnlyList<WhatsNewReleaseDto> Releases { get; }

    bool IsLoaded { get; }

    Task Load();

    /// <summary>The loaded releases count as read (the mark in the menu and the card on "My club" go away).</summary>
    Task<HttpResult> MarkSeen();
}

public sealed class WhatsNewStore(IWhatsNewHttpClient httpClient) : SemaphoreStore, IWhatsNewStore
{
    private List<WhatsNewReleaseDto> releases = [];

    public event Action? OnChanged;

    public IReadOnlyList<WhatsNewReleaseDto> Releases => releases;

    public bool IsLoaded { get; private set; }

    public Task Load()
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            var result = await httpClient.Get(cancellationToken);
            if (!result.Success || result.Dto is null)
                return;

            releases = result.Dto.Releases;
            IsLoaded = true;
            OnChanged?.Invoke();
        }, nameof(Load));

    public Task<HttpResult> MarkSeen()
        => RunInSavingContextAsync(async cancellationToken =>
        {
            // Only what is on the screen: a release published since the load stays new
            var result = await httpClient.MarkSeen(releases.Count > 0 ? releases.Max(r => r.PublishedAt) : (DateTimeOffset?)null, cancellationToken);
            if (result.Success)
            {
                releases = releases.Select(r => r with { IsUnread = false }).ToList();
                OnChanged?.Invoke();
            }

            return result;
        }, nameof(MarkSeen));
}

/// <summary>
/// Which entries of the release notes a reader sees in the open club. Only a filter for relevance (the notes are public): a member does
/// not read about the VAT report, a treasurer does.
/// </summary>
public static class WhatsNewVisibility
{
    /// <summary>The people who run a club. Keep equal to <c>ProductReleaseRecipients.StaffRoles</c> of the API (who gets the email).</summary>
    private static readonly MemberRole[] StaffRoles =
    [
        MemberRole.Admin, MemberRole.Maintainer, MemberRole.Treasurer, MemberRole.SportsDirector, MemberRole.YouthSportsDirector, MemberRole.Trainer,
        MemberRole.Auditor,
    ];

    public static bool IsAdmin(IClubProfileStore club) => club.IsSupportMode || club.Roles.Contains(MemberRole.Admin);

    public static bool IsVisible(WhatsNewEntryDto entry, IClubProfileStore club)
    {
        if (IsAdmin(club))
            return true;
        if (entry.Audience == ReleaseAudience.Admins)
            return false;
        if (entry.Audience == ReleaseAudience.Staff && !club.Roles.Any(StaffRoles.Contains))
            return false;
        if (entry.Permissions.Count > 0 && !entry.Permissions.Any(club.HasPermission))
            return false;

        // A feature of a module the club does not have: only the admins read about it (they can book the module)
        return !IsModuleMissing(entry, club);
    }

    public static bool IsModuleMissing(WhatsNewEntryDto entry, IClubProfileStore club)
        => entry.Module is { } module && !club.HasModule(module);

    public static List<WhatsNewEntryDto> VisibleEntries(WhatsNewReleaseDto release, IClubProfileStore club)
        => release.Entries.Where(e => IsVisible(e, club)).ToList();

    /// <summary>The releases with something for the reader that they have not seen yet.</summary>
    public static List<WhatsNewReleaseDto> Unread(IWhatsNewStore store, IClubProfileStore club)
        => club.SelectedClub is null
            ? []
            : store.Releases.Where(r => r.IsUnread && r.Entries.Any(e => IsVisible(e, club))).ToList();

    public static bool IsGerman => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    public static string Title(WhatsNewEntryDto entry) => IsGerman ? entry.TitleDe : entry.TitleEn;

    public static string Text(WhatsNewEntryDto entry) => IsGerman ? entry.TextDe : entry.TextEn;

    /// <summary>"unreleased" is the version of a release that has none.</summary>
    public static bool HasVersion(string version) => version != "unreleased";

    public static string Url(int clubId) => $"/clubs/{clubId}/whats-new";
}
