using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Admin.Audit;
using Bookennis.Shared.Utils;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Bookennis.Api.Business.Admin.Audit;

/// <summary>Who reads the log: their language and, for entries without a club, the offset of their clock.</summary>
public sealed record AuditViewer(CultureInfo Language, int UtcOffsetMinutes)
{
    public bool German => Language.TwoLetterISOLanguageName == "de";
}

/// <summary>What <see cref="AuditReadableValues"/> needs of an entry.</summary>
public sealed record AuditSource(long Id, int? ClubId, string? EntityType, string? EntityId, string? Changes);

/// <summary>
/// Makes the stored values of audit entries readable: the name behind an id (<c>CourtId 2</c> is "Court 2"), times in the club's time
/// zone, lists and nested values written out, amounts with their currency.
/// <para>
/// Everything is looked up <b>when the log is read</b>; nothing is added to the entries. So old entries get names too and the log
/// stays append-only, but a name is the one of today, and a deleted record has none (its id is shown).
/// </para>
/// <para>
/// Which record an id points to comes from the foreign keys of the model, and for values without one (arrays like <c>CourtIds</c>,
/// keys inside JSON columns) from the name: <c>CourtIds</c>, <c>courtId</c> and <c>DecidedByMemberId</c> end in the name of an entity.
/// </para>
/// </summary>
public sealed partial class AuditReadableValues
{
    private const int MaxIdsPerType = 500;
    private const int MaxLabelLength = 80;

    /// <summary>The first of these an entity has is what it is called. Members and users are called by their name, seasons by their period.</summary>
    private static readonly string[] LabelProperties = ["Name", "Title", "Opponent", "Text"];

