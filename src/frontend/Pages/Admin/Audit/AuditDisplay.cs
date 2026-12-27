using System.Text;
using Bookennis.Client.Localization.Pages.Admin;
using Bookennis.Shared.Controller.Admin.Audit;
using Microsoft.Extensions.Localization;

namespace Bookennis.Client.Pages.Admin.Audit;

/// <summary>
/// A request in the list: the command (or sign-in, export, ...) with the data changes it made. An entry that stands alone has no changes.
/// </summary>
public sealed record AuditGroup(AuditEventListItem Head, IReadOnlyList<AuditEventListItem> Changes);

/// <summary>How the entries of the audit log are shown in the list and the detail dialog.</summary>
public static class AuditDisplay
{
    private static readonly HashSet<string> DataActions = ["Created", "Modified", "Deleted"];

    /// <summary>Fields that say nothing in a one-line preview of a record: the club is in the header, the rest is plumbing.</summary>
    private static readonly HashSet<string> NotInPreview = ["ClubId", "TimeZoneInfoId", "TimeZoneId"];

    public static string KindEmoji(AuditEventKind kind) => kind switch
    {
        AuditEventKind.DataChange => "📝",
        AuditEventKind.Command => "⚡",
        AuditEventKind.Security => "🔐",
        AuditEventKind.Read => "👁️",
        _ => "•"
    };

    /// <summary>"Court #7 (Center Court) · Modified" for data changes, the name of the command otherwise.</summary>
    public static string Title(AuditEventListItem e, IStringLocalizer<AdminLocale> l)
    {
        if (e.Kind != AuditEventKind.DataChange)
            return e.Action == "AccessDenied" ? $"{l["AuditAccessDenied"]}{(e.Request is null ? "" : $" · {e.Request}")}" : e.Action;

        return $"{Record(e)} · {ActionName(e.Action, l)}";
    }

    /// <summary>"Court #7 (Center Court)": the kind of record, its id and what it is called today.</summary>
    public static string Record(AuditEventListItem e)
        => $"{e.EntityType}{(e.EntityId is null ? "" : $" #{e.EntityId}")}{(e.EntityLabel is null ? "" : $" ({e.EntityLabel})")}";

    private static string ActionName(string action, IStringLocalizer<AdminLocale> l)
        => DataActions.Contains(action) ? l[$"AuditAction_{action}"].Value : action;

    /// <summary>Who did it: the user, the background job, or nobody signed in.</summary>
    public static string Actor(AuditEventListItem e, IStringLocalizer<AdminLocale> l)
        => e.ActorName ?? (e.ActorUserId is { } id ? $"#{id}" : null) ?? (e.System is { } system ? $"⚙️ {system}" : l["AuditAnonymous"]);

    /// <summary>Error codes like <c>LoginUser.ErrorCode.InvalidCredentials</c> are long: the last part says it.</summary>
    public static string ShortErrorCode(string errorCode)
    {
        var dot = errorCode.LastIndexOf('.');
        return dot < 0 || dot == errorCode.Length - 1 ? errorCode : errorCode[(dot + 1)..];
    }

    /// <summary>"IsExcludedFromSeries" is "Is excluded from series", "PrimeTimeSettings.From" is "Prime time settings · From".</summary>
    public static string FieldName(string field)
        => string.Join(" · ", field.Split('.').Select(Words));

    private static string Words(string name)
    {
        var text = new StringBuilder(name.Length + 8);
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            var startsWord = i > 0 && char.IsUpper(c) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])));
            if (startsWord)
                text.Append(' ');
            text.Append(i > 0 && startsWord ? char.ToLowerInvariant(c) : c);
        }

        return text.ToString();
    }

    /// <summary>
    /// The value of a field for a reader: the readable text of the server (a name, a local time, a list), yes or no, or the stored value.
    /// </summary>
    public static string? Value(string? raw, string? text, IStringLocalizer<AdminLocale> l)
        => text ?? raw switch
        {
            "true" => l["AuditYes"].Value,
            "false" => l["AuditNo"].Value,
            _ => raw
        };

    /// <summary>A record in one line, for the entries of a request that are not opened: its most telling new (or deleted) values.</summary>
    public static string Preview(AuditRelatedEvent related, IStringLocalizer<AdminLocale> l, int max = 3)
    {
        if (related.Event.Action == "Modified")
            return string.Join(", ", related.Changes.Select(c => FieldName(c.Field)));

        var deleted = related.Event.Action == "Deleted";
        var values = related.Changes.Where(c => !NotInPreview.Contains(c.Field))
                            .Select(c => (c.Field, Raw: deleted ? c.Old : c.New, Text: deleted ? c.OldText : c.NewText))
                            .Where(c => c.Raw is not null and not "false" and not "true")
                            .OrderByDescending(c => c.Text is not null)
                            .Take(max)
                            .Select(c => (c.Text ?? $"{FieldName(c.Field)}: {c.Raw}").Replace('\n', ' '))
                            .ToList();
        return string.Join(" · ", values);
    }

    /// <summary>
    /// The entries as the list shows them: a request that ran one command becomes one row with its data changes below it, in the place
    /// of its newest entry. Everything else (single entries, jobs that ran many commands, changes without their command because of a
    /// filter) stays a row of its own.
    /// </summary>
    public static List<AuditGroup> Group(IReadOnlyList<AuditEventListItem> events, bool byRequest)
    {
        var heads = new Dictionary<Guid, AuditEventListItem>();
        var changes = new Dictionary<Guid, List<AuditEventListItem>>();

        if (byRequest)
        {
            foreach (var request in events.Where(e => e.CorrelationId != Guid.Empty).GroupBy(e => e.CorrelationId))
            {
                var commands = request.Where(e => e.Kind != AuditEventKind.DataChange).Take(2).ToList();
                var data = request.Where(e => e.Kind == AuditEventKind.DataChange).OrderBy(e => e.Id).ToList();
                if (commands.Count == 1 && data.Count > 0)
                {
                    heads[request.Key] = commands[0];
                    changes[request.Key] = data;
                }
            }
        }

        var result = new List<AuditGroup>();
        var shown = new HashSet<Guid>();
        foreach (var e in events)
        {
            if (!heads.TryGetValue(e.CorrelationId, out var head))
                result.Add(new AuditGroup(e, []));
            else if (shown.Add(e.CorrelationId))
                result.Add(new AuditGroup(head, changes[e.CorrelationId]));
        }

        return result;
    }

    /// <summary>"3× Booking · Deleted, TeamMatch #10 (TC Dornbirn) · Modified": what a request changed, in the order it did.</summary>
    public static string ChangeSummary(IReadOnlyList<AuditEventListItem> changes, IStringLocalizer<AdminLocale> l)
        => string.Join(", ", changes.GroupBy(c => (c.EntityType, c.Action))
                                    .Select(g => g.Count() == 1 ? Title(g.First(), l) : $"{g.Count()}× {g.Key.EntityType} · {ActionName(g.Key.Action, l)}"));
}
