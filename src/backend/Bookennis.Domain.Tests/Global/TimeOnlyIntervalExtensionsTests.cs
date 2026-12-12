using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Global;

public class TimeOnlyIntervalExtensionsTests
{
    [Fact]
    public void ContainsReturnsFalseOnBorder()
    {
        var interval = new TimeOnlyInterval(new TimeOnly(16, 0, 0), new TimeOnly(17, 0, 0));

        var timestamp = new DateTimeOffset(2024, 6, 23, 16, 0, 0, TimeSpan.Zero);

        interval.Contains(timestamp).Should().BeFalse();
    }
    [Theory]
    [InlineData(7, 22, 18, 22, true)] // prime time until closing
    [InlineData(7, 0, 18, 0, true)] // both until midnight
    [InlineData(7, 0, 18, 22, true)]
    [InlineData(7, 22, 18, 0, false)] // prime time until midnight, closing at 22:00
    [InlineData(7, 22, 18, 23, false)]
    [InlineData(8, 22, 7, 20, false)]
    [InlineData(7, 22, 7, 22, true)]
    public void ContainsInterval_IncludesTheBordersAndMidnight(int openFrom, int openTo, int primeFrom, int primeTo, bool expected)
    {
        var opening = new TimeOnlyInterval(new TimeOnly(openFrom, 0), new TimeOnly(openTo, 0));
        var prime = new TimeOnlyInterval(new TimeOnly(primeFrom, 0), new TimeOnly(primeTo, 0));

        opening.Contains(prime).Should().Be(expected);
    }

    [Theory]
    [InlineData(20, 0, 21, 22, true)] // prime time until midnight
    [InlineData(20, 0, 18, 20, false)]
    [InlineData(20, 0, 23, 0, true)] // booking until midnight
    [InlineData(18, 20, 20, 0, false)]
    [InlineData(18, 20, 19, 0, true)]
    public void Intersects_UnderstandsMidnightAsTheEndOfTheDay(int primeFrom, int primeTo, int bookingFrom, int bookingTo, bool expected)
    {
        var prime = new TimeOnlyInterval(new TimeOnly(primeFrom, 0), new TimeOnly(primeTo, 0));
        var booking = new TimeOnlyInterval(new TimeOnly(bookingFrom, 0), new TimeOnly(bookingTo, 0));

        prime.Intersects(booking).Should().Be(expected);
    }
}
