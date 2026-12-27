using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using TenantRag.Api.RateLimiting;
using TenantRag.Application.Auth;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;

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

        // The demo buttons: always mapped, so the OpenAPI document and the Angular types have them;
        // with the demo off or a shared API key missing, the list is empty and every demo login gets 404.
        group.MapGet("/demo-accounts", GetDemoAccounts).AllowAnonymous();
        group
            .MapPost("/demo-login", DemoLoginAsync)
            .AllowAnonymous()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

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
            return TooManyAttempts(httpContext);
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

    private static Ok<DemoAccountsResponse> GetDemoAccounts(
        IOptions<DemoOptions> options,
        IAiKeys keys
    )
    {
        var demo = options.Value;
        DemoAccountResponse[] accounts = IsDemoOn(demo, keys)
            ? [.. demo.Accounts.Select(a => new DemoAccountResponse(a.TenantSlug, a.Label))]
            : [];
        // Only with the demo on: elsewhere it is nobody's business which keys the app has.
        IReadOnlyList<AiProvider> missingKeys = demo.Enabled ? keys.MissingSharedKeys : [];
        return TypedResults.Ok(new DemoAccountsResponse(accounts, missingKeys));
    }

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> DemoLoginAsync(
        DemoLoginRequest request,
        HttpContext httpContext,
        IOptions<DemoOptions> options,
        IAiKeys keys,
        RateLimits rateLimits,
        IAuthService authService,
        TokenIssuer tokenIssuer,
        CancellationToken cancellationToken
    )
    {
        var demo = options.Value;
        if (!IsDemoOn(demo, keys))
        {
            return DemoUnavailable();
        }

        // Before anything else: each demo login costs a token, and later questions cost money.
        if (!rateLimits.TryDemoLogin(httpContext.Connection.RemoteIpAddress?.ToString()))
        {
            return TooManyAttempts(httpContext);
        }

        // The browser only chooses the tenant; which user that means comes from the settings.
        var account = demo.Accounts.FirstOrDefault(a =>
            string.Equals(a.TenantSlug, request.TenantSlug, StringComparison.OrdinalIgnoreCase)
        );
        var user = account is null
            ? null
            : await authService.FindDemoUserAsync(account.Email, cancellationToken);
        if (user is null)
        {
            return DemoUnavailable();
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

    private static ProblemHttpResult TooManyAttempts(HttpContext httpContext)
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

    /// <summary>The demo tenants ask with the shared keys, so without both there is nothing to show.</summary>
    private static bool IsDemoOn(DemoOptions demo, IAiKeys keys) =>
        demo.Enabled && keys.MissingSharedKeys.Count == 0;

    private static ProblemHttpResult DemoUnavailable() =>
        TypedResults.Problem(
            title: "This demo is not available",
            statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = "demo_unavailable" }
        );
}

public sealed record LoginRequest(string Email, string Password);

public sealed record DemoLoginRequest(string TenantSlug);

public sealed record DemoAccountResponse(string TenantSlug, string Label);

/// <param name="Accounts">One button each. Empty when the demo is off or a shared key is missing.</param>
/// <param name="MissingKeys">The shared keys the demo still needs, for whoever runs the app.</param>
public sealed record DemoAccountsResponse(
    IReadOnlyList<DemoAccountResponse> Accounts,
    IReadOnlyList<AiProvider> MissingKeys
);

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
