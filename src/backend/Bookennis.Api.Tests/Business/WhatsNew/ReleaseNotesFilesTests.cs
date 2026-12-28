using Bookennis.Api.Business.WhatsNew;
using Bookennis.Domain.WhatsNew;
using FluentAssertions;
using Xunit;
using static Bookennis.Api.Tests.Business.WhatsNew.WhatsNewTestData;

namespace Bookennis.Api.Tests.Business.WhatsNew;

/// <summary>
/// The release notes that ship with this build (<c>src/release-notes</c>) and the rules of their format. A broken file would stop the
/// import at the start of the app, so it fails here first.
/// </summary>
public class ReleaseNotesFilesTests
{
    [Fact]
    public void TheFilesOfThisBuild_AreEmbeddedAndValid()
    {
        var files = EmbeddedReleaseNotesSource.Read(typeof(EmbeddedReleaseNotesSource).Assembly);

        files.Should().NotBeEmpty("src/release-notes is embedded into the API (Bookennis.Api.csproj)");
        var releases = ReleaseNotes.Parse(files);
        releases.Should().Contain(r => r.Version == "2.1.0");
        var keys = releases.SelectMany(r => r.Entries).Select(e => e.Key).ToList();
        keys.Should().OnlyHaveUniqueItems("the file name is the key of an entry across all versions");
        foreach (var release in releases.Where(r => r.Version != ProductRelease.UnreleasedVersion))
        {
            release.Version.Should().MatchRegex(@"^\d+\.\d+\.\d+$");
            release.ReleasedOn.Should().NotBeNull($"{release.Version}/_release.json has the date of the release");
        }

        files.Should().NotContain(f => f.Version == ProductRelease.UnreleasedVersion && f.Name == ReleaseNotes.ReleaseFileName, "what is not released has no date");
    }

    [Fact]
    public void TheFilesOfThisBuild_ReadWellInBothLanguages()
    {
        var entries = ReleaseNotes.Parse(EmbeddedReleaseNotesSource.Read(typeof(EmbeddedReleaseNotesSource).Assembly)).SelectMany(r => r.Entries).ToList();

        foreach (var (key, content) in entries.Select(e => (e.Key, e.Content)))
        {
            content.TitleDe.Should().NotBe(content.TitleEn, $"{key} needs a German title");
            content.TextDe.Should().NotBe(content.TextEn, $"{key} needs a German text");
            // "Sie" at the start of a sentence is "she/it"; in the middle of one it is the formal address
            content.TextDe.Should().NotMatchRegex(@"(?<![.!?:]\s)(?<!^)\b(Sie|Ihnen|Ihre[nmrs]?)\b", $"{key}: German texts use \"du\"");
        }
    }

    [Fact]
    public void Parse_ReadsAnEntry()
    {
        var entry = ReleaseNotes.ParseEntry(Entry("2.1.0", "team-matches", "Staff", order: 5, highlight: true, module: "Accounting", permissions: ["AccountingManage", "AccountingManage"], link: "accounting"));

        entry.Key.Should().Be("team-matches");
        entry.Content.Should().Be(new ProductReleaseEntryContent(ProductReleaseAudience.Staff, "AccountingManage", "Accounting", "accounting", true, 5,
            "Title team-matches", "Text team-matches", "Titel team-matches", "Text de team-matches"));
    }

    [Theory]
    [InlineData("""{ "audience": "members", "en": { "title": "T", "text": "X" } }""", "*\"en\" and \"de\"*")]
    [InlineData("""{ "audience": "everybody", "en": { "title": "T", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*audience*")]
    [InlineData("""{ "audience": "members", "en": { "title": "", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*TitleEn*")]
    [InlineData("""{ "audience": "members", "module": "Sauna", "en": { "title": "T", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*Sauna*module*")]
    [InlineData("""{ "audience": "members", "permissions": ["FlyToTheMoon"], "en": { "title": "T", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*FlyToTheMoon*permission*")]
    [InlineData("""{ "audience": "members", "link": "https://example.com", "en": { "title": "T", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*link*")]
    [InlineData("""{ "audience": "members", "titel": "typo", "en": { "title": "T", "text": "X" }, "de": { "title": "T", "text": "X" } }""", "*titel*")]
    [InlineData("""{ not json""", "*2.1.0/entry.json*")]
    public void Parse_NamesWhatIsWrongWithAFile(string json, string message)
    {
        var parse = () => ReleaseNotes.ParseEntry(new ReleaseNotesFile("2.1.0", "entry", json));

        parse.Should().Throw<ReleaseNotesFormatException>().WithMessage(message);
    }

    [Fact]
    public void Parse_RefusesTextsThatAreTooLong_AndStrangeFileNames()
    {
        var tooLong = new string('x', ProductReleaseEntry.MaxTitleLength + 1);

        var title = () => ReleaseNotes.ParseEntry(Entry("2.1.0", "entry", title: tooLong));
        var name = () => ReleaseNotes.ParseEntry(Entry("2.1.0", "my entry"));
        var date = () => ReleaseNotes.Parse([Released("2.1.0", "27.12.2026"), Entry("2.1.0", "entry")]);

        title.Should().Throw<ReleaseNotesFormatException>().WithMessage("*TitleEn*");
        name.Should().Throw<ReleaseNotesFormatException>().WithMessage("*file name*");
        date.Should().Throw<ReleaseNotesFormatException>().WithMessage("*yyyy-MM-dd*");
    }
}
