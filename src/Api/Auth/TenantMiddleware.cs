using TenantRag.Application.Tenancy;

namespace TenantRag.Api.Auth;

/// <summary>
/// Runs after authentication: copies the tenant from the validated JWT into the scoped TenantContext.
/// The tenant never comes from the URL, a header or the body (05-api-contracts.md §1).
/// </summary>
public sealed class TenantMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext httpContext, TenantContext tenantContext)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var claim = httpContext.User.FindFirst(TenantClaimTypes.TenantId)?.Value;
            if (!Guid.TryParse(claim, out var tenantId))
            {
                // A valid signature but no tenant: never guess. Treat as unauthenticated.
                httpContext.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            tenantContext.SetTenant(tenantId);
        }

        await next(httpContext);
    }
}
