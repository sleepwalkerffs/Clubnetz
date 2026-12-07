using Bookennis.Shared.Controller.Booking;
using Bookennis.Shared.Controller.Booking.Shared;
using Bookennis.Shared.Controller.Statistics;

namespace Bookennis.Client.Services.HttpClients.Bookings;

public interface IBookingsHttpClient
{
    public Task<HttpResult<BookingResult>> GetBooking(int bookingId, CancellationToken cancellationToken = default);
    public Task<HttpResult<GetBookingsResult>> GetBookings(int clubId, DateOnly dayFrom, DateOnly dayTo, CancellationToken cancellationToken = default);
    /// <summary>The play mode quotas of the signed-in member in the active season (the basis, no module).</summary>
    public Task<HttpResult<List<PlayModeQuotaEntry>>> GetMyPlayModeQuotas(CancellationToken cancellationToken = default);
    public Task<HttpResult<GetUpcomingBookingsResult>> GetUpcomingBookings(int amount, CancellationToken cancellationToken = default);
    public Task<HttpResult<BookCourtResult>> BookCourt(BookCourtModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<BookCourtsResult>> BookCourts(BookCourtsModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> EditBooking(int bookingId, EditBookingModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> DeleteBooking(int bookingId, CancellationToken cancellationToken = default);
    public Task<HttpResult<BookCourtResult>> BookRecurringCourt(BookRecurringCourtModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> EditRecurringBooking(int bookingId, EditRecurringBookingModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> DeleteRecurringBooking(int bookingId, DeleteRecurringBookingModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<RecurringBookingSeriesResult>> GetRecurringBookingSeries(int seriesId, CancellationToken cancellationToken = default);
}
