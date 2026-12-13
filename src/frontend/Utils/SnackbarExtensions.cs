using System.Net;
using System.Text.RegularExpressions;
using Bookennis.Client.Services;
using Bookennis.Client.Services.HttpClients;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace Bookennis.Client.Utils;

public static partial class SnackbarExtensions
{
    public static void ShowErrorDetails(this ISnackbar snackbar, HttpResult response, IStringLocalizer locale)
    {
        string errorToDisplay;
        var error = response.ErrorCodeResponse;
        if (error is { ErrorCode: "IdentityError", ErrorDetail: not null })
        {
            // Distinct: the user name is the email address, so a taken address comes as DuplicateUserName and DuplicateEmail
            var errors = error.ErrorDetail.Select(x => locale[x].Value).Distinct().ToList();
            //translate codes here to meaningful responses for user via resx file
            errorToDisplay = errors.Count != 0 ? string.Join(Environment.NewLine, errors) : error.Message;
        }
        // The server was not reached (NetworkErrorHandler) or the proxy answered for it while it restarts
        else if (error?.ErrorCode == NetworkErrorHandler.ErrorCode || (error is null && response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout))
        {
            errorToDisplay = locale["Error_Network"];
        }
        // 429 comes from the rate limiter (TooManyRequests)
        else if (response.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.TooManyRequests && error?.ErrorCode is not null)
        {
            errorToDisplay = locale.LocalizeErrorCode(error.ErrorCode, error.ErrorDetail);
        }
        else
        {
            // No error code: a text for the user instead of the bare status code
            errorToDisplay = response.StatusCode == HttpStatusCode.NotFound ? locale["Error_NotFound"] : locale["Error_Unexpected"];
        }

        snackbar.Add(errorToDisplay, Severity.Error);
    }

    /// <summary>
    /// The message of a backend error code (the key in <c>BackendErrorCodeLocale</c>) with its error details as format arguments,
    /// e.g. for the per-slot errors of a batch booking.
    /// </summary>
    public static string LocalizeErrorCode(this IStringLocalizer locale, string errorCode, string[]? errorDetails)
    {
        var text = locale[errorCode].Value;
        var needed = Placeholder().Matches(text).Select(m => int.Parse(m.Groups["index"].Value, System.Globalization.CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
        // Some places of the API send a code without the details its text shows (e.g. a fallback deep in the domain):
        // string.Format would throw, so the text is shown without its placeholders
        if ((errorDetails?.Length ?? 0) < needed)
            return MissingDetail().Replace(text, "");
        return errorDetails is not null
            ? locale[errorCode, FormatModuleDetails(locale, errorCode, FormatMoneyDetails(errorCode, errorDetails))]
            : text;
    }

    [GeneratedRegex(@"(?<!\{)\{(?<index>\d+)[^{}]*\}")]
    private static partial Regex Placeholder();

    /// <summary>A placeholder with what belongs to it: " ({0})", " #{0}" or "{0}".</summary>
    [GeneratedRegex(@"\s*\((?<!\{)\{\d+[^{}]*\}\)|\s*#?(?<!\{)\{\d+[^{}]*\}")]
    private static partial Regex MissingDetail();

    /// <summary>Error codes whose first detail is a module as its enum name: shown with its localized name (<c>Module_{name}</c>).</summary>
    private static readonly HashSet<string> ModuleErrorCodes = ["ClubModuleNotIncluded", "BillingGrantOverlapsFreeGrant", "BillingGrantOverlapsPurchase"];

    /// <summary>
    /// The module of <see cref="ModuleErrorCodes"/> is shown with its localized name. The grant errors carry the last day of the grant in
    /// the way as second detail (ISO date, empty without an end): shown as "until 31.12.2027" or "without an end".
    /// </summary>
    private static object[] FormatModuleDetails(IStringLocalizer locale, string errorCode, object[] details)
    {
        if (ModuleErrorCodes.Contains(errorCode) && details is [string module, ..] && locale[$"Module_{module}"] is { ResourceNotFound: false } name)
            details[0] = name.Value;
        if (errorCode is "BillingGrantOverlapsFreeGrant" or "BillingGrantOverlapsPurchase" && details is [_, string day, ..])
            details[1] = DateOnly.TryParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
                ? locale["BillingGrantUntil", date.ToString("d", System.Globalization.CultureInfo.CurrentCulture)].Value
                : locale["BillingGrantNoEnd"].Value;
        return details;
    }

    /// <summary>Error codes whose first detail is an amount (invariant, e.g. "12.50"): it is shown in the club's currency and format.</summary>
    private static readonly HashSet<string> MoneyErrorCodes = ["AccountingAmountInvalid", "AccountingBankTransactionAmountMismatch"];

    private static object[] FormatMoneyDetails(string errorCode, string[] errorDetails)
    {
        var details = errorDetails.Cast<object>().ToArray();
        if (MoneyErrorCodes.Contains(errorCode) && details.Length > 0
            && decimal.TryParse(errorDetails[0], System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var amount))
            details[0] = Bookennis.Shared.Utils.RegionalCulture.Current.Money(amount);
        return details;
    }
}
