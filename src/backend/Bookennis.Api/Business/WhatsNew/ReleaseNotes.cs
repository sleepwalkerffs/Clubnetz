using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Permissions;
using Bookennis.Domain.WhatsNew;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>One file of <c>src/release-notes/&lt;version&gt;/</c>: an entry (<c>team-matches.json</c>) or the release itself (<c>_release.json</c>).</summary>
public sealed record ReleaseNotesFile(string Version, string Name, string Json);

/// <summary>What the files say about one version.</summary>
public sealed record ReleaseNotesRelease(string Version, DateOnly? ReleasedOn, IReadOnlyList<ReleaseNotesEntry> Entries);

public sealed record ReleaseNotesEntry(string Key, ProductReleaseEntryContent Content);

/// <summary>Where the release notes come from; the app reads the files built into it (a substitute in tests).</summary>
public interface IReleaseNotesSource
{
    public IReadOnlyList<ReleaseNotesFile> Read();
}

/// <summary>
/// The files of <c>src/release-notes</c> are embedded in the assembly (<c>Bookennis.Api.csproj</c>, logical name
/// <c>ReleaseNotes/&lt;version&gt;/&lt;file&gt;.json</c>), so every build carries the notes of its own features: also the image of a
/// self-hosted installation.
/// </summary>
public sealed class EmbeddedReleaseNotesSource : IReleaseNotesSource
{
    public const string Prefix = "ReleaseNotes/";

    public IReadOnlyList<ReleaseNotesFile> Read() => Read(typeof(EmbeddedReleaseNotesSource).Assembly);

    public static IReadOnlyList<ReleaseNotesFile> Read(Assembly assembly)
    {
        var files = new List<ReleaseNotesFile>();
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            // The folder separator is the one of the machine that built the assembly
            var name = resource.Replace('\\', '/');
            if (!name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;

            var parts = name[Prefix.Length..].Split('/');
            if (parts.Length != 2)
                continue;

            using var stream = assembly.GetManifestResourceStream(resource)!;
            using var reader = new StreamReader(stream);
            files.Add(new ReleaseNotesFile(parts[0], Path.GetFileNameWithoutExtension(parts[1]), reader.ReadToEnd()));
        }

        return files;
    }
}

/// <summary>A file of the release notes is broken. The message names the file and what is wrong with it.</summary>
public sealed class ReleaseNotesFormatException(string version, string name, string problem)
    : Exception($"Release notes {version}/{name}.json: {problem}");

/// <summary>
/// Reads the files of the release notes. Strict on purpose: an unknown property, permission or module, a missing language or a text that
/// is too long is an error (and fails <c>ReleaseNotesFilesTests</c>), because nobody reads a draft that silently lost half of an entry.
/// </summary>
public static class ReleaseNotes
{
    /// <summary>The file of a version that describes the release itself.</summary>
    public const string ReleaseFileName = "_release";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static IReadOnlyList<ReleaseNotesRelease> Parse(IEnumerable<ReleaseNotesFile> files)
        => files
            .GroupBy(f => f.Version, StringComparer.Ordinal)
            .Select(version =>
            {
                var releaseFile = version.FirstOrDefault(f => f.Name == ReleaseFileName);
                var entries = version
                    .Where(f => f.Name != ReleaseFileName)
                    .OrderBy(f => f.Name, StringComparer.Ordinal)
                    .Select(ParseEntry)
                    .ToList();
                return new ReleaseNotesRelease(version.Key, releaseFile is null ? null : ParseReleasedOn(releaseFile), entries);
            })
            .ToList();

    public static ReleaseNotesEntry ParseEntry(ReleaseNotesFile file)
    {
        var entry = Read<EntryFile>(file);
        if (file.Name.Length > ProductReleaseEntry.MaxKeyLength || file.Name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new ReleaseNotesFormatException(file.Version, file.Name, "the file name may only have letters, digits and '-'.");

        var audience = entry.Audience?.Trim().ToLowerInvariant() switch
        {
            "members" => ProductReleaseAudience.Members,
            "staff" => ProductReleaseAudience.Staff,
            "admins" => ProductReleaseAudience.Admins,
            _ => throw new ReleaseNotesFormatException(file.Version, file.Name, "\"audience\" must be \"members\", \"staff\" or \"admins\"."),
        };

        var permissions = new List<string>();
        foreach (var name in entry.Permissions ?? [])
        {
            if (!Enum.TryParse<Permission>(name?.Trim(), out var parsed) || !Enum.IsDefined(parsed))
                throw new ReleaseNotesFormatException(file.Version, file.Name, $"\"{name}\" is not a permission.");
            permissions.Add(parsed.ToString());
        }

        string? module = null;
        if (!string.IsNullOrWhiteSpace(entry.Module))
        {
            if (!Enum.TryParse<ClubModule>(entry.Module.Trim(), out var parsed) || !ClubModules.All.Contains(parsed))
                throw new ReleaseNotesFormatException(file.Version, file.Name, $"\"{entry.Module}\" is not a module.");
            module = parsed.ToString();
        }

        if (entry.En is null || entry.De is null)
            throw new ReleaseNotesFormatException(file.Version, file.Name, "the texts \"en\" and \"de\" are both needed.");
        if (entry.Link is not null && (entry.Link.Contains("://", StringComparison.Ordinal) || entry.Link.StartsWith('/')))
            throw new ReleaseNotesFormatException(file.Version, file.Name, "\"link\" is a page below /clubs/{id}/, e.g. \"my-teams\".");

        var content = new ProductReleaseEntryContent(audience, permissions.Count == 0 ? null : string.Join(',', permissions.Distinct()), module, entry.Link, entry.Highlight, entry.Order,
            entry.En.Title ?? string.Empty, entry.En.Text ?? string.Empty, entry.De.Title ?? string.Empty, entry.De.Text ?? string.Empty);
        if (ProductReleaseEntry.Validate(content) is { } field)
            throw new ReleaseNotesFormatException(file.Version, file.Name, $"{field} is missing or too long (titles {ProductReleaseEntry.MaxTitleLength}, texts {ProductReleaseEntry.MaxTextLength} characters).");

        return new ReleaseNotesEntry(file.Name, content);
    }

    private static DateOnly? ParseReleasedOn(ReleaseNotesFile file)
    {
        var release = Read<ReleaseFile>(file);
        if (string.IsNullOrWhiteSpace(release.Date))
            return null;
        if (!DateOnly.TryParseExact(release.Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new ReleaseNotesFormatException(file.Version, file.Name, "\"date\" must be yyyy-MM-dd.");
        return date;
    }

    private static T Read<T>(ReleaseNotesFile file)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(file.Json, JsonOptions)
                   ?? throw new ReleaseNotesFormatException(file.Version, file.Name, "the file is empty.");
        }
        catch (JsonException exception)
        {
            throw new ReleaseNotesFormatException(file.Version, file.Name, exception.Message);
        }
    }

    private sealed class EntryFile
    {
        public string? Audience { get; set; }
        public List<string>? Permissions { get; set; }
        public string? Module { get; set; }
        public string? Link { get; set; }
        public bool Highlight { get; set; }
        public int Order { get; set; }
        public Texts? En { get; set; }
        public Texts? De { get; set; }
    }

    private sealed class Texts
    {
        public string? Title { get; set; }
        public string? Text { get; set; }
    }

    private sealed class ReleaseFile
    {
        public string? Date { get; set; }
    }
}
