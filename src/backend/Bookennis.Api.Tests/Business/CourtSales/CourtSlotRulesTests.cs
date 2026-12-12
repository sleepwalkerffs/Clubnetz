using Bookennis.Api.Business.CourtSales;
using Bookennis.Domain.CourtSales;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.CourtSales;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.CourtSales;

/// <summary>The checks of a slot that need no database: start on the club's full or half hour, length, how far ahead.</summary>
public class CourtSlotRulesTests
{
    private static CourtSaleSettings Settings(string timeZoneId)
    {
        var settings = new CourtSaleSettings(1);
        settings.Update(new CourtSaleSettings.SettingsData(true, 1, timeZoneId, 120, 14, 1));
        return settings;
    }

    private static DateTimeOffsetInterval LocalSlot(string timeZoneId, int hour, int minute, int minutes = 60)
    {
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var day = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(3).AddHours(hour).AddMinutes(minute), DateTimeKind.Unspecified);
        var from = new DateTimeOffset(day, timeZone.GetUtcOffset(day));
        return new DateTimeOffsetInterval(from.ToUniversalTime(), from.AddMinutes(minutes).ToUniversalTime());
    }

    [Theory]
    [InlineData("Europe/Vienna")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Kolkata")]
    [InlineData("Asia/Kathmandu")]
    public void SlotOnAFullOrHalfHourOfTheClub_IsValid(string timeZoneId)
    {
        CourtSlotRules.Check(Settings(timeZoneId), LocalSlot(timeZoneId, 17, 0), DateTimeOffset.UtcNow).Should().BeNull();
        CourtSlotRules.Check(Settings(timeZoneId), LocalSlot(timeZoneId, 17, 30), DateTimeOffset.UtcNow).Should().BeNull();
    }

    [Theory]
    [InlineData("Europe/Vienna")]
    [InlineData("Asia/Kathmandu")]
    public void SlotOffTheClubsHalfHours_IsInvalid(string timeZoneId)
    {
        CourtSlotRules.Check(Settings(timeZoneId), LocalSlot(timeZoneId, 17, 15), DateTimeOffset.UtcNow).Should().Be(CourtSaleQuoteUnavailableReason.InvalidDuration);
        CourtSlotRules.Check(Settings(timeZoneId), LocalSlot(timeZoneId, 17, 0, 45), DateTimeOffset.UtcNow).Should().Be(CourtSaleQuoteUnavailableReason.InvalidDuration);
        CourtSlotRules.Check(Settings(timeZoneId), LocalSlot(timeZoneId, 17, 0, 150), DateTimeOffset.UtcNow).Should().Be(CourtSaleQuoteUnavailableReason.InvalidDuration);
    }
}
