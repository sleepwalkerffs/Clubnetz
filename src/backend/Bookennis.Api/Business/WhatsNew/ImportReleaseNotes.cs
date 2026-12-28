using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.WhatsNew;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>
/// Brings the release notes of this build (<see cref="IReleaseNotesSource"/>) into the database, after every start of the app. A new
/// version becomes a <b>draft</b>: nobody sees it until the operator publishes it in the admin panel (<see cref="PublishProductRelease"/>).
/// <list type="bullet">
/// <item>The files are the source: texts follow them until the operator edited an entry in the admin panel, who an entry is for always.</item>
/// <item>The entries merged since the last release live in the folder "unreleased". When the release gets its version, the folder is
/// renamed, and so is the release here: a draft stays a draft, one that was published (on stage) stays published.</item>
/// <item>An entry whose file is gone is removed from a draft of a version this build knows, never from a published release.</item>
/// <item>An entry that joins a published release starts hidden, until the operator switches it on.</item>
/// <item>The demo, and installations with <c>Platform__AutoPublishReleaseNotes</c>, publish by themselves, in the app only (no email, no push).</item>
/// </list>
/// </summary>
public record ImportReleaseNotes : ICommand<ImportReleaseNotes.Result>
{
    public sealed record Result(int Releases, int Entries, IReadOnlyList<string> Published);

    public class Handler(AppDbContext context, IReleaseNotesSource source, AppSettings appSettings, ILogger<ImportReleaseNotes> logger) : IRequestHandler<ImportReleaseNotes, Result>
    {
        public async Task<Result> Handle(ImportReleaseNotes request, CancellationToken cancellationToken)
        {
            // Versions before "unreleased", so a renamed release is not taken for a new one
            var files = ReleaseNotes.Parse(source.Read())
                .Where(r => r.Entries.Count > 0)
                .OrderBy(r => r.Version == ProductRelease.UnreleasedVersion)
                .ThenBy(r => r.Version, StringComparer.Ordinal)
                .ToList();

            var releases = await context.ProductReleases.Include(r => r.Entries).ToListAsync(cancellationToken);

            // The unreleased entries got their version. Saved on its own: the version is unique, and a new "unreleased" may follow below
            var renamed = false;
            foreach (var file in files.Where(f => f.Version != ProductRelease.UnreleasedVersion && releases.All(r => r.Version != f.Version)))
            {
                var keys = file.Entries.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
                var unreleased = releases.FirstOrDefault(r => r.IsUnreleased && r.Entries.Any(e => keys.Contains(e.Key)));
                if (unreleased is null)
                    continue;

                unreleased.Rename(file.Version, file.ReleasedOn);
                renamed = true;
            }

            if (renamed)
                await context.SaveChangesAsync(cancellationToken);

            var owners = releases.SelectMany(r => r.Entries.Select(e => (Release: r, Entry: e))).ToDictionary(x => x.Entry.Key, StringComparer.Ordinal);
            foreach (var file in files)
            {
                var release = releases.FirstOrDefault(r => r.Version == file.Version);
                if (release is null)
                {
                    release = new ProductRelease(file.Version, file.ReleasedOn);
                    context.ProductReleases.Add(release);
                    releases.Add(release);
                }
                else if (!release.IsUnreleased)
                {
                    release.SetReleasedOn(file.ReleasedOn);
                }

                foreach (var (key, content) in file.Entries)
                {
                    if (!owners.TryGetValue(key, out var owner))
                    {
                        // Nothing goes live without the operator: an entry that joins a published release starts hidden
                        var entry = new ProductReleaseEntry(key, content, isIncluded: !release.IsPublished);
                        release.Entries.Add(entry);
                        owners[key] = (release, entry);
                        continue;
                    }

                    owner.Entry.ApplySource(content);
                    // What the users have seen stays where they saw it
                    if (owner.Release != release && !owner.Release.IsPublished)
                    {
                        owner.Release.Entries.Remove(owner.Entry);
                        release.Entries.Add(owner.Entry);
                        owners[key] = (release, owner.Entry);
                    }
                }
            }

            // Only in versions this build knows: an older build (a rollback, or the old container during a deployment) leaves the
            // drafts of newer versions and what the operator did with them alone
            var keysInFiles = files.SelectMany(f => f.Entries).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            var knownVersions = files.Select(f => f.Version).Append(ProductRelease.UnreleasedVersion).ToHashSet(StringComparer.Ordinal);
            foreach (var draft in releases.Where(r => !r.IsPublished && knownVersions.Contains(r.Version)).ToList())
            {
                draft.Entries.RemoveAll(e => !keysInFiles.Contains(e.Key));
                if (draft.Entries.Count == 0)
                {
                    context.ProductReleases.Remove(draft);
                    releases.Remove(draft);
                }
            }

            var published = new List<string>();
            if (appSettings.Demo.Enabled || appSettings.Platform.AutoPublishReleaseNotes)
            {
                foreach (var draft in releases.Where(r => r is { IsPublished: false, IsUnreleased: false } && r.Entries.Any(e => e.IsIncluded)).OrderBy(r => r.ReleasedOn).ThenBy(r => r.Version, StringComparer.Ordinal))
                {
                    draft.Publish(null, DateTimeOffset.UtcNow);
                    published.Add(draft.Version);
                }
            }

            await context.SaveChangesAsync(cancellationToken);

            if (published.Count > 0)
                logger.LogInformation("Release notes published automatically: {Versions}", published);
            return new Result(releases.Count, releases.Sum(r => r.Entries.Count), published);
        }
    }
}

/// <summary>Runs <see cref="ImportReleaseNotes"/> after every start of the app (the files only change with a deployment).</summary>
public class ReleaseNotesImportJob(IMediator mediator)
{
    public const string JobId = "release-notes-import";

    /// <summary>Never by the clock (31 February): the job is triggered at startup and after a reset of the demo.</summary>
    public const string Schedule = "0 0 31 2 *";

    public Task Run() => mediator.Send(new ImportReleaseNotes());
}
