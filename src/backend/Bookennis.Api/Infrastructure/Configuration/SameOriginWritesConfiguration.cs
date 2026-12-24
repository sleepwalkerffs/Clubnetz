using System.Net;
using Bookennis.Api.Infrastructure.Identity;

namespace Bookennis.Api.Infrastructure.Configuration;

public static class SameOriginWritesConfiguration
{
    /// <summary>The client served by its own dev server (see the CORS policy): another origin, but ours.</summary>
    public const string DevelopmentClientOrigin = "https://localhost:7026";

    /// <summary>
    /// A signed-in browser may only change something from the app itself. The session cookie is SameSite=Lax, which stops
    /// other sites, but not another subdomain of ours (demo, stage, review environments): a form there could post an upload
    /// (multipart needs no CORS preflight) with the visitor's cookie. Browsers say where a request comes from in
    /// <c>Sec-Fetch-Site</c>, so a write with the cookie from anywhere but this origin is refused.
    /// Requests without the cookie (API keys, webhooks) and clients that don't send the header are not affected.
    /// </summary>
    public static void UseSameOriginWrites(this WebApplication app)
    {
        var allowDevelopmentClient = app.Environment.IsDevelopment();

        app.Use(async (context, next) =>
        {
            if (IsForeignWrite(context.Request, allowDevelopmentClient))
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }

            await next();
        });
    }

    public static bool IsForeignWrite(HttpRequest request, bool allowDevelopmentClient)
    {
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method) || HttpMethods.IsTrace(request.Method))
            return false;
        if (!request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!request.Cookies.ContainsKey(CustomAuthenticationSchemes.Cookie))
            return false;

        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (!site.Equals("cross-site", StringComparison.OrdinalIgnoreCase) && !site.Equals("same-site", StringComparison.OrdinalIgnoreCase))
            return false;

        return !(allowDevelopmentClient && request.Headers.Origin.ToString().Equals(DevelopmentClientOrigin, StringComparison.OrdinalIgnoreCase));
    }
}
