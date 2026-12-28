using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.WhatsNew;

/// <summary>Who an entry of the release notes is written for.</summary>
public enum ProductReleaseAudience
{
    /// <summary>Every member of a club.</summary>
    Members = 0,

    /// <summary>The people who run a club (the staff roles); members never see it.</summary>
    Staff = 1,

    /// <summary>Only the admins of a club: for features only they can use.</summary>
    Admins = 2,
}

/// <summary>
/// What is new in one version of the app, for the people who use it ("What's new"). The entries are written together with the features as
/// files in <c>src/release-notes</c> and come into the database when the app starts; the release stays a draft until the operator of the
/// installation publishes it in the admin panel. Not tenant specific: every club sees the same release.
/// </summary>
public class ProductRelease : DomainEntity, IAggregateRoot
{
    public enum ErrorCode
    {
        /// <summary>The release is published already.</summary>
        ProductReleaseAlreadyPublished = 0,

        /// <summary>A release without an included entry has nothing to announce.</summary>
        ProductReleaseHasNoEntries = 1,

        /// <summary>The release is still a draft.</summary>
        ProductReleaseNotPublished = 2,

        /// <summary>A title or text of an entry is missing or too long; detail 0 names the field.</summary>
        ProductReleaseEntryInvalid = 3,
    }

    /// <summary>The version of the entries that are merged but not released yet (the folder <c>src/release-notes/unreleased</c>).</summary>
    public const string UnreleasedVersion = "unreleased";

    public const int MaxVersionLength = 40;

#pragma warning disable CS8618
    private ProductRelease() { }
#pragma warning restore CS8618

    public ProductRelease(string version, DateOnly? releasedOn)
    {
        Version = CleanVersion(version);
        ReleasedOn = releasedOn;
    }

    /// <summary>"2.2.0", or <see cref="UnreleasedVersion"/>. Unique.</summary>
    public string Version { get; private set; }

    /// <summary>The day of the release as the files say it; only shown.</summary>
    public DateOnly? ReleasedOn { get; private set; }

    /// <summary>Since when the users see the release; <c>null</c> = draft.</summary>
    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Who published it; <c>null</c> when the installation publishes by itself. No foreign key: the account may be gone.</summary>
    public int? PublishedByUserId { get; private set; }

    public DateTimeOffset? EmailSentAt { get; private set; }
    public int? EmailRecipientCount { get; private set; }
    public DateTimeOffset? PushSentAt { get; private set; }

    public List<ProductReleaseEntry> Entries { get; private set; } = [];

    public bool IsPublished => PublishedAt is not null;
    public bool IsUnreleased => Version == UnreleasedVersion;

    /// <summary>The entries the users get to see, in their order.</summary>
    public IEnumerable<ProductReleaseEntry> IncludedEntries => Entries.Where(e => e.IsIncluded).OrderBy(e => e.SortOrder).ThenBy(e => e.Key, StringComparer.Ordinal);

    public void Publish(int? userId, DateTimeOffset now)
    {
        if (IsPublished)
            throw new PreconditionException(ErrorCode.ProductReleaseAlreadyPublished, $"Release {Version} is published already.");
        if (!Entries.Any(e => e.IsIncluded))
            throw new PreconditionException(ErrorCode.ProductReleaseHasNoEntries, $"Release {Version} has no entry to show.");

        PublishedAt = now;
        PublishedByUserId = userId;
    }

    /// <summary>Back to a draft: the users no longer see it. Emails that went out stay out, so they are not sent a second time.</summary>
    public void Unpublish()
    {
        if (!IsPublished)
            throw new PreconditionException(ErrorCode.ProductReleaseNotPublished, $"Release {Version} is not published.");

        PublishedAt = null;
        PublishedByUserId = null;
    }

    public void MarkEmailSent(int recipientCount, DateTimeOffset now)
    {
        EnsurePublished();
        EmailSentAt = now;
        EmailRecipientCount = recipientCount;
    }

    public void MarkPushSent(DateTimeOffset now)
    {
        EnsurePublished();
        PushSentAt = now;
    }

    /// <summary>The unreleased entries got their version: the release keeps its state (a draft stays one, a published one stays published).</summary>
    public void Rename(string version, DateOnly? releasedOn)
    {
        Version = CleanVersion(version);
        ReleasedOn = releasedOn;
    }

    public void SetReleasedOn(DateOnly? releasedOn) => ReleasedOn = releasedOn;

    private void EnsurePublished()
    {
        if (!IsPublished)
            throw new PreconditionException(ErrorCode.ProductReleaseNotPublished, $"Release {Version} is not published.");
    }

    private static string CleanVersion(string version)
    {
        version = version.Trim();
        if (version.Length is 0 or > MaxVersionLength)
            throw new ArgumentException($"The version must have 1 to {MaxVersionLength} characters.", nameof(version));
        return version;
    }
}

/// <summary>What an entry says: who it is for, where it leads and its texts in both languages. This is what a file holds.</summary>
public sealed record ProductReleaseEntryContent(
    ProductReleaseAudience Audience,
    string? Permissions,
    string? Module,
    string? Link,
    bool IsHighlight,
    int SortOrder,
    string TitleEn,
    string TextEn,
    string TitleDe,
    string TextDe);

