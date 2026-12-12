using System.Diagnostics.CodeAnalysis;

namespace Bookennis.Global.Intervals;

public static class TimeOnlyIntervalExtensions
{
    public static bool Contains(this TimeOnlyInterval interval, DateTimeOffset dateTimeOffset)
        => interval.From < TimeOnly.FromDateTime(dateTimeOffset.DateTime) && TimeOnly.FromDateTime(dateTimeOffset.DateTime) < interval.To;

    public static bool Contains(this TimeOnlyInterval interval, TimeOnly time)
        => interval.From < time && time < interval.To;

    /// <summary>Whether the intervals share time. <c>To</c> = 00:00 (<see cref="TimeOnlyInterval.EndOfDay"/>) is midnight at the end of the day.</summary>
    public static bool Intersects(this TimeOnlyInterval section, TimeOnlyInterval intersects)
        => section.From.ToTimeSpan() < intersects.End() && section.End() > intersects.From.ToTimeSpan();

    public static bool Overlaps(this TimeOnlyInterval section, TimeOnlyInterval overlaps)
        => section.From < overlaps.From && section.To > overlaps.To;

    /// <summary>
    /// Whether <paramref name="section"/> lies within <paramref name="interval"/>, the borders included (prime time may end when the club closes).
    /// <c>To</c> = 00:00 (<see cref="TimeOnlyInterval.EndOfDay"/>) is midnight at the end of the day.
    /// </summary>
    public static bool Contains(this TimeOnlyInterval interval, TimeOnlyInterval section)
        => section.From >= interval.From && section.End() <= interval.End();

    /// <summary>The end as the time since the start of the day: 24 hours for <see cref="TimeOnlyInterval.EndOfDay"/>.</summary>
    public static TimeSpan End(this TimeOnlyInterval interval)
        => interval.To == TimeOnlyInterval.EndOfDay ? TimeSpan.FromHours(24) : interval.To.ToTimeSpan();

    public static TimeSpan GetDifference(this TimeOnlyInterval interval)
        => interval.To == TimeOnlyInterval.EndOfDay ? interval.From == TimeOnlyInterval.EndOfDay ? TimeSpan.FromHours(24) : TimeSpan.FromHours(24) - interval.From.ToTimeSpan() : interval.To - interval.From;

    public static bool TryCreateTimeOnlyInterval(TimeOnly from, TimeOnly to, [NotNullWhen(true)] out TimeOnlyInterval? interval)
    {
        interval = null;
        try
        {
            interval = new TimeOnlyInterval(from, to);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    public static bool TryCreateTimeOnlyInterval(TimeSpan from, TimeSpan to, [NotNullWhen(true)] out TimeOnlyInterval? interval)
        => TryCreateTimeOnlyInterval(TimeOnly.FromTimeSpan(from), TimeOnly.FromTimeSpan(to), out interval);
}