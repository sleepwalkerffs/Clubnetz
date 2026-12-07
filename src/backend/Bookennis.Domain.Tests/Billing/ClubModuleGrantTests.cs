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
            Grant(ClubModule.Basis, from: new DateOnly(2020, 1, 1)),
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

    private static ClubModuleGrant Purchase(ClubModule module, DateOnly from, DateOnly until)
        => new(ClubId, module, ModuleGrantSource.Purchased, from, until, null, null, 1);

    [Fact]
    public void WithoutBasis_NoModuleIsActive()
    {
        List<ClubModuleGrant> grants = [Grant(ClubModule.Statistics), Grant(ClubModule.Basis, until: new DateOnly(2027, 5, 31))];

        ClubModuleGrants.HasBasis(grants, new DateOnly(2027, 5, 31)).Should().BeTrue();
        ClubModuleGrants.ActiveModules(grants, new DateOnly(2027, 5, 31)).Should().Equal(ClubModule.Statistics);
        ClubModuleGrants.HasBasis(grants, new DateOnly(2027, 6, 1)).Should().BeFalse();
        ClubModuleGrants.ActiveModules(grants, new DateOnly(2027, 6, 1)).Should().BeEmpty("a club without basis is locked");
    }

    [Fact]
    public void Basis_IsGrantableButNoModuleOfTheCatalog()
    {
        ClubModules.Grantable.Should().StartWith(ClubModule.Basis);
        ClubModules.All.Should().NotContain(ClubModule.Basis);
        Grant(ClubModule.Basis).Module.Should().Be(ClubModule.Basis);
    }

    [Fact]
    public void FreeGrant_OverlappingAnotherFreeGrant_IsRefusedWithItsEnd()
    {
        List<ClubModuleGrant> grants = [Grant(ClubModule.Statistics, until: Until)];

        var act = () => ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Statistics, Until, null);

        var error = act.Should().Throw<Exceptions.PreconditionException>().Which;
        error.ErrorCode.Should().Be(BillingErrorCode.BillingGrantOverlapsFreeGrant.ToString());
        error.ErrorDetails.Should().Equal("Statistics", "2027-12-31");
    }

    [Fact]
    public void FreeGrant_AfterTheOtherOrForAnotherModule_Fits()
    {
        List<ClubModuleGrant> grants = [Grant(ClubModule.Statistics, until: Until), Grant(ClubModule.Clubhouse, until: Until)];

        ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Statistics, Until.AddDays(1), null);
        ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Accounting, From, null);
        ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Statistics, From, null, except: grants[0]);
    }

    [Fact]
    public void FreeGrant_OverlappingAPurchase_IsRefused()
    {
        List<ClubModuleGrant> grants = [Purchase(ClubModule.Clubhouse, From, Until)];

        Rejected(() => ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Clubhouse, Until, null), BillingErrorCode.BillingGrantOverlapsPurchase);
        ClubModuleGrants.EnsureFreeGrantFits(grants, ClubModule.Clubhouse, Until.AddDays(1), null);
    }

    [Fact]
    public void RevokedGrant_OverlapsNothing()
    {
        var grant = Grant(ClubModule.Statistics);
        grant.ChangeEnd(From.AddDays(-1));

        grant.IsRevoked.Should().BeTrue();
        grant.Overlaps(From, null).Should().BeFalse();
        ClubModuleGrants.EnsureFreeGrantFits([grant], ClubModule.Statistics, From, null);
    }

    [Fact]
    public void ChangeEnd_LongerShorterOrOpen_ForFreeGrantsOnly()
    {
        var grant = Grant(until: Until);

        grant.ChangeEnd(Until.AddYears(1));
        grant.ValidUntil.Should().Be(Until.AddYears(1));
        grant.ChangeEnd(null);
        grant.ValidUntil.Should().BeNull();

        Rejected(() => grant.ChangeEnd(From.AddDays(-2)), BillingErrorCode.BillingGrantInvalidPeriod);
        Rejected(() => Purchase(ClubModule.Statistics, From, Until).ChangeEnd(null), BillingErrorCode.BillingGrantNotFree);
    }

    [Fact]
    public void TrialGrant_IsFree()
    {
        var trial = new ClubModuleGrant(ClubId, ClubModule.Basis, ModuleGrantSource.Trial, From, From.AddDays(29), null, null);

        trial.IsFree.Should().BeTrue();
        Purchase(ClubModule.Basis, From, Until).IsFree.Should().BeFalse();
    }

    [Fact]
    public void AddedDays_OnlyWhenTheEndMovesLater()
    {
        ClubModuleGrants.AddedDays(From, Until, From.AddDays(-1)).Should().BeNull("revoked");
        ClubModuleGrants.AddedDays(From, Until, Until.AddDays(-5)).Should().BeNull("shorter");
        ClubModuleGrants.AddedDays(From, null, Until).Should().BeNull("an open end that gets one is shorter");
        ClubModuleGrants.AddedDays(From, Until, Until.AddDays(5)).Should().Be((Until.AddDays(1), (DateOnly?)Until.AddDays(5)));
        ClubModuleGrants.AddedDays(From, Until, null).Should().Be((Until.AddDays(1), (DateOnly?)null));
        ClubModuleGrants.AddedDays(From, From.AddDays(-1), Until).Should().Be((From, (DateOnly?)Until), "a revoked grant gains all its days");
    }
}
