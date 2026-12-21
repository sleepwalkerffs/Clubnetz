using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bookennis.Client.Localization;
using Bookennis.Client.Services;
using FluentAssertions;
using Microsoft.Extensions.Localization;
using Xunit;
using Sport = Bookennis.Shared.Controller.Shared.Sport;

namespace Bookennis.Api.Tests.Infrastructure;

/// <summary>
/// The texts for clubs that play at tables (<c>"Key@Table"</c>, see <see cref="ClubTermStringLocalizerFactory"/>): every text that names
/// the courts has one, in English and German, with the placeholders of the court text.
/// </summary>
public partial class CourtTermTextsTests
{
    /// <summary>Texts that say court or Platz without meaning the courts of the club (a rank, places at an event, a free spot) or that are about tennis.</summary>
    private static readonly HashSet<string> NotAboutTheCourts =
    [
        "BackendErrorCodeLocale.ClubEventFull",
        "PlayerSelectionLocale.FreeSlot",
        "SportLocale.MainSport_CreateHint",
        "AccountingLocale.SetUp_Point_Categories_Us",
        "CalendarLocale.CapacityLabel",
        "CalendarLocale.PlacesLeft",
        "CalendarLocale.PlacesLeftOne",
        "LeaderboardLocale.MovedUp",
        "LeaderboardLocale.MovedDown",
        "LeaderboardLocale.NoMovement",
        "LeaderboardLocale.TiedWithNext",
        "LeaderboardLocale.HoursToNext",
        "LeaderboardLocale.PlayersTile",
        "MyClubLocale.LeaderboardRank",
        "WrappedLocale.SummaryRank",
        // Only shown when every match was tennis (SeasonWrapped)
        "WrappedLocale.HoursOnCourt",
    ];

    public static TheoryData<string> ResourceFiles()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.EnumerateFiles(SourceRoot(), "*.resx", SearchOption.AllDirectories)
                     .Where(f => !f.EndsWith(".de.resx") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                     .Order())
            data.Add(Path.GetRelativePath(SourceRoot(), file));
        return data;
    }

    [Theory]
    [MemberData(nameof(ResourceFiles))]
    public void TableTexts_ExistForEveryCourtText_InBothLanguages(string file)
    {
        var english = Read(Path.Combine(SourceRoot(), file));
        var germanPath = Path.Combine(SourceRoot(), file[..^".resx".Length] + ".de.resx");
        var german = File.Exists(germanPath) ? Read(germanPath) : [];
        var name = Path.GetFileNameWithoutExtension(file);

        foreach (var (texts, language) in new[] { (english, "en"), (german, "de") })
        {
            foreach (var (key, value) in texts.Where(t => t.Key.Contains('@')))
            {
                var baseKey = key[..key.IndexOf('@')];
                key.Should().EndWith("@Table", $"{name} ({language}) knows only table variants");
                texts.Should().ContainKey(baseKey, $"{name}.{key} ({language}) is a variant of a text");
                Placeholders(value).Should().BeEquivalentTo(Placeholders(texts[baseKey]), $"{name}.{key} ({language}) is formatted like {baseKey}");
            }
        }

        if (german.Count > 0)
            german.Keys.Where(k => k.Contains('@')).Should().BeEquivalentTo(english.Keys.Where(k => k.Contains('@')), $"{name} has the same table texts in English and German");

        var missing = english.Where(t => !t.Key.Contains('@') && CourtWord().IsMatch(t.Value)
                                         || german.TryGetValue(t.Key, out var de) && !t.Key.Contains('@') && PlatzWord().IsMatch(de))
            .Select(t => t.Key)
            .Where(key => !english.ContainsKey(key + "@Table") && !NotAboutTheCourts.Contains($"{name}.{key}")
                          // Never shown: the words a page of the menu is found by, with those for courts and tables together
                          && !(name == "NavigationLocale" && key.StartsWith("Keywords_", StringComparison.Ordinal)))
            .ToList();
        missing.Should().BeEmpty($"texts of {name} that name the courts need a variant for tables (\"Key@Table\" in English and German)");
    }

    [Fact]
    public void TableEmailTemplates_ExistForEveryTemplateThatNamesTheCourts()
    {
        var folder = Path.Combine(SourceRoot(), "backend", "Bookennis.Api", "Resources", "EmailTemplates");
        var templates = Directory.EnumerateFiles(folder, "*.md").Select(f => Path.GetFileName(f)).ToList();

        foreach (var variant in templates.Where(f => f.EndsWith(".Table.md")))
        {
            var baseFile = variant[..^".Table.md".Length] + ".md";
            templates.Should().Contain(baseFile, $"{variant} is a variant of a template");
            TemplatePlaceholders(Path.Combine(folder, variant)).Should()
                .BeEquivalentTo(TemplatePlaceholders(Path.Combine(folder, baseFile)), $"{variant} uses the variables of {baseFile}");
        }

        var missing = templates
            .Where(f => !f.EndsWith(".Table.md"))
            .Where(f =>
            {
                var text = TemplatePlaceholder().Replace(File.ReadAllText(Path.Combine(folder, f)), "");
                return f.Contains(".German.") ? PlatzWord().IsMatch(text) : CourtWord().IsMatch(text);
            })
            .Where(f => !templates.Contains(f[..^".md".Length] + ".Table.md"))
            .ToList();
        missing.Should().BeEmpty("email templates that name the courts need a variant for tables (Type.Language.Table.md)");
    }

    [Fact]
    public void Localizer_ReadsTheTableText_ForAClubThatPlaysAtTables()
    {
        var inner = new FakeLocalizer(new() { ["Book"] = "Book a court", ["Book@Table"] = "Book a table", ["Save"] = "Save" });
        var localizer = new ClubTermStringLocalizer(inner);
        try
        {
            ClubSport.Apply(Sport.Billiards);
            localizer["Book"].Value.Should().Be("Book a table");
            localizer["Book"].Name.Should().Be("Book");
            localizer["Save"].Value.Should().Be("Save", "a text without a variant is the same for every club");
            localizer.GetAllStrings(false).Select(s => s.Name).Should().BeEquivalentTo("Book", "Save");

            ClubSport.Apply(Sport.Padel);
            localizer["Book"].Value.Should().Be("Book a court");
        }
        finally
        {
            ClubSport.Apply(Sport.Tennis);
        }
    }

    private static Dictionary<string, string> Read(string path)
        => XDocument.Load(path).Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static List<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).Order().ToList();

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Bookennis.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Bookennis.sln not found above the test output.");
    }

    [GeneratedRegex(@"\{\d+[^}]*\}")]
    private static partial Regex Placeholder();

    private static List<string> TemplatePlaceholders(string path)
        => TemplatePlaceholder().Matches(File.ReadAllText(path)).Select(m => m.Value).Distinct().Order().ToList();

    [GeneratedRegex(@"\{\{.*?\}\}")]
    private static partial Regex TemplatePlaceholder();

    [GeneratedRegex(@"(?i)\bcourts?\b")]
    private static partial Regex CourtWord();

    [GeneratedRegex("Platz|Plätze")]
    private static partial Regex PlatzWord();

    private sealed class FakeLocalizer(Dictionary<string, string> texts) : IStringLocalizer
    {
        public LocalizedString this[string name] => texts.TryGetValue(name, out var value) ? new(name, value) : new(name, name, resourceNotFound: true);
        public LocalizedString this[string name, params object[] arguments] => this[name];
        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => texts.Select(t => new LocalizedString(t.Key, t.Value));
    }
}
