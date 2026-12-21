using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Search;

namespace Bookennis.Client.Services.Store.Search;

/// <summary>What the search of the menu found in the open club (members, news, events, ...). The pages of the menu are searched in the app.</summary>
public interface ISearchStore : ISemaphoreStore
{
    /// <summary>The server searches from this length on.</summary>
    const int MinLength = 2;

    event Action? OnSearchChanged;

    /// <summary>The text <see cref="Hits"/> belongs to, <c>null</c> before the first search and after <see cref="Clear"/>.</summary>
    string? SearchedText { get; }

    List<SearchHitDto> Hits { get; }

    /// <summary>The last search got no answer (offline, server error), so no hits doesn't mean that there is nothing.</summary>
    bool HasFailed { get; }

    /// <summary>Searches the open club; a search that is still running is dropped.</summary>
    Task Search(string text);

    void Clear();
}