/// <summary>One thing that is new: a short title and a sentence or two, in English and German.</summary>
public class ProductReleaseEntry : DomainEntity
{
    public const int MaxKeyLength = 80;
    public const int MaxTitleLength = 90;
    public const int MaxTextLength = 600;
    public const int MaxLinkLength = 150;
    public const int MaxModuleLength = 60;
    public const int MaxPermissionsLength = 200;

#pragma warning disable CS8618
    private ProductReleaseEntry() { }
#pragma warning restore CS8618

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(TitleEn), nameof(TextEn), nameof(TitleDe), nameof(TextDe))]
    private void ApplyTexts(string titleEn, string textEn, string titleDe, string textDe, bool isHighlight)
    {
        if (InvalidField(titleEn, textEn, titleDe, textDe) is { } field)
            throw new PreconditionException(ProductRelease.ErrorCode.ProductReleaseEntryInvalid, [field], $"Invalid release entry: {field}.");

        TitleEn = titleEn.Trim();
        TextEn = textEn.Trim();
        TitleDe = titleDe.Trim();
        TextDe = textDe.Trim();
        IsHighlight = isHighlight;
    }

    /// <summary><paramref name="isIncluded"/> is <c>false</c> for an entry that joins a release the users already see: it waits for the operator.</summary>
    public ProductReleaseEntry(string key, ProductReleaseEntryContent content, bool isIncluded = true)
    {
        key = key.Trim();
        if (key.Length is 0 or > MaxKeyLength)
            throw new ArgumentException($"The key must have 1 to {MaxKeyLength} characters.", nameof(key));

        Key = key;
        IsIncluded = isIncluded;
        ApplyMetadata(content);
        ApplyTexts(content.TitleEn, content.TextEn, content.TitleDe, content.TextDe, content.IsHighlight);
    }

    public int ReleaseId { get; private set; }

    /// <summary>The file name without extension. Unique over all releases, so an entry can move from "unreleased" to its version.</summary>
    public string Key { get; private set; }

    public int SortOrder { get; private set; }
    public ProductReleaseAudience Audience { get; private set; }

    /// <summary>
    /// Names of <c>Permission</c>s separated by ",": only who has one of them in the open club sees the entry. <c>null</c> = no such limit.
    /// </summary>
    public string? Permissions { get; private set; }

    /// <summary>The name of a <c>ClubModule</c> the feature belongs to. <c>null</c> = part of the basis.</summary>
    public string? Module { get; private set; }

    /// <summary>The page of the feature below <c>/clubs/{id}/</c>, e.g. "my-teams". <c>null</c> = no "Try it" link.</summary>
    public string? Link { get; private set; }

    /// <summary>Highlights are what the card on "My club" shows; the page lists everything.</summary>
    public bool IsHighlight { get; private set; }

    /// <summary>Switched off by the operator: nobody sees the entry, and it is not in the email.</summary>
    public bool IsIncluded { get; private set; }

    /// <summary>The operator changed the texts in the admin panel: the files no longer overwrite them.</summary>
    public bool IsEdited { get; private set; }

    public string TitleEn { get; private set; }
    public string TextEn { get; private set; }
    public string TitleDe { get; private set; }
    public string TextDe { get; private set; }

    /// <summary>
    /// What the file says now. Who the entry is for and where it leads always follow the file; the texts and the highlight only until the
    /// operator edited them.
    /// </summary>
    public void ApplySource(ProductReleaseEntryContent content)
    {
        ApplyMetadata(content);
        if (!IsEdited)
            ApplyTexts(content.TitleEn, content.TextEn, content.TitleDe, content.TextDe, content.IsHighlight);
    }

    /// <summary>The operator rewrites the entry before (or after) publishing.</summary>
    public void Edit(string titleEn, string textEn, string titleDe, string textDe, bool isHighlight, bool isIncluded)
    {
        ApplyTexts(titleEn, textEn, titleDe, textDe, isHighlight);
        IsIncluded = isIncluded;
        IsEdited = true;
    }

    public static string? Validate(ProductReleaseEntryContent content)
        => InvalidField(content.TitleEn, content.TextEn, content.TitleDe, content.TextDe)
           ?? (content.Link is { Length: > MaxLinkLength } ? nameof(Link) : null)
           ?? (content.Permissions is { Length: > MaxPermissionsLength } ? nameof(Permissions) : null)
           ?? (content.Module is { Length: > MaxModuleLength } ? nameof(Module) : null);

    private void ApplyMetadata(ProductReleaseEntryContent content)
    {
        Audience = content.Audience;
        Permissions = Clean(content.Permissions, MaxPermissionsLength, nameof(Permissions));
        Module = Clean(content.Module, MaxModuleLength, nameof(Module));
        Link = Clean(content.Link?.Trim().Trim('/'), MaxLinkLength, nameof(Link));
        SortOrder = content.SortOrder;
    }

    private static string? InvalidField(string? titleEn, string? textEn, string? titleDe, string? textDe)
    {
        if (string.IsNullOrWhiteSpace(titleEn) || titleEn.Trim().Length > MaxTitleLength)
            return nameof(TitleEn);
        if (string.IsNullOrWhiteSpace(textEn) || textEn.Trim().Length > MaxTextLength)
            return nameof(TextEn);
        if (string.IsNullOrWhiteSpace(titleDe) || titleDe.Trim().Length > MaxTitleLength)
            return nameof(TitleDe);
        if (string.IsNullOrWhiteSpace(textDe) || textDe.Trim().Length > MaxTextLength)
            return nameof(TextDe);
        return null;
    }

    private static string? Clean(string? value, int maxLength, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        value = value.Trim();
        if (value.Length > maxLength)
            throw new ArgumentException($"{name} must have at most {maxLength} characters.", name);
        return value;
    }
}
