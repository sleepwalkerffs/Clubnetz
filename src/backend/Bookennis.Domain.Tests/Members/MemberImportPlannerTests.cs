using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Members;

public class MemberImportPlannerTests
{
    private static readonly DateOnly Today = new(2026, 12, 14);

    private static MemberImportRow Row(int number, string first, string last, string? email, string? birthday = "1980-05-01", string? gender = "m", string? parentEmail = null, int? parentRow = null)
        => new(number, first, last, email, birthday, gender, " Main St 1 ", "1010", "Vienna", parentEmail, parentRow);

    private static IReadOnlyList<MemberImportPlanRow> Plan(
        IReadOnlyList<MemberImportRow> rows,
        Dictionary<string, MemberImportAccount>? accounts = null,
        IReadOnlyList<MemberImportExistingChild>? children = null,
        bool monthFirst = false)
        => MemberImportPlanner.Plan(rows, Gender.Diverse, Today, monthFirst, accounts ?? [], children ?? []);

    [Fact]
    public void NewAdult_IsNew_WithCleanedValues()
    {
        var row = Plan([Row(2, "  Anna ", "Berger", " anna@example.com ")]).Single();

        row.Status.Should().Be(MemberImportRowStatus.New);
        row.Issues.Should().BeEmpty();
        row.FirstName.Should().Be("Anna");
        row.Email.Should().Be("anna@example.com");
        row.Birthday.Should().Be(new DateOnly(1980, 5, 1));
        row.Gender.Should().Be(Gender.Male);
        row.Street.Should().Be("Main St 1");
        row.IsChild.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, null, "1980-05-01", MemberImportIssue.MissingFirstName)]
    [InlineData("Anna", " ", "1980-05-01", MemberImportIssue.MissingLastName)]
    [InlineData("Anna", "Berger", null, MemberImportIssue.MissingBirthday)]
    [InlineData("Anna", "Berger", "soon", MemberImportIssue.InvalidBirthday)]
    [InlineData("Anna", "Berger", "2030-01-01", MemberImportIssue.InvalidBirthday)]
    public void MissingOrInvalidValues_SkipTheRow(string? first, string? last, string? birthday, MemberImportIssue issue)
    {
        var row = Plan([new MemberImportRow(2, first, last, "anna@example.com", birthday, "w", null, null, null, null)]).Single();

        row.Status.Should().Be(MemberImportRowStatus.Skipped);
        row.Issues.Should().Contain(issue);
    }

    [Fact]
    public void AdultWithoutEmail_IsSkipped()
    {
        Plan([Row(2, "Anna", "Berger", null)]).Single().Issues.Should().Equal(MemberImportIssue.MissingEmail);
        Plan([Row(2, "Anna", "Berger", "anna.at.example")]).Single().Issues.Should().Equal(MemberImportIssue.InvalidEmail);
        Plan([Row(2, "Anna", "Berger", "anna@localhost")]).Single().Issues.Should().Equal(MemberImportIssue.InvalidEmail);
        // Characters Identity refuses in the user name (the user name is the email): the person could never set a password
        Plan([Row(2, "Anna", "Berger", "o'brien@example.com")]).Single().Issues.Should().Equal(MemberImportIssue.InvalidEmail);
        Plan([Row(2, "Anna", "Berger", "müller@example.com")]).Single().Issues.Should().Equal(MemberImportIssue.InvalidEmail);
    }

    [Theory]
    [InlineData("01.05.1980", false)]
    [InlineData("1.5.1980", false)]
    [InlineData("01/05/1980", false)]
    [InlineData("1980-05-01", false)]
    [InlineData("05/01/1980", true)]
    [InlineData("5/1/1980", true)]
    public void Birthday_IsReadInTheFormatsOfTheClub(string text, bool monthFirst)
    {
        Plan([Row(2, "Anna", "Berger", "anna@example.com", text)], monthFirst: monthFirst).Single().Birthday.Should().Be(new DateOnly(1980, 5, 1));
    }

    [Theory]
    [InlineData("Herr", Gender.Male)]
    [InlineData("W", Gender.Female)]
    [InlineData("female", Gender.Female)]
    [InlineData("divers", Gender.Diverse)]
    public void Gender_IsUnderstood(string text, Gender expected)
    {
        var row = Plan([Row(2, "Anna", "Berger", "anna@example.com", gender: text)]).Single();

        row.Gender.Should().Be(expected);
        row.Issues.Should().BeEmpty();
    }

    [Fact]
    public void UnknownGender_TakesTheDefault_AndWarns()
    {
        var row = Plan([Row(2, "Anna", "Berger", "anna@example.com", gender: "?")]).Single();

        row.Status.Should().Be(MemberImportRowStatus.New);
        row.Gender.Should().Be(Gender.Diverse);
        row.Issues.Should().Equal(MemberImportIssue.GenderDefaulted);
    }

    [Fact]
    public void EmailOfAnAccount_ThatIsNoMember_IsAnExistingAccount()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["ANNA@EXAMPLE.COM"] = new(10, "Anna Huber", null) };

        var row = Plan([Row(2, "Anna", "Berger", "Anna@Example.com")], accounts).Single();

        row.Status.Should().Be(MemberImportRowStatus.ExistingAccount);
        row.Account!.UserId.Should().Be(10);
        row.Issues.Should().BeEmpty("the club must learn nothing about an account that is not in it, not even that the name differs");
    }

    [Fact]
    public void EmailOfAMember_IsAlreadyMember_AndAnotherName_IsReported()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["ANNA@EXAMPLE.COM"] = new(10, "Anna Huber", 20) };

        var row = Plan([Row(2, "Anna", "Berger", "anna@example.com")], accounts).Single();

        row.Status.Should().Be(MemberImportRowStatus.AlreadyMember);
        row.Issues.Should().Equal(MemberImportIssue.AccountNameDiffers);
    }

    [Fact]
    public void SharedEmail_TheFirstAdultKeepsIt_TheSecondIsSkipped()
    {
        var rows = Plan([Row(2, "Anna", "Berger", "family@example.com"), Row(3, "Bernd", "Berger", "FAMILY@example.com")]);

        rows[0].Status.Should().Be(MemberImportRowStatus.New);
        rows[1].Status.Should().Be(MemberImportRowStatus.Skipped);
        rows[1].Issues.Should().Equal(MemberImportIssue.EmailUsedByOtherRow);
        rows[1].OtherRowNumber.Should().Be(2);
    }

    [Fact]
    public void SamePersonTwice_IsADuplicate()
    {
        var rows = Plan([Row(2, "Anna", "Berger", "anna@example.com"), Row(3, "anna", "BERGER", "anna@example.com")]);

        rows[1].Issues.Should().Equal(MemberImportIssue.DuplicateRow);
    }

    [Fact]
    public void Child_WithTheEmailOfAnAdultRow_IsLinkedToThatAdult()
    {
        var rows = Plan([Row(2, "Anna", "Berger", "family@example.com"), Row(3, "Lena", "Berger", "family@example.com", "2015-03-02", "w")]);

        rows[1].Status.Should().Be(MemberImportRowStatus.NewChild);
        rows[1].IsChild.Should().BeTrue();
        rows[1].Email.Should().BeNull("children have no login");
        rows[1].Parent.Should().Be(new MemberImportParent(2, null, null, "Anna Berger"));
        rows[1].Issues.Should().BeEmpty();
    }

    [Fact]
    public void Child_WithAParentEmail_IsLinkedToThatAdult_AndTheOwnEmailIsIgnored()
    {
        var rows = Plan([Row(2, "Anna", "Berger", "anna@example.com"), Row(3, "Lena", "Berger", "lena@example.com", "2010-03-02", "w", parentEmail: "anna@example.com")]);

        rows[1].Status.Should().Be(MemberImportRowStatus.NewChild);
        rows[1].Parent!.RowNumber.Should().Be(2);
        rows[1].Issues.Should().Equal(MemberImportIssue.ChildEmailIgnored);
    }

    [Fact]
    public void Child_WhoseOwnEmailHasAnAccountOutsideTheClub_GetsTheSameWarning()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["LENA@EXAMPLE.COM"] = new(11, "Lena Huber", null) };
        List<MemberImportRow> file = [Row(2, "Anna", "Berger", "anna@example.com"), Row(3, "Lena", "Berger", "lena@example.com", "2010-03-02", "w", parentEmail: "anna@example.com")];

        Plan(file, accounts)[1].Issues.Should().Equal([MemberImportIssue.ChildEmailIgnored], "the club must not learn that the address has an account");
    }

    [Fact]
    public void Child_OfAnAdultRowWithAnAccount_IsShownWithTheNameOfTheRow()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["FAMILY@EXAMPLE.COM"] = new(10, "Anna Huber", null) };

        var rows = Plan([Row(2, "Anna", "Berger", "family@example.com"), Row(3, "Lena", "Berger", "family@example.com", "2015-03-02")], accounts);

        rows[1].Parent.Should().Be(new MemberImportParent(2, null, 10, "Anna Berger"));
    }

    [Fact]
    public void Child_OfAMemberWhoIsNotInTheFile_IsLinkedToTheMember()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["ANNA@EXAMPLE.COM"] = new(10, "Anna Berger", 20) };

        var row = Plan([Row(3, "Lena", "Berger", null, "2015-03-02", parentEmail: "anna@example.com")], accounts).Single();

        row.Status.Should().Be(MemberImportRowStatus.NewChild);
        row.Parent.Should().Be(new MemberImportParent(null, 20, 10, "Anna Berger"));
    }

    [Fact]
    public void Child_OfAnAccountThatIsNoMember_HasNoParent()
    {
        var accounts = new Dictionary<string, MemberImportAccount> { ["ANNA@EXAMPLE.COM"] = new(10, "Anna Berger", null) };

        var row = Plan([Row(3, "Lena", "Berger", null, "2015-03-02", parentEmail: "anna@example.com")], accounts).Single();

        row.Status.Should().Be(MemberImportRowStatus.Skipped);
        row.Issues.Should().Equal(MemberImportIssue.ChildWithoutParent);
    }

    [Fact]
    public void Child_WithoutParent_IsSkipped_UntilTheAdminPicksOne()
    {
        var adult = Row(2, "Anna", "Berger", "anna@example.com");
        var child = Row(3, "Lena", "Huber", null, "2015-03-02");

        Plan([adult, child])[1].Issues.Should().Equal(MemberImportIssue.ChildWithoutParent);

        var planned = Plan([adult, child with { ParentRowNumber = 2 }])[1];
        planned.Status.Should().Be(MemberImportRowStatus.NewChild);
        planned.Parent!.RowNumber.Should().Be(2);
    }

    [Fact]
    public void Child_ThePickedParentMustBeAnImportableAdult()
    {
        var rows = Plan([Row(2, "Anna", "Berger", null), Row(3, "Lena", "Berger", null, "2015-03-02", parentRow: 2), Row(4, "Max", "Berger", null, "2016-03-02", parentRow: 3)]);

        rows[1].Issues.Should().Equal([MemberImportIssue.ChildWithoutParent], "the parent row is skipped");
        rows[2].Issues.Should().Equal([MemberImportIssue.ChildWithoutParent], "a child can't be a parent");
    }

    [Fact]
    public void Child_ThatIsAMemberAlready_IsMatchedByNameAndBirthday()
    {
        var children = new[] { new MemberImportExistingChild(30, "Lena", "Berger", new DateOnly(2015, 3, 2)) };

        var row = Plan([Row(3, "LENA", "Berger", "family@example.com", "02.03.2015")], children: children).Single();

        row.Status.Should().Be(MemberImportRowStatus.AlreadyMember);
        row.ExistingChildMemberId.Should().Be(30);
    }

    [Fact]
    public void Child_TwiceInTheFile_IsADuplicate()
    {
        var rows = Plan([Row(2, "Anna", "Berger", "family@example.com"), Row(3, "Lena", "Berger", "family@example.com", "2015-03-02"), Row(4, "Lena", "Berger", "family@example.com", "2015-03-02")]);

        rows[2].Issues.Should().Equal(MemberImportIssue.DuplicateRow);
    }

    [Fact]
    public void EighteenToday_IsAnAdult()
    {
        Plan([Row(2, "Tom", "Berger", null, "2008-12-14")]).Single().Issues.Should().Equal(MemberImportIssue.MissingEmail);
        Plan([Row(2, "Tom", "Berger", null, "2008-12-15")]).Single().IsChild.Should().BeTrue();
    }
}
