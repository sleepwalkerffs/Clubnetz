using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.HttpClients.Accounting;

/// <summary>A new photo or PDF of a receipt.</summary>
public record ReceiptUpload(string FileName, byte[] Data);

/// <summary>The receipts the member sent to the treasurer (<c>api/Clubs/{clubId}/ExpenseClaims</c>).</summary>
public interface IExpenseClaimsHttpClient
{
    Task<HttpResult<MyExpenseClaimsDto>> GetMine(CancellationToken cancellationToken = default);

    /// <summary>Sends a new receipt (<paramref name="expenseClaimId"/> = null) or a changed one again.</summary>
    Task<HttpResult<ExpenseClaimDto>> Save(int? expenseClaimId, SaveExpenseClaimModel model, IReadOnlyCollection<ReceiptUpload> files, CancellationToken cancellationToken = default);
    Task<HttpResult> Delete(int expenseClaimId, CancellationToken cancellationToken = default);
    Task<HttpResult<FileDownload>> GetFile(int expenseClaimId, int receiptId, CancellationToken cancellationToken = default);
}

public class ExpenseClaimsHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IExpenseClaimsHttpClient
{
    public async Task<HttpResult<MyExpenseClaimsDto>> GetMine(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("", cancellationToken)).AsHttpResult<MyExpenseClaimsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ExpenseClaimDto>> Save(int? expenseClaimId, SaveExpenseClaimModel model, IReadOnlyCollection<ReceiptUpload> files, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(model.Purpose ?? ""), nameof(model.Purpose));
        form.Add(new StringContent(model.AmountCents.ToString(CultureInfo.InvariantCulture)), nameof(model.AmountCents));
        form.Add(new StringContent(model.ReceiptDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), nameof(model.ReceiptDate));
        form.Add(new StringContent(model.PaidBy.ToString()), nameof(model.PaidBy));
        if (!string.IsNullOrWhiteSpace(model.Iban))
            form.Add(new StringContent(model.Iban), nameof(model.Iban));
        foreach (var id in model.KeptFileIds)
            form.Add(new StringContent(id.ToString(CultureInfo.InvariantCulture)), nameof(model.KeptFileIds));
        foreach (var file in files)
        {
            var content = new ByteArrayContent(file.Data);
            // The backend derives the content type from the file extension
            content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(content, "files", file.FileName);
        }

        return await (expenseClaimId is { } claimId
            ? await httpClient.PutAsync($"{claimId}", form, cancellationToken)
            : await httpClient.PostAsync("", form, cancellationToken)).AsHttpResult<ExpenseClaimDto>(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult> Delete(int expenseClaimId, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"{expenseClaimId}", cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<FileDownload>> GetFile(int expenseClaimId, int receiptId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"{expenseClaimId}/files/{receiptId}", cancellationToken)).AsFileHttpResult(jsonOptions, cancellationToken);
}
