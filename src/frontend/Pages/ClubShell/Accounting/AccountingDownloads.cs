using Bookennis.Client.Localization;
using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Utils;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MudBlazor;

namespace Bookennis.Client.Pages.ClubShell.Accounting;

public static class AccountingDownloads
{
    /// <summary>Hands a loaded file to the browser, or says why there is none.</summary>
    public static async Task Save(this IJSRuntime jsRuntime, HttpResult<FileDownload> result, ISnackbar snackbar, IStringLocalizer<BackendErrorCodeLocale> backendLocale)
    {
        if (result is not { Success: true, Dto: not null })
        {
            snackbar.ShowErrorDetails(result, backendLocale);
            return;
        }

        using var streamReference = new DotNetStreamReference(new MemoryStream(result.Dto.Data));
        await jsRuntime.InvokeVoidAsync("App.downloadFileFromStream", result.Dto.FileName, streamReference);
    }
}
