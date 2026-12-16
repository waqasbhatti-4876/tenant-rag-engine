using System.Security.Claims;

namespace TenantRag.Api.Auth;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in user's id from the validated JWT ("sub").</summary>
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirst(TenantClaimTypes.UserId)?.Value, out var id)
            ? id
            : throw new InvalidOperationException("The token has no valid user id.");
}
