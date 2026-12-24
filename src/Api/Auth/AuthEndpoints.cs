using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.RateLimiting;
using TenantRag.Application.Auth;

namespace TenantRag.Api.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/auth").WithTags("Auth");

        // Typed results put the response types in the OpenAPI document (and the Angular types made
        // from it); error responses are listed by hand, as their status is only known at run time.
        group
            .MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);
        group.MapGet("/me", MeAsync);

        return routes;
    }

    private static async Task<
        Results<Ok<LoginResponse>, ValidationProblem, ProblemHttpResult>
    > LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        RateLimits rateLimits,
        IAuthService authService,
        TokenIssuer tokenIssuer,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return TypedResults.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["credentials"] = ["Email and password are required."],
                }
            );
        }

        // Before the password is checked: guessing gets 5 tries a minute (08 T6). The lockout after
        // 10 failures stops slow guessing too.
        var ipAddress = httpContext.Connection.RemoteIpAddress?.ToString();
        if (!rateLimits.TryLogin(ipAddress, request.Email))
        {
            httpContext.Response.Headers.RetryAfter = RateLimits.RetryAfterSeconds.ToString(
                CultureInfo.InvariantCulture
            );
            return TypedResults.Problem(
                title: "Too many login attempts",
                detail: "Wait a minute, then try again.",
                statusCode: StatusCodes.Status429TooManyRequests,
                extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" }
            );
        }

        var user = await authService.LoginAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            // Same answer for unknown email, wrong password and locked account: don't help an attacker.
            return TypedResults.Problem(
                title: "Invalid email or password",
                statusCode: StatusCodes.Status401Unauthorized,
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" }
            );
        }

        var (token, expiresIn) = tokenIssuer.Issue(user);
        return TypedResults.Ok(new LoginResponse(token, expiresIn, UserResponse.From(user)));
    }

    private static async Task<Results<Ok<UserResponse>, UnauthorizedHttpResult>> MeAsync(
        ClaimsPrincipal principal,
        IAuthService authService,
        CancellationToken cancellationToken
    )
    {
        if (!Guid.TryParse(principal.FindFirst(TenantClaimTypes.UserId)?.Value, out var userId))
        {
            return TypedResults.Unauthorized();
        }

        var user = await authService.GetUserAsync(userId, cancellationToken);
        return user is null
            ? TypedResults.Unauthorized()
            : TypedResults.Ok(UserResponse.From(user));
    }
}

public sealed record LoginRequest(string Email, string Password);

public sealed record LoginResponse(string AccessToken, int ExpiresIn, UserResponse User);

public sealed record TenantResponse(Guid Id, string Name);

public sealed record UserResponse(
    Guid Id,
    string Email,
    string DisplayName,
    string Role,
    TenantResponse Tenant
)
{
    public static UserResponse From(AuthenticatedUser user) =>
        new(
            user.Id,
            user.Email,
            user.DisplayName,
            user.Role,
            new TenantResponse(user.TenantId, user.TenantName)
        );
}
