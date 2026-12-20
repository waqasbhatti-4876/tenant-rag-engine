using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TenantRag.Application.Ingestion;
using TenantRag.Domain.Chunks;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>Calls the Python parser service: POST /parse (services/parser).</summary>
public sealed class ParserClient(HttpClient http) : IDocumentParser
{
    public async Task<ParsedDocument> ParseAsync(
        Stream pdf,
        string fileName,
        CancellationToken cancellationToken
    )
    {
        using var file = new StreamContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };

        using var response = await http.PostAsync("parse", form, cancellationToken);

        // 413/422: this file will never parse, so don't retry. Everything else (5xx, timeout,
        // connection refused) throws below and Hangfire tries again later.
        if (
            response.StatusCode
            is HttpStatusCode.UnprocessableEntity
                or HttpStatusCode.RequestEntityTooLarge
        )
        {
            var problem = await response.Content.ReadFromJsonAsync<ParserProblem>(
                cancellationToken
            );
            throw new DocumentRejectedException(MessageFor(problem?.Code));
        }

        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<ParseResponse>(cancellationToken)
            ?? throw new InvalidOperationException("The parse returned an empty response.");

        return new ParsedDocument(
            result.PageCount,
            result
                .Elements.Select(e => new ParsedElement(
                    TypeOf(e.Type),
                    e.Text,
                    new BoundingBox(e.Page, e.Bbox.X, e.Bbox.Y, e.Bbox.W, e.Bbox.H)
                ))
                .ToList()
        );
    }

    /// <summary>Shown to the user on the document, so plain words (the codes come from services/parser/app/main.py).</summary>
    private static string MessageFor(string? code) =>
        code switch
        {
            "unreadable_pdf" => "Could not read PDF: the file is corrupt, encrypted or not a PDF.",
            "too_many_pages" => "The PDF has too many pages (the limit is 300).",
            "file_too_large" => "The file is too large (the limit is 50 MB).",
            _ => "The parser could not process this PDF.",
        };

    private static ParsedElementType TypeOf(string type) =>
        type switch
        {
            "heading" => ParsedElementType.Heading,
            "paragraph" => ParsedElementType.Paragraph,
            "list_item" => ParsedElementType.ListItem,
            "table" => ParsedElementType.Table,
            _ => throw new InvalidOperationException(
                $"Unknown element type '{type}' from the parser."
            ),
        };

    // The JSON from the parser (camelCase; System.Net.Http.Json reads it case-insensitively).
    private sealed record ParseResponse(int PageCount, List<ParseElement> Elements);

    private sealed record ParseElement(string Type, int Page, ParseBox Bbox, string Text);

    private sealed record ParseBox(double X, double Y, double W, double H);

    private sealed record ParserProblem(string? Code);
}
