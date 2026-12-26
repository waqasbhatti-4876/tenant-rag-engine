namespace TenantRag.Api.Security;

/// <summary>
/// Headers on every Api response (08 §4). The Api sends JSON and PDFs, never a page, so its policy allows
/// nothing to run or load, and nothing may frame it. The Angular app's own policy (and HSTS) comes from
/// Caddy, which serves the app (09 §3).
/// </summary>
public static class SecurityHeaders
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(
            (context, next) =>
            {
                // When the response starts, not now: the exception handler clears the headers of a
                // failed response before it writes its own.
                context.Response.OnStarting(() =>
                {
                    var headers = context.Response.Headers;
                    headers.ContentSecurityPolicy = ContentSecurityPolicy;
                    headers.XContentTypeOptions = "nosniff";
                    headers.XFrameOptions = "DENY"; // frame-ancestors, for browsers that predate it
                    headers["Referrer-Policy"] = "no-referrer";
                    return Task.CompletedTask;
                });
                return next(context);
            }
        );
}
