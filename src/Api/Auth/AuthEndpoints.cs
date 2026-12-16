using System.Security.Claims;
using TenantRag.Application.Auth;

namespace TenantRag.Api.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/auth").WithTags("Auth");

        group.MapPost("/login", LoginAsync).AllowAnonymous();
        group.MapGet("/me", MeAsync);

        return routes;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        IAuthService authService,
        TokenIssuer tokenIssuer,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return Results.ValidationProblem(
                new Dictionary<string, string[]>
                {
                    ["crdentials"] = ["Email and password are required."],
                }
            );
        }

        var user = await authService.LoginAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            // Same answer for unknown email, wrong password and locked account: don't help an attacker.
            return Results.Problem(
                title: "Invalid email or password",
                statusCode: StatusCodes.Status401Unauthorized,
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" }
            );
        }

        var (token, expiresIn) = tokenIssuer.Issue(user);
        return Results.Ok(new LoginResponse(token, expiresIn, UserResponse.From(user)));
    }

    private static async Task<IResult> MeAsync(
        ClaimsPrincipal principal,
        IAuthService authService,
        CancellationToken cancellationToken
    )
    {
        if (!Guid.TryParse(principal.FindFirst(TenantClaimTypes.UserId)?.Value, out var userId))
        {
            return Results.Unauthorized();
        }

        var user = await authService.GetUserAsync(userId, cancellationToken);
        return user is null ? Results.Unauthorized() : Results.Ok(UserResponse.From(user));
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
