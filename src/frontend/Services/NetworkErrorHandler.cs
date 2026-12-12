using System.Net;
using System.Net.Http.Json;
using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Client.Services;

/// <summary>
/// Turns a request that never reached the server (offline on the court, the server restarting) into a 503 with the error code
/// <see cref="ErrorCode"/>. The fetch of the browser throws an <see cref="HttpRequestException"/> then, which would leave the
/// event handler of the page unhandled and stop the app; as a response the stores return a failed <c>HttpResult</c> and
/// <c>SnackbarExtensions.ShowErrorDetails</c> tells the user to check the connection.
/// </summary>
public class NetworkErrorHandler : DelegatingHandler
{
    public const string ErrorCode = "NetworkError";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            return await base.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException) when (!cancellationToken.IsCancellationRequested)
        {
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                RequestMessage = request,
                Content = JsonContent.Create(new ErrorCodeResponse("The server could not be reached.", ErrorCode, null)),
            };
        }
    }
}
