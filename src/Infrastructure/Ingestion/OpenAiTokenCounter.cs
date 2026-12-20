using Microsoft.ML.Tokenizers;
using TenantRag.Application.Ingestion;

namespace TenantRag.Infrastructure.Ingestion;

/// <summary>cl100k_base, the encoding used by text-embedding-3-small. Works offline.</summary>
public sealed class OpenAiTokenCounter : ITokenCounter
{
    private static readonly TiktokenTokenizer Tokenizer = TiktokenTokenizer.CreateForEncoding(
        "cl100k_base"
    );

    public int Count(string text) => Tokenizer.CountTokens(text);
}
