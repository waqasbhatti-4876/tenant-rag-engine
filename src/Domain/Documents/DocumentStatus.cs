namespace TenantRag.Domain.Documents;

public enum DocumentStatus
{
    Uploaded,
    Parsing,
    Chunking,
    Embedding,
    Ready,
    Failed,
}
