using Bookennis.Shared.Controller.Billing;
using Bookennis.Shared.Controller.Permissions;

namespace Bookennis.Shared.Controller.WhatsNew;

/// <summary>Keep in sync with <c>Bookennis.Domain.WhatsNew.ProductReleaseAudience</c> (same values).</summary>
public enum ReleaseAudience
{
    Members = 0,
    Staff = 1,
    Admins = 2,
}

/// <summary>Who gets a push notification when a release is published.</summary>
public enum ReleasePushAudience
{
    None = 0,

    /// <summary>The people who run a club.</summary>
    Staff = 1,

    /// <summary>Every member; members without a role only when the release has something for members.</summary>
    Members = 2,
}

/// <summary>One thing that is new, in both languages (the app picks the language of the reader).</summary>
public record WhatsNewEntryDto
{
    public string Key { get; init; } = string.Empty;
    public ReleaseAudience Audience { get; init; }

    /// <summary>Only who has one of these permissions in the open club sees the entry; empty = no such limit.</summary>
    public List<Permission> Permissions { get; init; } = [];

    /// <summary>The module the feature belongs to; <c>null</c> = part of the basis.</summary>
    public ClubModule? Module { get; init; }

    /// <summary>The page of the feature below <c>/clubs/{id}/</c>.</summary>
    public string? Link { get; init; }

    public bool IsHighlight { get; init; }
    public string TitleEn { get; init; } = string.Empty;
    public string TextEn { get; init; } = string.Empty;
    public string TitleDe { get; init; } = string.Empty;
    public string TextDe { get; init; } = string.Empty;
}

public record WhatsNewReleaseDto
{
    public int Id { get; init; }

    /// <summary>"2.2.0"; "unreleased" for a release without a version.</summary>
    public string Version { get; init; } = string.Empty;

    public DateTimeOffset PublishedAt { get; init; }

    /// <summary>Published after the user last opened "What's new" (or, for a user who never did, after they registered).</summary>
    public bool IsUnread { get; init; }

    public List<WhatsNewEntryDto> Entries { get; init; } = [];
}

/// <summary>The published releases, newest first. Who sees which entry is decided by the app with the profile of the open club.</summary>
public record WhatsNewResult
{
    public List<WhatsNewReleaseDto> Releases { get; init; } = [];
}

public record AdminReleaseEntryDto : WhatsNewEntryDto
{
    public int Id { get; init; }
    public int SortOrder { get; init; }

    /// <summary>Switched off entries are shown to nobody and are not in the email.</summary>
    public bool IsIncluded { get; init; }

    /// <summary>The texts were changed in the admin panel; the files no longer overwrite them.</summary>
    public bool IsEdited { get; init; }
}

public record AdminReleaseDto
{
    public int Id { get; init; }
    public string Version { get; init; } = string.Empty;
    public DateOnly? ReleasedOn { get; init; }

    /// <summary><c>null</c> = draft.</summary>
    public DateTimeOffset? PublishedAt { get; init; }

    public string? PublishedByName { get; init; }
    public DateTimeOffset? EmailSentAt { get; init; }
    public int? EmailRecipientCount { get; init; }
    public DateTimeOffset? PushSentAt { get; init; }
    public List<AdminReleaseEntryDto> Entries { get; init; } = [];
}

public record AdminReleaseList
{
    /// <summary>Drafts first, then the published ones, newest first.</summary>
    public List<AdminReleaseDto> Releases { get; init; } = [];

    /// <summary>How many people would get the email right now.</summary>
    public int EmailRecipientCount { get; init; }

    public bool IsPushConfigured { get; init; }

    /// <summary>The installation publishes new releases by itself (in the app only, without email or push).</summary>
    public bool PublishesAutomatically { get; init; }
}

public record UpdateReleaseEntryModel
{
    public string TitleEn { get; init; } = string.Empty;
    public string TextEn { get; init; } = string.Empty;
    public string TitleDe { get; init; } = string.Empty;
    public string TextDe { get; init; } = string.Empty;
    public bool IsHighlight { get; init; }
    public bool IsIncluded { get; init; }
}

public record PublishReleaseModel
{
    public bool SendEmail { get; init; }
    public ReleasePushAudience Push { get; init; }
}

/// <summary>The limits of an entry, the same as in the domain.</summary>
public static class ReleaseEntryLimits
{
    public const int MaxTitleLength = 90;
    public const int MaxTextLength = 600;
}
