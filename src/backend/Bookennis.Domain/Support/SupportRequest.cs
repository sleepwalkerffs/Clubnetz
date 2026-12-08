using Bookennis.Domain.Base;

namespace Bookennis.Domain.Support;

/// <summary>What a support request is about; it decides the emoji and the label in the emails and the admin list.</summary>
public enum SupportRequestType
{
    Question = 0,
    Problem = 1,

    /// <summary>An idea or a wish for the app.</summary>
    Wish = 2,
}

/// <summary>
/// A message of a staff role of a club to the support of the platform. The platform administrators see the requests in the admin panel and
/// mark them as done; the answer itself goes by email (reply-to of the notice is the sender). Gone with the club or the user.
/// </summary>
public class SupportRequest : TenantDomainEntity, IAggregateRoot
{
    public const int MaxSubjectLength = 120;
    public const int MaxMessageLength = 4000;

    /// <summary>The page, the browser and the app version are only context: longer values are cut, never refused.</summary>
    public const int MaxContextLength = 300;

#pragma warning disable CS8618
    private SupportRequest() { }
#pragma warning restore CS8618

    public SupportRequest(int clubId, int userId, SupportRequestType type, string subject, string message, string? page, string? browser, string? appVersion)
    {
        subject = subject.Trim();
        message = message.Trim();
        if (subject.Length is 0 or > MaxSubjectLength)
            throw new ArgumentException($"The subject must have 1 to {MaxSubjectLength} characters.", nameof(subject));
        if (message.Length is 0 or > MaxMessageLength)
            throw new ArgumentException($"The message must have 1 to {MaxMessageLength} characters.", nameof(message));
        if (!Enum.IsDefined(type))
            throw new ArgumentOutOfRangeException(nameof(type));

        ClubId = clubId;
        UserId = userId;
        Type = type;
        Subject = subject;
        Message = message;
        Page = Context(page);
        Browser = Context(browser);
        AppVersion = Context(appVersion);
    }

    /// <summary>Who wrote the request.</summary>
    public int UserId { get; private set; }

    public SupportRequestType Type { get; private set; }

    /// <summary>One line.</summary>
    public string Subject { get; private set; }

    public string Message { get; private set; }

    /// <summary>The path of the app the sender was on (no query).</summary>
    public string? Page { get; private set; }

    public string? Browser { get; private set; }
    public string? AppVersion { get; private set; }

    /// <summary>When a platform administrator marked the request as done; <c>null</c> while it is open.</summary>
    public DateTime? DoneAt { get; private set; }

    public int? DoneByUserId { get; private set; }

    public bool IsDone => DoneAt is not null;

    public void MarkDone(int userId, DateTime now)
    {
        if (IsDone)
            return;
        DoneAt = now;
        DoneByUserId = userId;
    }

    public void Reopen()
    {
        DoneAt = null;
        DoneByUserId = null;
    }

    private static string? Context(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var line = string.Join(' ', value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length <= MaxContextLength ? line : line[..MaxContextLength];
    }
}
