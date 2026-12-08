using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Booking.Shared;
using Bookennis.Shared.Controller.Club;
using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Client.Services.Store.Club;

public interface IClubStore : ISemaphoreStore
{
    public List<PlayerResult> ClubPlayers { get; }
    public List<CourtResult> Courts { get; }
    public List<PlayModeDto> PlayModes { get; }
    public List<SeasonResult> Seasons { get; }
    public event Action OnDetailsChanged;
    public event Action OnCourtsDataChanged;
    public event Action OnPlayersDataChanged;
    public event Action OnPlayModesChanged;
    public event Action OnSeasonsChanged;
    public ClubInformationResult ClubDetails { get; }

    public Task LoadClubDetails();
    public Task<HttpResult> SaveClubDetails(ClubInformationModel model);
    public Task LoadPlayModes();
    public Task<HttpResult> AddPlayMode(PlayModeRequest request);
    public Task<HttpResult> UpdatePlayMode(int playModeId, PlayModeRequest request);
    public Task<HttpResult> DeletePlayMode(int playModeId);

    /// <summary>Upcoming bookings of the play mode on courts outside <paramref name="courtIds"/> (they are kept when it is limited).</summary>
    public Task<HttpResult<PlayModeCourtConflictsResult>> GetPlayModeCourtConflicts(int playModeId, List<int> courtIds);
    public Task LoadCourts();
    public Task<HttpResult> AddCourt(string courtName, string alias, bool isIndoor, Sport sport);
    public Task<HttpResult> UpdateCourt(int courtId, string courtName, string alias, DateTimeOffsetInterval? inactive, int sortOrder, bool isIndoor, Sport sport);

    /// <summary>Only a court that was never booked; the server refuses the others (<c>CourtHasBookings</c>).</summary>
    public Task<HttpResult> DeleteCourt(int courtId);
    public void ClearCourts();
    public Task LoadPlayers();
    public void ClearClubPlayers();
    public Task LoadSeasons();
    public Task<HttpResult> AddSeason(SeasonRequest request);
    public Task<HttpResult> UpdateSeason(int seasonId, SeasonRequest request);
    public Task<HttpResult> DeleteSeason(int seasonId);
}