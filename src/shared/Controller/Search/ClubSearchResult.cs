namespace Bookennis.Shared.Controller.Search;

/// <summary>What a search hit is. The app opens the page that belongs to it.</summary>
public enum SearchHitKind
{
    Member = 0,
    News = 1,
    Event = 2,

    /// <summary>A team the user manages.</summary>
    Team = 3,

    /// <summary>A team the user or a child of their family plays in (and does not manage).</summary>
    MyTeam = 4,
    TeamMatch = 5,
    CourtBlocking = 6,
    MembershipPlan = 7,
    Invoice = 8,
    AccountingEntry = 9,
}

public record ClubSearchResult
{
    /// <summary>Grouped by kind, the best hits of each kind first (at most five per kind).</summary>
    public List<SearchHitDto> Hits { get; init; } = [];
}

public record SearchHitDto
{
    public required SearchHitKind Kind { get; init; }
    public required int Id { get; init; }
    public required string Title { get; init; }

    /// <summary>A second line, e.g. the location of an event or the recipient of an invoice.</summary>
    public string? Detail { get; init; }

    /// <summary>The day it belongs to, on the club's clock.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>Invoices and accounting entries, in cents of the club's currency.</summary>
    public int? AmountCents { get; init; }
}
