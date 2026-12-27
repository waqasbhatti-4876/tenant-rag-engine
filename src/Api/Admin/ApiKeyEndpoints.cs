using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;

namespace TenantRag.Api.Admin;

/// <summary>The tenant's own API keys (BYOK). No response ever contains a key, only its last four characters.</summary>
public static class ApiKeyEndpoints
{
    public const int MinKeyLength = 20;
    public const int MaxKeyLength = 300;

    public static IEndpointRouteBuilder MapApiKeyEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .MapGroup("/admin/api-keys")
            .WithTags("Admin")
            .RequireAuthorization(Policies.TenantAdmin);

        group.MapGet("/", GetAsync);
        group
            .MapPut("/{provider}", SaveAsync)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        group
            .MapPost("/{provider}/test", TestAsync)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        group.MapDelete("/{provider}", RemoveAsync).ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<Ok<ApiKeysStatus>> GetAsync(
        ITenantApiKeys keys,
        CancellationToken cancellationToken
    ) => TypedResults.Ok(await keys.GetStatusAsync(cancellationToken));

    private static async Task<Results<NoContent, ProblemHttpResult>> SaveAsync(
        string provider,
        SaveApiKeyRequest request,
        ITenantApiKeys keys,
        CancellationToken cancellationToken
    )
    {
        if (!TryRead(provider, out var aiProvider))
            return NoKey();

        var key = request.Key?.Trim() ?? "";
        // Visible ASCII only: the key becomes part of an HTTP header.
        if (key.Length is < MinKeyLength or > MaxKeyLength || key.Any(c => c is <= ' ' or > '~'))
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "invalid_key",
                "This does not look like an API key"
            );
        }

        return await keys.SaveAsync(aiProvider, key, cancellationToken) switch
        {
            SaveKeyResult.Saved => TypedResults.NoContent(),
            SaveKeyResult.Rejected => Rejected(),
            SaveKeyResult.Unreachable => Unreachable(),
            _ => Problem(
                StatusCodes.Status503ServiceUnavailable,
                "keys_not_set_up",
                "This app cannot store API keys yet",
                "Whoever runs the app has to set TenantKeys:MasterKey first."
            ),
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> TestAsync(
        string provider,
        ITenantApiKeys keys,
        CancellationToken cancellationToken
    )
    {
        if (!TryRead(provider, out var aiProvider))
            return NoKey();

        return await keys.TestAsync(aiProvider, cancellationToken) switch
        {
            KeyCheck.Accepted => TypedResults.NoContent(),
            KeyCheck.Rejected => Rejected(),
            KeyCheck.Unreachable => Unreachable(),
            _ => NoKey(),
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoveAsync(
        string provider,
        ITenantApiKeys keys,
        CancellationToken cancellationToken
    ) =>
        TryRead(provider, out var aiProvider)
        && await keys.RemoveAsync(aiProvider, cancellationToken)
            ? TypedResults.NoContent()
            : NoKey();

    /// <summary>By hand, because ASP.NET reads enums in a URL case-sensitively and accepts any number.</summary>
    private static bool TryRead(string text, out AiProvider provider) =>
        Enum.TryParse(text, ignoreCase: true, out provider) && Enum.IsDefined(provider);

    private static ProblemHttpResult Rejected() =>
        Problem(
            StatusCodes.Status400BadRequest,
            "key_rejected",
            "The provider did not accept this key",
            "Check that it is complete and active, and that its account has credit."
        );

    private static ProblemHttpResult Unreachable() =>
        Problem(
            StatusCodes.Status503ServiceUnavailable,
            "provider_unreachable",
            "The provider did not answer, so the key could not be checked",
            "Try again in a minute."
        );

    private static ProblemHttpResult NoKey() =>
        Problem(StatusCodes.Status404NotFound, "no_key", "Your team has no such key");

    private static ProblemHttpResult Problem(
        int status,
        string code,
        string title,
        string? detail = null
    ) =>
        TypedResults.Problem(
            title: title,
            detail: detail,
            statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code }
        );
}

public sealed record SaveApiKeyRequest(string Key);
