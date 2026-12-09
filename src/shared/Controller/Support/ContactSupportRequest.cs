namespace Bookennis.Shared.Controller.Support;

/// <summary>What a support request is about (like <c>Bookennis.Domain.Support.SupportRequestType</c>).</summary>
public enum SupportRequestType
{
    Question = 0,
    Problem = 1,
    Wish = 2,
}

/// <summary>
/// A staff role of the club writes to the support of the platform (<c>POST api/Clubs/{clubId}/Support</c>); the answer is the number of
/// the stored request.
/// </summary>
public record ContactSupportRequest
{
    public const int MaxSubjectLength = 120;
    public const int MaxMessageLength = 4000;

    public SupportRequestType Type { get; init; }
    public required string Subject { get; init; }
    public required string Message { get; init; }

    /// <summary>The page the sender was on (path of the app), sent along as context.</summary>
    public string? Page { get; init; }

    /// <summary>The user agent of the browser, sent along as context.</summary>
    public string? Browser { get; init; }
}
