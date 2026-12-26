using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Evals;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Evals;

namespace TenantRag.Api.Evals;

/// <summary>The evals of the tenant admin's pages (05 §7): the golden set and the runs over it.</summary>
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

        group.MapGet("/runs", ListRunsAsync);
        group
            .MapPost("/runs", StartRunAsync)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);
        group
            .MapGet("/runs/{id:guid}/results", ListResultsAsync)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group
            .MapPut("/runs/{id:guid}/results/{key}/hand-score", ScoreByHandAsync)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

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

    private static async Task<Ok<IReadOnlyList<EvalRunView>>> ListRunsAsync(
        IEvalRuns runs,
        CancellationToken cancellationToken
    ) => TypedResults.Ok(await runs.ListAsync(cancellationToken));

    /// <summary>
    /// Queues a run over the whole golden set and returns at once: the run takes minutes and is paid,
    /// about one chat answer per question (07 §5). The body is optional; the reranker is on by default.
    /// </summary>
    private static async Task<Results<Accepted<StartRunResponse>, ProblemHttpResult>> StartRunAsync(
        StartRunRequest? request,
        IEvalRuns runs,
        IEvalQueue queue,
        ITenantContext tenantContext,
        CancellationToken cancellationToken
    )
    {
        var queued = await runs.QueueAsync(
            request?.Reranker ?? EvalReranker.CrossEncoder,
            cancellationToken
        );
        switch (queued.Outcome)
        {
            case EvalQueueOutcome.NoGoldenQuestions:
                return TypedResults.Problem(
                    title: "No golden questions",
                    statusCode: StatusCodes.Status400BadRequest,
                    detail: "Import a golden file first.",
                    extensions: new Dictionary<string, object?> { ["code"] = "no_golden_questions" }
                );
            case EvalQueueOutcome.RunInProgress:
                return TypedResults.Problem(
                    title: "A run is in progress",
                    statusCode: StatusCodes.Status409Conflict,
                    detail: "Wait until the current run has finished.",
                    extensions: new Dictionary<string, object?> { ["code"] = "run_in_progress" }
                );
        }

        var runId = queued.RunId!.Value;
        queue.Enqueue(tenantContext.TenantId!.Value, runId);
        return TypedResults.Accepted(
            $"/api/v1/admin/evals/runs/{runId}/results",
            new StartRunResponse(runId)
        );
    }

    private static async Task<
        Results<Ok<IReadOnlyList<EvalResultView>>, NotFound>
    > ListResultsAsync(Guid id, IEvalRuns runs, CancellationToken cancellationToken) =>
        await runs.ListResultsAsync(id, cancellationToken) is { } results
            ? TypedResults.Ok(results)
            : TypedResults.NotFound();

    /// <summary>Your scores for one answer of a run, to calibrate the judge (07 §4.3). Free: no AI call.</summary>
    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> ScoreByHandAsync(
        Guid id,
        string key,
        HandScoreRequest request,
        IEvalRuns runs,
        CancellationToken cancellationToken
    )
    {
        if (!JudgeVerdict.IsScore(request.Faithfulness) || !JudgeVerdict.IsScore(request.Relevance))
        {
            return TypedResults.Problem(
                title: "Invalid score",
                statusCode: StatusCodes.Status400BadRequest,
                detail: "Faithfulness and relevance are whole numbers from 1 to 5.",
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_score" }
            );
        }

        var outcome = await runs.ScoreByHandAsync(
            id,
            key,
            request.Faithfulness,
            request.Relevance,
            cancellationToken
        );
        return outcome switch
        {
            HandScoreOutcome.NotFound => TypedResults.NotFound(),
            HandScoreOutcome.NoAnswer => TypedResults.Problem(
                title: "No answer to score",
                statusCode: StatusCodes.Status400BadRequest,
                detail: "This question failed with an error, so it has no answer.",
                extensions: new Dictionary<string, object?> { ["code"] = "no_answer" }
            ),
            _ => TypedResults.NoContent(),
        };
    }
}

/// <summary>Scores from 1 to 5, on the judge's scale (07 §4.2).</summary>
public sealed record HandScoreRequest(int Faithfulness, int Relevance);

/// <param name="Reranker">Leave it out for the chat's reranker; None to measure without one (ADR-003).</param>
public sealed record StartRunRequest(EvalReranker? Reranker);

public sealed record StartRunResponse(Guid RunId);

/// <summary>A golden file: its questions, in any order.</summary>
public sealed record GoldenSetRequest(IReadOnlyList<GoldenQuestionInput>? Questions);

/// <summary>How many questions the import added, changed, left as they were and removed.</summary>
public sealed record GoldenImportResponse(int Added, int Changed, int Unchanged, int Removed);
