namespace TenantRag.Application.Ingestion;

/// <summary>Turns a PDF into elements with pages and boxes (the Python parser service).</summary>
public interface IDocumentParser
{
    /// <exception cref="DocumentRejectedException">The PDF can never be parsed: do not retry.</exception>
    Task<ParsedDocument> ParseAsync(
        Stream pdf,
        string fileName,
        CancellationToken cancellationToken
    );
}

/// <summary>
/// The parser refused the file for good (corrupt, encrypted, too many pages).
/// Retrying cannot help, so the document fails at once (03-ingestion-pipeline.md §5).
/// </summary>
public sealed class DocumentRejectedException(string message) : Exception(message);
