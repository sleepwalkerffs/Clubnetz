using Bookennis.Shared.Controller.Booking.Shared;

namespace Bookennis.Client.Utils;

public static class BookingExtensions
{
    public static List<BookingResult> AsLocalTime(this List<BookingResult> bookings)
        => bookings;//.ConvertAll(booking => booking.AsLocalTime());

    public static BookingResult AsLocalTime(this BookingResult booking)
        => booking;// with { From = booking.From.ToLocalTime(), To = booking.To.ToLocalTime() };

    /// <summary>What a calendar shows on a booking: a match of a team ("🏆 Herren 1 – TC Gegner"), a team practice or the play mode.</summary>
    public static string Title(this BookingResult booking)
        => booking switch
        {
            { TeamName: { } team, TeamMatchOpponent: { } opponent } => $"🏆 {team} – {opponent}",
            { TeamName: { } team } => $"👥 {team}",
            _ => booking.PlayMode.Name,
        };
}
