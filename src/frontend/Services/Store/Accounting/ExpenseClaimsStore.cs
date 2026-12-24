using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.Accounting;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.Store.Accounting;

/// <summary>The receipts the member sent to the treasurer of the selected club.</summary>
public interface IExpenseClaimsStore : ISemaphoreStore
{
    event Action? OnExpenseClaimsChanged;

    MyExpenseClaimsDto? Mine { get; }
    Task Load();
    Task<HttpResult<ExpenseClaimDto>> Save(int? expenseClaimId, SaveExpenseClaimModel model, IReadOnlyCollection<ReceiptUpload> files);
    Task<HttpResult> Delete(int expenseClaimId);
    Task<HttpResult<FileDownload>> GetFile(int expenseClaimId, int receiptId);
}

public class ExpenseClaimsStore(IExpenseClaimsHttpClient httpClient) : SemaphoreStore, IExpenseClaimsStore
{
    public event Action? OnExpenseClaimsChanged;

    public MyExpenseClaimsDto? Mine { get; private set; }

    /// <summary>Tells the page again once the saving is over: it would otherwise keep its buttons disabled.</summary>
    private async Task<HttpResult> SaveAndAnnounce(Func<CancellationToken, Task<HttpResult>> action, string name)
    {
        var result = await RunInSavingContextAsync(action, name);
        OnExpenseClaimsChanged?.Invoke();
        return result;
    }

    public Task Load() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetMine(cancellationToken);
        Mine = response is { Success: true, Dto: not null } ? response.Dto : null;
        if (Mine is not null)
            Pages.ClubShell.Accounting.AccountingHelpers.UseRegion(Mine.Country, Mine.Currency, null);
        OnExpenseClaimsChanged?.Invoke();
    }, nameof(Load));

    public async Task<HttpResult<ExpenseClaimDto>> Save(int? expenseClaimId, SaveExpenseClaimModel model, IReadOnlyCollection<ReceiptUpload> files)
        => (HttpResult<ExpenseClaimDto>)await SaveAndAnnounce(async cancellationToken =>
        {
            var result = await httpClient.Save(expenseClaimId, model, files, cancellationToken);
            if (result.Success)
                await Load();

            return result;
        }, nameof(Save));

    public Task<HttpResult> Delete(int expenseClaimId)
        => SaveAndAnnounce(async cancellationToken =>
        {
            var result = await httpClient.Delete(expenseClaimId, cancellationToken);
            if (result.Success)
                await Load();

            return result;
        }, nameof(Delete));

    public Task<HttpResult<FileDownload>> GetFile(int expenseClaimId, int receiptId) => httpClient.GetFile(expenseClaimId, receiptId);
}
