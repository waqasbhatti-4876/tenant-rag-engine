using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Documents;
using TenantRag.Domain.Documents;
using TenantRag.Infrastructure.Documents;

namespace TenantRag.Api.Documents;

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/documents").WithTags("Documents");

        group
            .MapPost("/", UploadAsync)
            // JWT in a header (not cookies) means no CSRF risk, so the form anti-forgery check is not needed.
            .DisableAntiforgery()
            // Kestrel's default limit is 30 MB; allow our 50 MB plus room for the multipart envelope.
            .WithMetadata(
                new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(
                    DocumentService.MaxSizeBytes + 1024 * 1024
                )
            )
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

        group.MapGet("/", ListAsync);

        // Every role may read the files of its own tenant: the viewer opens a cited page (06 §5).
        group
            .MapGet("/{id:guid}/file", OpenFileAsync)
            .Produces<Stream>(StatusCodes.Status200OK, "application/pdf")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group
            .MapPost("/{id:guid}/retry", RetryAsync)
            .RequireAuthorization(Policies.TenantAdmin)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group
            .MapDelete("/{id:guid}", DeleteAsync)
            .RequireAuthorization(Policies.TenantAdmin)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<Results<Accepted<UploadResponse>, ProblemHttpResult>> UploadAsync(
        IFormFile? file,
        ClaimsPrincipal principal,
        IDocumentService document,
        CancellationToken cancellationToken
    )
    {
        if (file is null || file.Length == 0)
        {
            return Problem(
                StatusCodes.Status400BadRequest,
                "No file",
                "file_missing",
                "Send the PDF in the form field 'file'."
            );
        }

        var result = await document.UploadAsync(
            new UploadRequest(
                principal.GetUserId(),
                file.FileName,
                file.Length,
                file.OpenReadStream
            ),
            cancellationToken
        );

        return result.Outcome switch
        {
            UploadOutcome.Accepted => TypedResults.Accepted(
                $"/api/v1/documents/{result.DocumentId}",
                new UploadResponse(result.DocumentId!.Value, DocumentStatus.Uploaded)
            ),
            UploadOutcome.TooLarge => Problem(
                StatusCodes.Status413PayloadTooLarge,
                "File too large",
                "file_too_large",
                $"The maximum size {DocumentService.MaxSizeBytes / 1024 / 1024} MB."
            ),
            UploadOutcome.NotAPdf => Problem(
                StatusCodes.Status415UnsupportedMediaType,
                "Not a PDF",
                "not_a_pdf",
                "Only PDF files are supported."
            ),
            UploadOutcome.Duplicate => Problem(
                StatusCodes.Status409Conflict,
                "Duplicate document",
                "duplicate_document",
                "This file was already uploaded.",
                new() { ["existingDocumentId"] = result.ExistingDocumentId }
            ),
            _ => throw new InvalidOperationException($"Unknown upload outcome {result.Outcome}."),
        };
    }

    private static async Task<Ok<DocumentPage>> ListAsync(
        IDocumentService documents,
        CancellationToken cancellationToken,
        DocumentStatus? status = null,
        int page = 1,
        int pageSize = 20
    )
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var result = await documents.ListAsync(status, page, pageSize, cancellationToken);
        return TypedResults.Ok(result);
    }

    private static async Task<Results<FileStreamHttpResult, ProblemHttpResult>> OpenFileAsync(
        Guid id,
        IDocumentService documents,
        CancellationToken cancellationToken
    )
    {
        var file = await documents.OpenFileAsync(id, cancellationToken);
        if (file is null)
        {
            return Problem(
                StatusCodes.Status404NotFound,
                "Document not found",
                "document_not_found",
                "No document with this id."
            );
        }

        // With a file name the response is an attachment: opened directly, the browser saves the
        // file instead of showing it on the Api's origin. Range requests let a viewer load a part.
        return TypedResults.File(
            file.Content,
            "application/pdf",
            file.FileName,
            enableRangeProcessing: true
        );
    }

    private static async Task<Results<Accepted, ProblemHttpResult>> RetryAsync(
        Guid id,
        IDocumentService documents,
        CancellationToken cancellationToken
    )
    {
        return await documents.RetryAsync(id, cancellationToken) switch
        {
            RetryOutcome.Accepted => TypedResults.Accepted($"/api/v1/documents/{id}"),
            RetryOutcome.NotFound => Problem(
                StatusCodes.Status404NotFound,
                "Document not found",
                "document_not_found",
                "No document with this id."
            ),
            RetryOutcome.NotFailed => Problem(
                StatusCodes.Status409Conflict,
                "Document has not failed",
                "document_not_failed",
                "Only failed documents can be retried."
            ),
            var outcome => throw new InvalidOperationException($"Unknown retry outcome {outcome}"),
        };
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        IDocumentService documents,
        CancellationToken cancellationToken
    )
    {
        return await documents.DeleteAsync(id, cancellationToken)
            ? TypedResults.NoContent()
            : Problem(
                StatusCodes.Status404NotFound,
                "Document not found",
                "document_not_found",
                "No document with this id."
            );
    }

    private static ProblemHttpResult Problem(
        int status,
        string title,
        string code,
        string detail,
        Dictionary<string, object?>? extra = null
    )
    {
        var extensions = extra ?? [];
        extensions["code"] = code;
        return TypedResults.Problem(
            title: title,
            statusCode: status,
            detail: detail,
            extensions: extensions
        );
    }
}

public sealed record UploadResponse(Guid Id, DocumentStatus Status);
