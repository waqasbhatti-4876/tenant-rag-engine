namespace TenantRag.Application.Ingestion;

/// <summary>Counts tokens the same way the embedding model does.</summary>
public interface ITokenCounter
{
    int Count(string text);
}
