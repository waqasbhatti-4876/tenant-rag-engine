using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Evals;

namespace TenantRag.Api.Evals;

/// <summary>The evals of the tenant admin's pages (05 §7): the golden set first; runs follow.</summary>
public static class EvalEndpoints
{
    public static IEndpointRouteBuilder MapEvalEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .MapGroup("/admin/evals")
            .WithTags("Evals")
            .RequireAuthorization(Policies.TenantAdmin);

        group.MapGet("/golden-questions", ListGoldenQuestionsAsync);
        group
            .MapPut("/golden-questions", ImportGoldenQuestionsAsync)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return routes;
    }

    private static async Task<Ok<IReadOnlyList<GoldenQuestionView>>> ListGoldenQuestionsAsync(
        IGoldenQuestions goldenQuestions,
        CancellationToken cancellationToken
    ) => TypedResults.Ok(await goldenQuestions.ListAsync(cancellationToken));

    /// <summary>The body is a golden file as it is (tests/golden/*.json).</summary>
    private static async Task<
        Results<Ok<GoldenImportResponse>, ProblemHttpResult>
    > ImportGoldenQuestionsAsync(
        GoldenSetRequest request,
        IGoldenQuestions goldenQuestions,
        CancellationToken cancellationToken
    )
    {
        var import = await goldenQuestions.ImportAsync(request.Questions ?? [], cancellationToken);
        if (import.Problems.Count > 0)
        {
            return TypedResults.Problem(
                title: "Invalid golden set",
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Nothing was saved. Fix the problems and import the file again.",
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "invalid_golden_set",
                    ["problems"] = import.Problems,
                }
            );
        }

        return TypedResults.Ok(
            new GoldenImportResponse(import.Added, import.Changed, import.Unchanged, import.Removed)
        );
    }
}

/// <summary>A golden file: its questions, in any order.</summary>
public sealed record GoldenSetRequest(IReadOnlyList<GoldenQuestionInput>? Questions);

/// <summary>How many questions the import added, changed, left as they were and removed.</summary>
public sealed record GoldenImportResponse(int Added, int Changed, int Unchanged, int Removed);
