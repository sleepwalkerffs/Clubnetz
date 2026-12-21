using Bookennis.Client.Services.HttpClients.ClubProfile;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Client.Services.Store.Profile.Models;
using Bookennis.Shared.Controller.ClubProfile;
using Bookennis.Shared.Controller.Shared;
using Microsoft.JSInterop;

namespace Bookennis.Client.Services.Store.ClubProfile;

public class ClubProfileStore(IClubProfileHttpClient clubProfileHttpClient, IJSRuntime jsRuntime) : SemaphoreStore, IClubProfileStore
{
    public event Action? OnClubProfileChanged;
    public event Action? OnBookingOptionsChanged;
    public bool Loaded { get; private set; }
    public bool IsClubProfileLoaded { get; private set; }
    public int SelectedClubId => SelectedClub?.ClubId ?? throw new ArgumentException("No club selected");
    public int MemberId => SelectedClub?.MemberId ?? throw new ArgumentException("No club selected");
    public MemberRole[] Roles => SelectedClub?.MemberRole ?? throw new ArgumentException("No club selected");
    public ClubProfileModel? SelectedClub { get; private set; }
    public bool IsSupportMode => SelectedClub?.IsSupportMode ?? false;
    public bool IsActiveMember => SelectedClub?.IsActiveMember ?? true;
    public bool IsInTeam => SelectedClub?.IsInTeam ?? false;
    public bool HasTeams => SelectedClub?.HasTeams ?? false;
    public bool HasPermission(Bookennis.Shared.Controller.Permissions.Permission permission) => SelectedClub?.Permissions.Contains(permission) ?? false;

    public bool HasPermission(Bookennis.Shared.Controller.Permissions.Permission permission, Bookennis.Shared.Controller.Permissions.PermissionResourceType resourceType, int resourceId)
        => HasPermission(permission)
           && SelectedClub!.PermissionScopes.Where(s => s.Permission == permission && s.ResourceType == resourceType).All(s => s.Allows(resourceId));
    public bool HasModule(Bookennis.Shared.Controller.Billing.ClubModule module) => SelectedClub?.Modules.Contains(module) ?? false;
    public bool HasBasis => SelectedClub?.HasBasis ?? true;
    public bool IsClubDeactivated => (SelectedClub?.IsDeactivated ?? false) && !IsSupportMode;
    public bool IsClubLocked => (!HasBasis || IsClubDeactivated) && !IsSupportMode;

    public GetBookingOptionsResult? BookingOptions { get; private set; }

    private (int ClubId, Task Load)? runningLoad;

    // The app and the club layout load the club when the app starts: a load of the same club that is running is shared (a second one
    // would cancel it, see LoadProfileAsync). Another club cancels it as before.
    public Task LoadClubProfile(int clubId)
        => runningLoad is { Load.IsCompleted: false } running && running.ClubId == clubId
            ? running.Load
            : (runningLoad = (clubId, LoadClub(clubId))).Value.Load;

    private Task LoadClub(int clubId)
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            IsClubProfileLoaded = false;
            Loaded = false;
            var memberResponse = await clubProfileHttpClient.GetClubProfile(clubId, cancellationToken);

            if (memberResponse is { Success: true, Dto: not null })
            {
                SelectedClub = new ClubProfileModel
                {
                    ClubId = clubId,
                    MemberId = memberResponse.Dto.MemberId,
                    MemberRole = memberResponse.Dto.Role,
                    ClubName = memberResponse.Dto.ClubName,
                    IsSupportMode = memberResponse.Dto.IsSupportMode,
                    IsActiveMember = memberResponse.Dto.IsActiveMember,
                    IsInTeam = memberResponse.Dto.IsInTeam,
                    HasTeams = memberResponse.Dto.HasTeams,
                    Permissions = memberResponse.Dto.Permissions,
                    PermissionScopes = memberResponse.Dto.PermissionScopes,
                    TimeZoneId = memberResponse.Dto.TimeZoneId,
                    Country = memberResponse.Dto.Country,
                    Currency = memberResponse.Dto.Currency,
                    MainSport = memberResponse.Dto.MainSport,
                    Modules = memberResponse.Dto.Modules,
                    HasBasis = memberResponse.Dto.HasBasis,
                    IsDeactivated = memberResponse.Dto.IsDeactivated,
                };

                // The whole app runs on the club's clock and formats (see ClubRegion), before anything of the club renders
                ClubRegion.Apply(jsRuntime, SelectedClub.TimeZoneId, SelectedClub.Country, SelectedClub.Currency);
                // Its words (courts or tables) and icons are set by ClubWithStoreLayout: the profile also loads on admin pages, which speak of courts

                OnClubProfileChanged?.Invoke();
                IsClubProfileLoaded = true;
                Loaded = true;
            }
        }, nameof(LoadClubProfile));



    public Task LoadBookingOptions()
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            IsClubProfileLoaded = false;
            var memberResponse = await clubProfileHttpClient.GetBookingOptions(cancellationToken);

            if (memberResponse is { Success: true, Dto: not null })
            {
                BookingOptions = memberResponse.Dto;
                OnBookingOptionsChanged?.Invoke();
            }
        }, nameof(LoadBookingOptions));
}