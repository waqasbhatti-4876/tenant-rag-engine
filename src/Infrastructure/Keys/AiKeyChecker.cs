using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Anthropic;
using Anthropic.Exceptions;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.Llm;

namespace TenantRag.Infrastructure.Keys;

/// <summary>
/// Claude: reads the details of the answer model, which is free. OpenAI: embeds one word, because a
/// restricted key may embed but not list models; it costs far less than a thousandth of a cent.
/// </summary>
public sealed class AiKeyChecker(
    HttpClient openAiHttp,
    AnthropicClient anthropic,
    IOptions<AnthropicOptions> anthropicOptions,
    IOptions<OpenAiOptions> openAiOptions
) : IAiKeyChecker
{
    /// <summary>An admin is waiting.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public async Task<KeyCheck> CheckAsync(
        AiProvider provider,
        string key,
        CancellationToken cancellationToken
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Timeout);
        try
        {
            return provider == AiProvider.Anthropic
                ? await CheckAnthropicAsync(key, deadline.Token)
                : await CheckOpenAiAsync(key, deadline.Token);
        }
        catch (Exception ex)
            when (ex is AnthropicException or HttpRequestException or OperationCanceledException
                && !cancellationToken.IsCancellationRequested
            )
        {
            return KeyCheck.Unreachable;
        }
    }

    private async Task<KeyCheck> CheckAnthropicAsync(
        string key,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await anthropic
                .WithKey(key)
                .Models.Retrieve(
                    anthropicOptions.Value.AnswerModel,
                    cancellationToken: cancellationToken
                );
            return KeyCheck.Accepted;
        }
        catch (Anthropic4xxException ex) when (IsRefusal(ex.StatusCode))
        {
            return KeyCheck.Rejected;
        }
    }

    private async Task<KeyCheck> CheckOpenAiAsync(string key, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "embeddings")
        {
            Content = JsonContent.Create(
                new { model = openAiOptions.Value.EmbeddingModel, input = "test" }
            ),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        using var response = await openAiHttp.SendAsync(request, cancellationToken);
        if (response.IsSuccessStatusCode)
            return KeyCheck.Accepted;

        // OpenAI also answers 429 when the account has no credit.
        return
            IsRefusal(response.StatusCode)
            || (
                response.StatusCode == HttpStatusCode.TooManyRequests
                && (await response.Content.ReadAsStringAsync(cancellationToken)).Contains(
                    "insufficient_quota",
                    StringComparison.Ordinal
                )
            )
            ? KeyCheck.Rejected
            : KeyCheck.Unreachable;
    }

    /// <summary>Unknown key, no permission, or no access to the model.</summary>
    private static bool IsRefusal(HttpStatusCode status) =>
        status
            is HttpStatusCode.Unauthorized
                or HttpStatusCode.Forbidden
                or HttpStatusCode.NotFound;
}
