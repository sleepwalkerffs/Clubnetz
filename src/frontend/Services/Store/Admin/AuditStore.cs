using Bookennis.Client.Services.HttpClients.Admin;
using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Admin.Audit;

namespace Bookennis.Client.Services.Store.Admin;

public class AuditStore(IAuditHttpClient auditHttpClient) : SemaphoreStore, IAuditStore
{
    private AuditEventFilter? currentFilter;
    private string? nextCursor;

    public event Action? OnEventsChanged;

    public List<AuditEventListItem> Events { get; private set; } = [];
    public bool EventsLoaded { get; private set; }
    public bool HasMore => nextCursor is not null;
    public AuditFilterOptions? Options { get; private set; }

    public Task LoadOptions()
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            var result = await auditHttpClient.GetOptions(cancellationToken);
            if (result is { Success: true, Dto: not null })
            {
                Options = result.Dto;
                OnEventsChanged?.Invoke();
            }
        }, nameof(LoadOptions));

    public Task LoadEvents(AuditEventFilter filter)
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            currentFilter = filter;
            filter.Cursor = null;
            EventsLoaded = false;
            var countsTask = auditHttpClient.GetCounts(filter, UtcOffsetMinutes, cancellationToken);
            var result = await auditHttpClient.GetEvents(filter, cancellationToken);
            var counts = await countsTask;
            Counts = counts is { Success: true } ? counts.Dto : null;
            if (result is { Success: true, Dto: not null })
            {
                Events = Merge([], result.Dto);
                nextCursor = result.Dto.NextCursor;
                EventsLoaded = true;
                OnEventsChanged?.Invoke();
            }
        }, nameof(LoadEvents));

    public Task LoadMore()
        => RunInLoadingContextAsync(async cancellationToken =>
        {
            if (currentFilter is null || nextCursor is null)
                return;

            currentFilter.Cursor = nextCursor;
            var result = await auditHttpClient.GetEvents(currentFilter, cancellationToken);
            if (result is { Success: true, Dto: not null })
            {
                Events = Merge(Events, result.Dto);
                nextCursor = result.Dto.NextCursor;
                OnEventsChanged?.Invoke();
            }
        }, nameof(LoadMore));

    public AuditEventCounts? Counts { get; private set; }

    private static int UtcOffsetMinutes => (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes;

    /// <summary>
    /// A page comes with the rest of the request it ends in (<see cref="AuditEventPage.RequestTail"/>), which the next page brings again:
    /// every entry once, newest first.
    /// </summary>
    private static List<AuditEventListItem> Merge(List<AuditEventListItem> loaded, AuditEventPage page)
        => loaded.Concat(page.Items).Concat(page.RequestTail)
                 .DistinctBy(e => e.Id)
                 .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                 .ToList();

    public Task<HttpResult<FileDownload>> Export(AuditEventFilter filter)
        => auditHttpClient.Export(filter);

    public async Task<AuditEventDetail?> LoadEvent(long id)
    {
        AuditEventDetail? detail = null;
        await RunInLoadingContextAsync(async cancellationToken =>
        {
            var result = await auditHttpClient.GetEvent(id, UtcOffsetMinutes, cancellationToken);
            if (result is { Success: true, Dto: not null })
                detail = result.Dto;
        }, nameof(LoadEvent));
        return detail;
    }
}
