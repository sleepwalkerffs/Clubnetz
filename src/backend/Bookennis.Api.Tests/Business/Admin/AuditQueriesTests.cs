using Bookennis.Api.Business.Admin.Audit;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Shared.Controller.Admin.Audit;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Admin;

public class AuditQueriesTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private static readonly DateTime Now = new(2026, 11, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetAuditEvents_PagesNewestFirst_WithoutGapsOrDuplicates()
    {
        for (var i = 0; i < 7; i++)
            await Write(new AuditEvent { Action = $"A{i}", Kind = AuditEventKind.Read, OccurredAt = Now.AddMinutes(i) });
        // Two entries in the same moment: the id decides
        await Write(new AuditEvent { Action = "Same1", Kind = AuditEventKind.Read, OccurredAt = Now.AddMinutes(3) });

        var seen = new List<string>();
        string? cursor = null;
        do
        {
            var page = await SendAsync(new GetAuditEvents(new AuditEventFilter { PageSize = 3, Cursor = cursor, Kinds = [AuditEventKind.Read] }));
            seen.AddRange(page.Items.Select(i => i.Action));
            cursor = page.NextCursor;
        } while (cursor is not null);

        seen.Should().Equal("A6", "A5", "A4", "Same1", "A3", "A2", "A1", "A0");
    }

    [Fact]
    public async Task GetAuditEvents_Filters()
    {
        var correlation = Guid.NewGuid();
        await Write(new AuditEvent { Action = "Login", Kind = AuditEventKind.Security, Outcome = AuditOutcome.Failed, SubjectUserId = 5, IpAddress = "10.1.2.3", ErrorCode = "InvalidCredentials" });
        await Write(new AuditEvent { Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, EntityType = "Court", EntityId = "7", ClubId = 1, ActorUserId = 5, CorrelationId = correlation });
        await Write(new AuditEvent { Action = "UpdateCourt", Kind = AuditEventKind.Command, ClubId = 1, ActorUserId = 6, ImpersonatorUserId = 5, CorrelationId = correlation });
        await Write(new AuditEvent { Action = "GetMembers", Kind = AuditEventKind.Read, ClubId = 2, ApiKeyId = 3, OccurredAt = Now.AddDays(-40) });

        (await Actions(new AuditEventFilter { UserId = 5 })).Should().BeEquivalentTo("Login", AuditChangeCollector.Modified, "UpdateCourt");
        (await Actions(new AuditEventFilter { Kinds = [AuditEventKind.Security, AuditEventKind.Read] })).Should().BeEquivalentTo("Login", "GetMembers");
        (await Actions(new AuditEventFilter { Outcomes = [AuditOutcome.Failed] })).Should().Equal("Login");
        (await Actions(new AuditEventFilter { ClubId = 1 })).Should().BeEquivalentTo(AuditChangeCollector.Modified, "UpdateCourt");
        (await Actions(new AuditEventFilter { EntityType = "Court", EntityId = "7" })).Should().Equal(AuditChangeCollector.Modified);
        (await Actions(new AuditEventFilter { Action = "UpdateCourt" })).Should().Equal("UpdateCourt");
        (await Actions(new AuditEventFilter { ImpersonatedOnly = true })).Should().Equal("UpdateCourt");
        (await Actions(new AuditEventFilter { ApiKeyOnly = true })).Should().Equal("GetMembers");
        (await Actions(new AuditEventFilter { CorrelationId = correlation })).Should().BeEquivalentTo(AuditChangeCollector.Modified, "UpdateCourt");
        (await Actions(new AuditEventFilter { From = Now.AddDays(-7) })).Should().NotContain("GetMembers");
        (await Actions(new AuditEventFilter { To = Now.AddDays(-7) })).Should().Equal("GetMembers");
    }

    [Theory]
    [InlineData("10.1.2", "Login")]
    [InlineData("invalidcred", "Login")]
    [InlineData("court", "Modified")]
    [InlineData("100%_", null)]
    public async Task GetAuditEvents_SearchesTheTextColumns(string search, string? expected)
    {
        await Write(new AuditEvent { Action = "Login", Kind = AuditEventKind.Security, IpAddress = "10.1.2.3", ErrorCode = "InvalidCredentials" });
        await Write(new AuditEvent { Action = AuditChangeCollector.Modified, Kind = AuditEventKind.Security, EntityType = "Court", EntityId = "7" });

        var actions = await Actions(new AuditEventFilter { Search = search, Kinds = [AuditEventKind.Security] });

        if (expected is null)
            actions.Should().BeEmpty("% and _ are no wildcards");
        else
            actions.Should().Equal(expected);
    }

    [Fact]
    public async Task GetAuditEvent_ReturnsTheChangesAndTheRestOfTheRequest_WithClubNames()
    {
        var (clubId, clubName) = Query(ctx => (ctx.TestData().Club.Id, ctx.TestData().Club.Name));
        var correlation = Guid.NewGuid();
        await Write(new AuditEvent { Action = "UpdateCourt", Kind = AuditEventKind.Command, CorrelationId = correlation, ClubId = clubId });
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, CorrelationId = correlation, ClubId = clubId, EntityType = "Court",
            Changes = """{"Name": {"old": "Court 1", "new": "Center"}, "SortOrder": {"new": 3}, "Inactive": {"old": null}}"""
        });
        var id = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.EntityType == "Court").Id));

        var detail = await SendAsync(new GetAuditEvent(id));

        detail.Event.ClubName.Should().Be(clubName);
        detail.Changes.Should().Equal(
            new AuditFieldChange("Inactive", null, null, true, false),
            new AuditFieldChange("Name", "Court 1", "Center", true, true),
            new AuditFieldChange("SortOrder", null, "3", false, true));
        detail.Related.Select(r => r.Event.Action).Should().Equal("UpdateCourt");
        detail.Related.Single().Changes.Should().BeEmpty();
        detail.TimeZoneId.Should().Be("Europe/Vienna");
    }

    [Fact]
    public async Task GetAuditEvent_ShowsNamesForIds_AndTimesInTheClubsTimeZone()
    {
        var data = Query(ctx =>
        {
            var test = ctx.TestData();
            return (ClubId: test.Club.Id, ClubName: test.Club.Name, Court1: test.Court1.Id, Court1Name: test.Court1.Name, Court2: test.Court2.Id, Court2Name: test.Court2.Name,
                    Member: test.Member1.Id, MemberName: ctx.Users.Single(u => u.Id == test.Member1.UserId).FullName, User: test.Admin.Id, UserName: test.Admin.FullName);
        });
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, ClubId = data.ClubId, EntityType = "TeamMatch", EntityId = "10",
            Changes = $$"""
                      {
                        "ClubId": {"new": {{data.ClubId}}},
                        "CourtId": {"old": {{data.Court1}}, "new": 987654},
                        "CourtIds": {"old": [], "new": [{{data.Court1}}, {{data.Court2}}, 987654]},
                        "CourtTimes": {"new": [{"courtId": {{data.Court1}}, "from": "2026-12-21T08:00:00+00:00", "to": "2026-12-21T12:30:00+00:00"}]},
                        "DecidedByMemberId": {"new": {{data.Member}}},
                        "UserId": {"new": {{data.User}}},
                        "EndsAt": {"old": null, "new": "2026-07-01T16:00:00+00:00"},
                        "Day": {"new": "2026-12-24"},
                        "Interval.From": {"old": "2026-12-21T08:00:00+00:00", "new": "2026-12-21T09:00:00+00:00"},
                        "Interval.To": {"old": "2026-12-21T09:00:00+00:00", "new": "2026-12-21T10:00:00+00:00"},
                        "IsHome": {"new": true},
                        "LineupSize": {"new": 6},
                        "PriceCents": {"new": 1250},
                        "Opponent": {"new": "TC Example"}
                      }
                      """
        });
        var id = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.EntityType == "TeamMatch").Id));

        // No request, so the default language (German); the club is in Vienna: UTC+1 in winter, UTC+2 in summer
        var changes = (await SendAsync(new GetAuditEvent(id))).Changes.ToDictionary(c => c.Field);

        changes["ClubId"].NewText.Should().Be($"{data.ClubName} (#{data.ClubId})");
        changes["CourtId"].OldText.Should().Be($"{data.Court1Name} (#{data.Court1})");
        changes["CourtId"].NewText.Should().BeNull("a deleted record has no name, its id is shown");
        changes["CourtId"].New.Should().Be("987654");
        changes["CourtIds"].OldText.Should().BeNull();
        changes["CourtIds"].NewText.Should().Be($"{data.Court1Name}, {data.Court2Name}, #987654");
        changes["CourtIds"].New.Should().StartWith("[", "the stored value stays as it was");
        changes["CourtTimes"].NewText.Should().Be($"{data.Court1Name} · 21.12.2026 09:00–13:30");
        changes["DecidedByMemberId"].NewText.Should().Be($"{data.MemberName} (#{data.Member})");
        changes["UserId"].NewText.Should().Be($"{data.UserName} (#{data.User})");
        changes["EndsAt"].NewText.Should().Be("01.07.2026 18:00");
        changes["EndsAt"].OldText.Should().BeNull();
        changes["Day"].NewText.Should().Be("24.12.2026");
        changes.Should().NotContainKeys("Interval.From", "Interval.To");
        changes["Interval"].Should().Be(new AuditFieldChange("Interval", "2026-12-21T08:00:00+00:00 – 2026-12-21T09:00:00+00:00", "2026-12-21T09:00:00+00:00 – 2026-12-21T10:00:00+00:00", true, true)
        {
            OldText = "21.12.2026 09:00–10:00",
            NewText = "21.12.2026 10:00–11:00"
        });
        changes["IsHome"].NewText.Should().BeNull();
        changes["LineupSize"].NewText.Should().BeNull("a number that points to nothing stays a number");
        changes["PriceCents"].NewText.Should().Contain("12,50");
        changes["Opponent"].NewText.Should().BeNull();
    }

    [Fact]
    public async Task GetAuditEvent_LeavesOutFieldsOfAnotherShape_AndGuessesNoCurrencyForBilling()
    {
        var clubId = Query(ctx => ctx.TestData().Club.Id);
        var correlation = Guid.NewGuid();
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, ClubId = clubId, CorrelationId = correlation, EntityType = "ClubBillingInvoice", EntityId = "1",
            Changes = """{"Odd": 5, "AmountCents": {"old": 100, "new": 200}}"""
        });
        await Write(new AuditEvent { Action = "Odd", Kind = AuditEventKind.DataChange, ClubId = clubId, CorrelationId = correlation, EntityType = "Court", Changes = "[1, 2]" });
        var id = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.EntityType == "ClubBillingInvoice").Id));

        var detail = await SendAsync(new GetAuditEvent(id));

        detail.Changes.Should().Equal(new AuditFieldChange("AmountCents", "100", "200", true, true));
        detail.Related.Single().Changes.Should().BeEmpty();
    }

    [Fact]
    public async Task GetAuditEvent_WithoutAClub_ShowsTimesInTheViewersTime()
    {
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, EntityType = "User", EntityId = "1",
            Changes = """{"LastLoginAt": {"new": "2026-12-21T08:00:00+00:00"}}"""
        });
        var id = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.EntityType == "User" && e.EntityId == "1").Id));

        var detail = await SendAsync(new GetAuditEvent(id, UtcOffsetMinutes: -300));

        detail.TimeZoneId.Should().BeNull();
        detail.Changes.Single().NewText.Should().Be("21.12.2026 03:00");
    }

    [Fact]
    public async Task GetAuditEvent_ReturnsTheRestOfTheRequest_WithItsChangesAndNames()
    {
        var (clubId, courtId, courtName) = Query(ctx => (ctx.TestData().Club.Id, ctx.TestData().Court1.Id, ctx.TestData().Court1.Name));
        var correlation = Guid.NewGuid();
        await Write(new AuditEvent { Action = "UpdateTeamMatch", Kind = AuditEventKind.Command, CorrelationId = correlation, ClubId = clubId });
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Deleted, Kind = AuditEventKind.DataChange, CorrelationId = correlation, ClubId = clubId, EntityType = "Booking", EntityId = "4711",
            Changes = "{\"CourtId\": {\"old\": " + courtId + "}}"
        });
        await Write(new AuditEvent
        {
            Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, CorrelationId = correlation, ClubId = clubId, EntityType = "Court", EntityId = courtId.ToString(),
            Changes = """{"SortOrder": {"old": 1, "new": 2}}"""
        });
        var id = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.Action == "UpdateTeamMatch").Id));

        var detail = await SendAsync(new GetAuditEvent(id));

        detail.Changes.Should().BeEmpty();
        detail.Related.Select(r => r.Event.EntityType).Should().Equal("Booking", "Court");
        detail.Related[0].Event.EntityLabel.Should().BeNull("a booking has no name");
        detail.Related[0].Changes.Single().OldText.Should().Be($"{courtName} (#{courtId})");
        detail.Related[1].Event.EntityLabel.Should().Be(courtName);
        detail.Related[1].Changes.Should().Equal(new AuditFieldChange("SortOrder", "1", "2", true, true));
    }

    [Fact]
    public async Task GetAuditEvents_NamesTheRecords_AndCompletesTheRequestThePageEndsIn()
    {
        var (clubId, courtId, courtName) = Query(ctx => (ctx.TestData().Club.Id, ctx.TestData().Court1.Id, ctx.TestData().Court1.Name));
        var correlation = Guid.NewGuid();
        await Write(new AuditEvent { Action = "Before", Kind = AuditEventKind.Command, ClubId = clubId, OccurredAt = Now.AddMinutes(-1), CorrelationId = Guid.NewGuid() });
        for (var i = 0; i < 3; i++)
        {
            await Write(new AuditEvent
            {
                Action = AuditChangeCollector.Modified, Kind = AuditEventKind.DataChange, ClubId = clubId, CorrelationId = correlation, EntityType = "Court",
                EntityId = (i == 0 ? courtId : 900000 + i).ToString()
            });
        }
        await Write(new AuditEvent { Action = "UpdateCourts", Kind = AuditEventKind.Command, ClubId = clubId, CorrelationId = correlation });

        AuditEventFilter Filter(string? cursor) => new() { ClubId = clubId, PageSize = 2, Cursor = cursor };
        var first = await SendAsync(new GetAuditEvents(Filter(null)));

        first.Items.Select(i => i.Action).Should().Equal("UpdateCourts", AuditChangeCollector.Modified);
        first.RequestTail.Should().HaveCount(2, "the page ends in the middle of the request: its older entries come along");
        first.RequestTail.Should().OnlyContain(i => i.CorrelationId == correlation);
        first.Items.Concat(first.RequestTail).Where(i => i.EntityId == courtId.ToString()).Should().ContainSingle().Which.EntityLabel.Should().Be(courtName);
        first.Items.Concat(first.RequestTail).Where(i => i.EntityId != courtId.ToString()).Should().OnlyContain(i => i.EntityLabel == null);

        // The cursor does not move with the tail: the next page brings those entries again, then the rest
        var second = await SendAsync(new GetAuditEvents(Filter(first.NextCursor)));
        second.Items.Select(i => i.Id).Should().Equal(first.RequestTail.Select(i => i.Id));
        var third = await SendAsync(new GetAuditEvents(Filter(second.NextCursor)));
        third.Items.Select(i => i.Action).Should().Equal("Before");
        third.RequestTail.Should().BeEmpty();
        third.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task GetAuditFilterOptions_ListsTheEntityTypesActionsAndClubs()
    {
        var options = await SendAsync(new GetAuditFilterOptions());

        options.EntityTypes.Should().Contain(["Booking", "Court", "User"]).And.NotContain(nameof(AuditEvent)).And.NotContain("EntityMetadata");
        options.Actions.Should().StartWith([AuditChangeCollector.Created, AuditChangeCollector.Modified, AuditChangeCollector.Deleted, AccessDeniedAudit.Action]);
        options.Actions.Should().Contain(["LoginUser", "ImpersonateUser", "ExportAccounting"]).And.NotContain(["GetCourts", "GetAuditEvents", "AuthenticateClubApiKey"]);
        options.Clubs.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetAuditEventCounts_CountsByResult_InTheViewersTime_WithEmptyBuckets()
    {
        // 23:30 UTC is already the next day in Vienna (UTC+1)
        await Write(new AuditEvent { Action = "X", Kind = AuditEventKind.Read, OccurredAt = new DateTime(2026, 11, 2, 23, 30, 0, DateTimeKind.Utc) });
        await Write(new AuditEvent { Action = "X", Kind = AuditEventKind.Read, Outcome = AuditOutcome.Failed, OccurredAt = new DateTime(2026, 11, 3, 8, 0, 0, DateTimeKind.Utc) });
        await Write(new AuditEvent { Action = "X", Kind = AuditEventKind.Read, Outcome = AuditOutcome.Denied, OccurredAt = new DateTime(2026, 11, 5, 8, 0, 0, DateTimeKind.Utc) });

        var counts = await SendAsync(new GetAuditEventCounts(new AuditEventFilter
        {
            Kinds = [AuditEventKind.Read],
            From = new DateTime(2026, 11, 1, 23, 0, 0, DateTimeKind.Utc),
            To = new DateTime(2026, 11, 6, 23, 0, 0, DateTimeKind.Utc)
        }, 60));

        counts.BucketSize.Should().Be(AuditBucketSize.Day);
        counts.Buckets.Select(b => b.Start.Day).Should().Equal(2, 3, 4, 5, 6, 7);
        counts.Buckets.Single(b => b.Start.Day == 3).Should().Be(new AuditCountBucket(new DateTime(2026, 11, 3), 1, 1, 0));
        counts.Buckets.Single(b => b.Start.Day == 5).Denied.Should().Be(1);
        counts.Buckets.Single(b => b.Start.Day == 4).Total.Should().Be(0);
    }

    [Theory]
    [InlineData(1, AuditBucketSize.FiveMinutes)]
    [InlineData(24, AuditBucketSize.Hour)]
    [InlineData(24 * 30, AuditBucketSize.Day)]
    [InlineData(24 * 365, AuditBucketSize.Month)]
    public async Task GetAuditEventCounts_ChoosesTheBucketSizeByTheSpan(int hours, AuditBucketSize expected)
    {
        var counts = await SendAsync(new GetAuditEventCounts(new AuditEventFilter { From = Now.AddHours(-hours), To = Now }, 0));

        counts.BucketSize.Should().Be(expected);
        counts.Buckets.Count.Should().BeLessThanOrEqualTo(GetAuditEventCounts.MaxBuckets);
    }

    [Fact]
    public async Task ExportAuditEvents_WritesCsv_DefusesFormulas_AndIsLoggedItself()
    {
        await Write(new AuditEvent { Action = "X", Kind = AuditEventKind.Security, ActorName = "=HYPERLINK(\"evil\")", Summary = "a, \"quoted\" text" });

        var result = await SendAsync(new ExportAuditEvents(new AuditEventFilter { Kinds = [AuditEventKind.Security] }));

        var csv = System.Text.Encoding.UTF8.GetString(result.Data).TrimStart('﻿');
        var lines = csv.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        lines[0].Should().StartWith("OccurredAtUtc,Kind,Action");
        lines[1].Should().Contain("\"'=HYPERLINK(\"\"evil\"\")\"").And.Contain("\"a, \"\"quoted\"\" text\"");
        result.FileName.Should().EndWith(".csv");

        var logged = await QueryAsync(ctx => Task.FromResult(ctx.AuditEvents.Single(e => e.Action == nameof(ExportAuditEvents))));
        logged.Kind.Should().Be(AuditEventKind.Read);
    }

    private async Task<List<string>> Actions(AuditEventFilter filter) => (await SendAsync(new GetAuditEvents(filter))).Items.Select(i => i.Action).ToList();

    private Task Write(AuditEvent e)
    {
        if (e.OccurredAt == default)
            e.OccurredAt = Now;
        return ScopedAsync(() => GetInstance<IAuditWriter>().WriteAsync(e));
    }
}