    private static readonly MethodInfo LoadByPropertyMethod = typeof(AuditReadableValues).GetMethod(nameof(LoadByProperty), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly AuditViewer viewer;
    private readonly Dictionary<string, IEntityType> typesByName;
    private readonly List<(string Name, IEntityType Type)> typesByLength;
    private readonly Dictionary<(IEntityType Type, int Id), string> labels = [];
    private IReadOnlyDictionary<int, ClubRegion> regions = new Dictionary<int, ClubRegion>();

    private AuditReadableValues(AppDbContext context, AuditViewer viewer)
    {
        this.viewer = viewer;

        // Only what an id in the log can point to: entities with one int key. Derived types (ClubMember) count as their root (Member).
        typesByName = [];
        foreach (var type in context.Model.GetEntityTypes().Where(t => !t.IsOwned() && t.FindPrimaryKey()?.Properties is [{ } key] && key.ClrType == typeof(int)))
            typesByName.TryAdd(type.ShortName(), type.GetRootType());

        typesByLength = typesByName.Select(t => (t.Key, t.Value)).OrderByDescending(t => t.Key.Length).ToList();
    }

    public static async Task<AuditReadableValues> Load(AppDbContext context, IReadOnlyCollection<AuditSource> sources, AuditViewer viewer, CancellationToken cancellationToken)
    {
        var values = new AuditReadableValues(context, viewer);

        var wanted = new Dictionary<IEntityType, HashSet<int>>();
        foreach (var source in sources)
        {
            if (values.TypeOf(source.EntityType) is { } own && int.TryParse(source.EntityId, NumberStyles.None, CultureInfo.InvariantCulture, out var ownId))
                Want(wanted, own, ownId);

            if (string.IsNullOrEmpty(source.Changes))
                continue;

            using var document = JsonDocument.Parse(source.Changes);
            foreach (var field in Fields(document))
            {
                var reference = values.ReferenceOf(source.EntityType, field.Name);
                foreach (var side in field.Value.EnumerateObject())
                    values.Collect(side.Value, reference, wanted);
            }
        }

        var clubIds = sources.Where(s => s.ClubId is not null).Select(s => s.ClubId!.Value).Distinct().ToList();
        if (clubIds.Count > 0)
            values.regions = await context.GetClubRegions(clubIds, cancellationToken);

        foreach (var (type, ids) in wanted)
        {
            foreach (var (id, label) in await values.LoadLabels(context, type, ids.Take(MaxIdsPerType).ToList(), cancellationToken))
            {
                if (!string.IsNullOrWhiteSpace(label))
                    values.labels[(type, id)] = Shorten(label.Trim());
            }
        }

        return values;
    }

    /// <summary>What the record of an entry is called today, if it still exists and has a name.</summary>
    public string? EntityLabel(string? entityType, string? entityId)
        => TypeOf(entityType) is { } type && int.TryParse(entityId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? Label(type, id) : null;

    /// <summary>The time zone the times of an entry are written in: the club's, or null for the viewer's own clock.</summary>
    public string? TimeZoneId(int? clubId) => clubId is { } id && regions.TryGetValue(id, out var region) ? region.TimeZoneId : null;

    /// <summary>The changed fields of an entry, ordered by name, with the stored and the readable values.</summary>
    public List<AuditFieldChange> Changes(AuditSource source)
    {
        if (string.IsNullOrEmpty(source.Changes))
            return [];

        using var document = JsonDocument.Parse(source.Changes);
        var format = FormatOf(source, document.RootElement);
        var fields = new List<Field>();

        foreach (var field in Fields(document))
        {
            var reference = ReferenceOf(source.EntityType, field.Name);
            var hasOld = field.Value.TryGetProperty("old", out var old);
            var hasNew = field.Value.TryGetProperty("new", out var @new);
            fields.Add(new Field(field.Name, hasOld, hasOld ? old : default, hasNew, hasNew ? @new : default, reference));
        }

        var result = new List<AuditFieldChange>();
        var merged = new HashSet<string>(StringComparer.Ordinal);

        // "Interval.From" and "Interval.To" are one thing to a reader: a time span
        foreach (var from in fields.Where(f => LastPart(f.Name) == "From"))
        {
            var prefix = from.Name[..^"From".Length];
            var to = fields.FirstOrDefault(f => f.Name == prefix + "To");
            if (to is null || from.HasOld != to.HasOld || from.HasNew != to.HasNew)
                continue;

            var oldSpan = from.HasOld ? Span(from.Old, to.Old, format) : null;
            var newSpan = from.HasNew ? Span(from.New, to.New, format) : null;
            if ((from.HasOld && oldSpan is null && !IsNull(from.Old, to.Old)) || (from.HasNew && newSpan is null && !IsNull(from.New, to.New)))
                continue;

            merged.Add(from.Name);
            merged.Add(to.Name);
            result.Add(new AuditFieldChange(prefix.Length == 0 ? "From – To" : prefix.TrimEnd('.'),
                from.HasOld ? Join(Raw(from.Old), Raw(to.Old)) : null, from.HasNew ? Join(Raw(from.New), Raw(to.New)) : null, from.HasOld, from.HasNew)
            {
                OldText = oldSpan,
                NewText = newSpan
            });
        }

        foreach (var field in fields.Where(f => !merged.Contains(f.Name)))
        {
            var old = field.HasOld ? Raw(field.Old) : null;
            var @new = field.HasNew ? Raw(field.New) : null;
            result.Add(new AuditFieldChange(field.Name, old, @new, field.HasOld, field.HasNew)
            {
                OldText = field.HasOld ? Different(Display(field.Old, field.Name, field.Reference, format), old) : null,
                NewText = field.HasNew ? Different(Display(field.New, field.Name, field.Reference, format), @new) : null
            });
        }

        return result.OrderBy(c => c.Field, StringComparer.Ordinal).ToList();

        static string? Join(string? from, string? to) => from is null && to is null ? null : $"{from ?? "null"} – {to ?? "null"}";
        static bool IsNull(JsonElement a, JsonElement b) => a.ValueKind == JsonValueKind.Null && b.ValueKind == JsonValueKind.Null;
        static string? Different(string? text, string? raw) => text == raw ? null : text;
    }

    /// <summary>
    /// The fields of a changes document: <c>{"Field": {"old": .., "new": ..}}</c>. Anything of another shape is left out instead of
    /// failing: one odd entry must not make its whole request unreadable.
    /// </summary>
    private static List<JsonProperty> Fields(JsonDocument document)
        => document.RootElement.ValueKind == JsonValueKind.Object
            ? document.RootElement.EnumerateObject().Where(f => f.Value.ValueKind == JsonValueKind.Object).ToList()
            : [];

    private sealed record Field(string Name, bool HasOld, JsonElement Old, bool HasNew, JsonElement New, IEntityType? Reference);

    /// <summary>How the values of one entry are written: the conventions and clock of its club, or the viewer's without one.</summary>
    private sealed record Format(RegionalCulture Culture, Func<DateTimeOffset, DateTime> ToLocal, string? Currency);

    private Format FormatOf(AuditSource source, JsonElement changes)
    {
        // The row's own currency wins over the club's: rows keep the currency they were created with
        var currency = changes.ValueKind == JsonValueKind.Object && changes.TryGetProperty("Currency", out var change) && change.ValueKind == JsonValueKind.Object
            ? new[] { "new", "old" }.Select(side => change.TryGetProperty(side, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null).FirstOrDefault(c => c is not null)
            : null;

        // What the platform bills a club has its own currency, which a change of other fields does not carry: no guess, the cents stay
        var ownCurrency = source.EntityType?.Contains("Billing", StringComparison.Ordinal) == true;
        if (source.ClubId is { } clubId && regions.TryGetValue(clubId, out var region))
            return new Format(region.Culture(viewer.Language), region.ToLocal, currency ?? (ownCurrency ? null : region.Currency));

        var offset = TimeSpan.FromMinutes(Math.Clamp(viewer.UtcOffsetMinutes, -14 * 60, 14 * 60));
        return new Format(RegionalCulture.For(viewer.German, Bookennis.Shared.Controller.Shared.Country.Austria), value => value.UtcDateTime.Ticks + offset.Ticks is >= 0 and <= 3155378975999999999 ? value.ToOffset(offset).DateTime : value.UtcDateTime, currency);
    }

    // ----- which record an id points to -----

    private IEntityType? TypeOf(string? entityType) => entityType is not null && typesByName.TryGetValue(entityType, out var type) ? type : null;

    private IEntityType? ReferenceOf(string? entityType, string field)
    {
        var name = LastPart(field);

        // A foreign key of the model says it for sure (ExpenseClaim.EntryId is an AccountingEntry)
        if (name.Length == field.Length && TypeOf(entityType) is { } owner)
        {
            var property = owner.GetDerivedTypesInclusive().Select(t => t.FindProperty(name)).FirstOrDefault(p => p is not null);
            var foreignKey = property?.GetContainingForeignKeys().FirstOrDefault(k => k.Properties.Count == 1 && !k.IsOwnership);
            if (foreignKey?.PrincipalKey.Properties is [{ } key] && key.ClrType == typeof(int))
                return foreignKey.PrincipalEntityType.GetRootType();
        }

        return ReferenceByName(name);
    }

    /// <summary><c>CourtIds</c>, <c>courtId</c>, <c>DecidedByMemberId</c>: the longest entity name the part before "Id" ends in.</summary>
    private IEntityType? ReferenceByName(string name)
    {
        var stem = name.EndsWith("Ids", StringComparison.Ordinal) ? name[..^3] : name.EndsWith("Id", StringComparison.Ordinal) ? name[..^2] : null;
        if (string.IsNullOrEmpty(stem))
            return null;

        foreach (var (typeName, type) in typesByLength)
        {
            if (stem.EndsWith(typeName, StringComparison.OrdinalIgnoreCase))
                return type;
        }

        return null;
    }

    private void Collect(JsonElement value, IEntityType? reference, Dictionary<IEntityType, HashSet<int>> wanted)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number when reference is not null && value.TryGetInt32(out var id):
                Want(wanted, reference, id);
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    Collect(item, reference, wanted);
                break;
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                    Collect(property.Value, ReferenceByName(property.Name), wanted);
                break;
        }
    }

    private static void Want(Dictionary<IEntityType, HashSet<int>> wanted, IEntityType type, int id)
    {
        if (!wanted.TryGetValue(type, out var ids))
            wanted[type] = ids = [];
        ids.Add(id);
    }

    /// <summary>A name is a few words in a row title; a booking text can be a paragraph.</summary>
    private static string Shorten(string label) => label.Length <= MaxLabelLength ? label : label[..(MaxLabelLength - 1)].TrimEnd() + "…";

    private string? Label(IEntityType type, int id) => labels.GetValueOrDefault((type, id));

    // ----- names -----

    private sealed class LabelRow
    {
        public int Id { get; init; }
        public string? Label { get; init; }
    }

    private async Task<List<(int Id, string? Label)>> LoadLabels(AppDbContext context, IEntityType type, List<int> ids, CancellationToken cancellationToken)
    {
        // The log is read across all clubs by the application administrator: no tenant filter, like the rest of the explorer
        if (typeof(Member).IsAssignableFrom(type.ClrType))
        {
            var members = await context.Set<Member>().IgnoreQueryFilters().AsNoTracking()
                                       .Where(m => ids.Contains(m.Id))
                                       .Join(context.Set<User>(), m => m.UserId, u => u.Id, (m, u) => new LabelRow { Id = m.Id, Label = u.FullName })
                                       .ToListAsync(cancellationToken);
            return members.Select(m => (m.Id, m.Label)).ToList();
        }

        if (type.ClrType == typeof(User))
        {
            var users = await context.Set<User>().IgnoreQueryFilters().AsNoTracking()
                                     .Where(u => ids.Contains(u.Id))
                                     .Select(u => new LabelRow { Id = u.Id, Label = u.FullName })
                                     .ToListAsync(cancellationToken);
            return users.Select(u => (u.Id, u.Label)).ToList();
        }

        if (type.ClrType == typeof(Season))
        {
            var culture = RegionalCulture.For(viewer.German, Bookennis.Shared.Controller.Shared.Country.Austria);
            var seasons = await context.Set<Season>().IgnoreQueryFilters().AsNoTracking()
                                       .Where(s => ids.Contains(s.Id))
                                       .Select(s => new { s.Id, s.Period.From, s.Period.To })
                                       .ToListAsync(cancellationToken);
            return seasons.Select(s => (s.Id, (string?)$"{culture.Date(s.From)} – {culture.Date(s.To)}")).ToList();
        }

        var label = LabelProperties.Select(type.FindProperty).FirstOrDefault(p => p is not null && p.ClrType == typeof(string));
        if (label is null)
            return [];

        var key = type.FindPrimaryKey()!.Properties[0].Name;
        var rows = await (Task<List<LabelRow>>)LoadByPropertyMethod.MakeGenericMethod(type.ClrType).Invoke(null, [context, ids, key, label.Name, cancellationToken])!;
        return rows.Select(r => (r.Id, r.Label)).ToList();
    }

    private static Task<List<LabelRow>> LoadByProperty<T>(AppDbContext context, List<int> ids, string key, string label, CancellationToken cancellationToken) where T : class
        => context.Set<T>().IgnoreQueryFilters().AsNoTracking()
                  .Where(e => ids.Contains(EF.Property<int>(e, key)))
                  .Select(e => new LabelRow { Id = EF.Property<int>(e, key), Label = EF.Property<string?>(e, label) })
                  .ToListAsync(cancellationToken);

    // ----- values -----

    /// <summary>The stored value as text, as the log always showed it: JSON for anything that is not a string.</summary>
    private static string? Raw(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText()
    };

    private string? Display(JsonElement value, string name, IEntityType? reference, Format format)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Number when reference is not null && value.TryGetInt32(out var id):
                return Label(reference, id) is { } label ? $"{label} (#{id})" : null;
            case JsonValueKind.Number when format.Currency is not null && LastPart(name).EndsWith("Cents", StringComparison.Ordinal) && value.TryGetInt64(out var cents):
                return format.Culture.Money(cents, format.Currency);
            case JsonValueKind.String:
                return Moment.TryParse(value.GetString(), out var moment) ? moment.Text(format) : null;
            case JsonValueKind.Array:
                return List(value, reference, format);
            case JsonValueKind.Object:
                return Object(value, format);
            default:
                return null;
        }
    }

    private string? List(JsonElement value, IEntityType? reference, Format format)
    {
        var items = value.EnumerateArray().ToList();
        if (items.Count == 0)
            return null;

        if (reference is not null && items.All(i => i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out _)))
            return string.Join(", ", items.Select(i => Label(reference, i.GetInt32()) ?? $"#{i.GetInt32()}"));

        if (items.All(i => i.ValueKind == JsonValueKind.Object))
            return string.Join("\n", items.Select(i => Object(i, format)));

        if (items.All(i => i.ValueKind == JsonValueKind.String))
            return string.Join(", ", items.Select(i => Moment.TryParse(i.GetString(), out var moment) ? moment.Text(format) : i.GetString()));

        return null;
    }

    /// <summary>A nested value on one line: what it points to first, then its time span, then the rest as "name: value".</summary>
    private string Object(JsonElement value, Format format)
    {
        var properties = value.EnumerateObject().ToList();
        var parts = new List<string>();
        var used = new HashSet<string>(StringComparer.Ordinal);

        foreach (var property in properties)
        {
            if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var id) && ReferenceByName(property.Name) is { } type && Label(type, id) is { } label)
            {
                parts.Add(label);
                used.Add(property.Name);
            }
        }

        var from = properties.FirstOrDefault(p => p.Name.Equals("from", StringComparison.OrdinalIgnoreCase));
        var to = properties.FirstOrDefault(p => p.Name.Equals("to", StringComparison.OrdinalIgnoreCase));
        if (from.Value.ValueKind == JsonValueKind.String && to.Value.ValueKind == JsonValueKind.String && Span(from.Value, to.Value, format) is { } span)
        {
            parts.Add(span);
            used.Add(from.Name);
            used.Add(to.Name);
        }

        foreach (var property in properties.Where(p => !used.Contains(p.Name)))
            parts.Add($"{property.Name}: {Display(property.Value, property.Name, null, format) ?? Raw(property.Value) ?? "–"}");

        return string.Join(" · ", parts);
    }

    /// <summary>"21.12.2026 09:00–13:30" for two times of a day, both written out otherwise. Null when the two are not times of the same kind.</summary>
    private static string? Span(JsonElement from, JsonElement to, Format format)
    {
        if (from.ValueKind != JsonValueKind.String || to.ValueKind != JsonValueKind.String
            || !Moment.TryParse(from.GetString(), out var start) || !Moment.TryParse(to.GetString(), out var end) || start.Kind != end.Kind)
            return null;

        if (start.Kind != MomentKind.DateTime)
            return $"{start.Text(format)} – {end.Text(format)}";

        var (a, b) = (start.Local(format), end.Local(format));
        return a.Date == b.Date
            ? $"{format.Culture.Date(a)} {format.Culture.Time(a)}–{format.Culture.Time(b)}"
            : $"{format.Culture.DateAndTime(a)} – {format.Culture.DateAndTime(b)}";
    }

    private static string LastPart(string field) => field[(field.LastIndexOf('.') + 1)..];

    private enum MomentKind
    {
        DateTime,
        Date,
        Time
    }

    /// <summary>A date, a time or both, as <c>System.Text.Json</c> writes them.</summary>
    private readonly partial record struct Moment(MomentKind Kind, DateTimeOffset? Instant, DateTime Value)
    {
        [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
        private static partial Regex InstantPattern();

        [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?$")]
        private static partial Regex LocalPattern();

        [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
        private static partial Regex DatePattern();

        [GeneratedRegex(@"^\d{2}:\d{2}:\d{2}(\.\d+)?$")]
        private static partial Regex TimePattern();

        public static bool TryParse(string? text, out Moment moment)
        {
            moment = default;
            if (text is null || text.Length is < 8 or > 35)
                return false;

            const DateTimeStyles styles = DateTimeStyles.None;
            if (InstantPattern().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var instant))
                moment = new Moment(MomentKind.DateTime, instant, default);
            else if (LocalPattern().IsMatch(text) && DateTime.TryParse(text, CultureInfo.InvariantCulture, styles, out var local))
                moment = new Moment(MomentKind.DateTime, null, local);
            else if (DatePattern().IsMatch(text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, styles, out var date))
                moment = new Moment(MomentKind.Date, null, date.ToDateTime(TimeOnly.MinValue));
            else if (TimePattern().IsMatch(text) && TimeOnly.TryParse(text, CultureInfo.InvariantCulture, styles, out var time))
                moment = new Moment(MomentKind.Time, null, DateTime.MinValue.Add(time.ToTimeSpan()));
            else
                return false;

            return true;
        }

        /// <summary>The wall-clock time: a moment in the club's (or viewer's) time zone, a value without offset as it is.</summary>
        public DateTime Local(Format format) => Instant is { } instant ? format.ToLocal(instant) : Value;

        public string Text(Format format) => Kind switch
        {
            MomentKind.Date => format.Culture.Date(Value),
            MomentKind.Time => format.Culture.Time(Value),
            _ => format.Culture.DateAndTime(Local(format))
        };
    }
}
