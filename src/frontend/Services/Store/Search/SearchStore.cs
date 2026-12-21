using Bookennis.Client.Services.HttpClients.Search;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Search;

namespace Bookennis.Client.Services.Store.Search;

public class SearchStore(ISearchHttpClient httpClient) : SemaphoreStore, ISearchStore
{
    private int version;

    public event Action? OnSearchChanged;

    public string? SearchedText { get; private set; }

    public List<SearchHitDto> Hits { get; private set; } = [];

    public bool HasFailed { get; private set; }

    public async Task Search(string text)
    {
        var current = ++version;
        await RunInLoadingContextAsync(async cancellationToken =>
        {
            var result = await httpClient.Search(text, cancellationToken);
            // Cleared or searched again in the meantime
            if (current != version)
                return;

            Hits = result is { Success: true, Dto: not null } ? result.Dto.Hits : [];
            HasFailed = !result.Success;
            SearchedText = text;
            OnSearchChanged?.Invoke();
        }, nameof(Search));
    }

    public void Clear()
    {
        version++;
        Hits = [];
        HasFailed = false;
        SearchedText = null;
        OnSearchChanged?.Invoke();
    }
}
