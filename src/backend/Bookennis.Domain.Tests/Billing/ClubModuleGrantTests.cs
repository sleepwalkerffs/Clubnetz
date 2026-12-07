using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

public class ClubModuleGrantTests
{
    private static readonly DateOnly From = new(2027, 3, 1);
    private static readonly DateOnly Until = new(2027, 12, 31);

    private static ClubModuleGrant Grant(ClubModule module = ClubModule.Statistics, DateOnly? from = null, DateOnly? until = null, string? note = null)
        => new(ClubId, module, ModuleGrantSource.Granted, from ?? From, until, note, 1);

    [Fact]
    public void IsActiveOn_FromTheFirstToTheLastDay()
    {
        var grant = Grant(until: Until);

        grant.IsActiveOn(From.AddDays(-1)).Should().BeFalse();
        grant.IsActiveOn(From).Should().BeTrue();
        grant.IsActiveOn(Until).Should().BeTrue();
        grant.IsActiveOn(Until.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public void WithoutEnd_IsActiveForever()
    {
        var grant = Grant();

        grant.IsActiveOn(new DateOnly(2099, 1, 1)).Should().BeTrue();
        grant.IsCurrentOrUpcoming(new DateOnly(2099, 1, 1)).Should().BeTrue();
    }

    [Fact]
    public void IsCurrentOrUpcoming_ForAGrantThatStartsLater()
    {
        var grant = Grant(until: Until);

        grant.IsCurrentOrUpcoming(From.AddDays(-10)).Should().BeTrue();
        grant.IsCurrentOrUpcoming(Until.AddDays(1)).Should().BeFalse();
    }

    [Fact]
    public void End_SetsTheLastDay()
    {
        var grant = Grant();

        grant.End(new DateOnly(2027, 6, 30));

        grant.ValidUntil.Should().Be(new DateOnly(2027, 6, 30));
        grant.IsActiveOn(new DateOnly(2027, 7, 1)).Should().BeFalse();
    }

    [Fact]
    public void End_NeverExtends()
    {
        var grant = Grant(until: new DateOnly(2027, 6, 30));

        grant.End(Until);

        grant.ValidUntil.Should().Be(new DateOnly(2027, 6, 30));
    }

    [Fact]
    public void End_BeforeTheStart_IsNeverActive()
    {
        var grant = Grant(until: Until);

        grant.End(new DateOnly(2027, 1, 15));

        grant.ValidUntil.Should().Be(From.AddDays(-1));
        grant.IsActiveOn(From).Should().BeFalse();
    }

    [Fact]
    public void ExtendUntil_MovesTheLastDay()
    {
        var grant = Grant(until: Until);

        grant.ExtendUntil(new DateOnly(2028, 12, 31));

        grant.ValidUntil.Should().Be(new DateOnly(2028, 12, 31));
        grant.IsActiveOn(new DateOnly(2028, 6, 1)).Should().BeTrue();
    }

    [Fact]
    public void ExtendUntil_BeforeTheStart_IsRejected()
    {
        var grant = Grant(until: Until);

        Rejected(() => grant.ExtendUntil(From.AddDays(-1)), BillingErrorCode.BillingGrantInvalidPeriod);
        grant.ValidUntil.Should().Be(Until);
    }

    [Fact]
    public void EndBeforeStart_IsRejected()
    {
        Rejected(() => Grant(until: From.AddDays(-1)), BillingErrorCode.BillingGrantInvalidPeriod);
    }

    [Fact]
    public void UnknownModule_IsRejected()
    {
        Rejected(() => Grant((ClubModule)99), BillingErrorCode.BillingUnknownModule);
    }

    [Fact]
    public void Note_IsTrimmedAndLimited()
    {
        Grant(note: "  Pilot  ").Note.Should().Be("Pilot");
        Grant(note: "   ").Note.Should().BeNull();
        Grant(note: new string('x', ClubModuleGrant.MaxNoteLength)).Note.Should().HaveLength(ClubModuleGrant.MaxNoteLength);
        Rejected(() => Grant(note: new string('x', ClubModuleGrant.MaxNoteLength + 1)), BillingErrorCode.BillingNoteTooLong);
    }

    [Fact]
    public void ActiveModules_EachOnceInOrder()
    {
        List<ClubModuleGrant> grants =
        [
            Grant(ClubModule.Accounting, until: Until),
            Grant(ClubModule.Statistics, until: new DateOnly(2027, 6, 30)),
            Grant(ClubModule.Statistics, from: new DateOnly(2027, 7, 1)),
            Grant(ClubModule.Clubhouse, from: new DateOnly(2028, 1, 1)),
        ];

        ClubModuleGrants.ActiveModules(grants, new DateOnly(2027, 2, 1)).Should().BeEmpty();
        ClubModuleGrants.ActiveModules(grants, new DateOnly(2027, 6, 30)).Should().Equal(ClubModule.Statistics, ClubModule.Accounting);
        ClubModuleGrants.ActiveModules(grants, new DateOnly(2027, 7, 1)).Should().Equal(ClubModule.Statistics, ClubModule.Accounting);
        ClubModuleGrants.ActiveModules(grants, new DateOnly(2028, 1, 1)).Should().Equal(ClubModule.Statistics, ClubModule.Clubhouse);
    }
}
