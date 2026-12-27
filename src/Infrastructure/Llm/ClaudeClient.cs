using System.Runtime.CompilerServices;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Llm;

/// <summary>
/// Claude, through the official Anthropic SDK (retries 429 and 5xx itself), with the tenant's own API
/// key when it has one.
/// </summary>
public sealed class ClaudeClient(
    AnthropicClient client,
    IAiKeys keys,
    IOptions<AnthropicOptions> options,
    IOptions<PricingOptions> pricing,
    TimeProvider timeProvider,
    ILogger<ClaudeClient> logger
) : ILlmClient
{
    // The model may think a little first, and thinking counts too. A plan itself is ~100 tokens.
    private const int MaxTokens = 1_024;

    // A concise answer is ~300 tokens; the rest is room for thinking (it counts towards the limit).
    private const int MaxAnswerTokens = 2_048;

    public async Task<LlmResult<T>> CompleteJsonAsync<T>(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken
    )
        where T : class, new()
    {
        var model = options.Value.FastModel;
        var request = new MessageCreateParams
        {
            Model = model,
            MaxTokens = MaxTokens,
            System = systemPrompt,
            Messages = [new UserMessageParam { Content = userMessage }],
            OutputConfig = new OutputConfig
            {
                Effort = Effort.Low, // simple task, and a user is waiting
                Format = StructuredOutput.CreateJsonFormat<T>(),
            },
            // No Temperature: Claude 5.5 models reject it (400). The schema keeps the output strict.
        };

        var key = await keys.GetAsync(AiProvider.Anthropic, cancellationToken);
        var started = timeProvider.GetTimestamp();
        Message response;
        try
        {
            response = await client.WithKey(key.Value).Messages.Create(request, cancellationToken);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw AiKeyException.Rejected(AiProvider.Anthropic, key.IsOwn, ex);
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException)
        {
            throw new LlmUnavailableException($"Claude ({model}) did not answer.", ex);
        }

        var usage = ToUsage(model, response.Usage, timeProvider.GetElapsedTime(started), key.IsOwn);
        return new LlmResult<T>(Read<T>(response), usage);
    }

    public async IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
        string systemPrompt,
        string userMessage,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var model = options.Value.AnswerModel;
        var request = new MessageCreateParams
        {
            Model = model,
            MaxTokens = MaxAnswerTokens,
            // Marked for prompt caching. Claude only caches prompts of 512+ tokens, so this one
            // (~250 tokens) is not cached yet; it will be once the prompt grows (07 §6).
            System = new List<TextBlockParam>
            {
                new() { Text = systemPrompt, CacheControl = new CacheControlEphemeral() },
            },
            Messages = [new UserMessageParam { Content = userMessage }],
            OutputConfig = new OutputConfig { Effort = Effort.Low },
        };

        var key = await keys.GetAsync(AiProvider.Anthropic, cancellationToken);
        var started = timeProvider.GetTimestamp();
        TimeSpan? firstText = null;
        var aggregator = new MessageContentAggregator();
        await using var stream = client
            .WithKey(key.Value)
            .Messages.CreateStreaming(request, cancellationToken)
            .CollectAsync(aggregator)
            .GetAsyncEnumerator(cancellationToken);

        while (await NextAsync(stream, model, key))
        {
            if (
                stream.Current.TryPickContentBlockDelta(out var delta)
                && delta.Delta.TryPickText(out var text)
            )
            {
                firstText ??= timeProvider.GetElapsedTime(started);
                yield return new LlmText(text.Text);
            }
        }

        var message = aggregator.Message();
        var complete = message.StopReason == "end_turn";
        if (!complete)
            logger.LogWarning("Claude stopped early: {StopReason}", message.StopReason?.Raw());

        var elapsed = timeProvider.GetElapsedTime(started);
        yield return new LlmFinished(
            ToUsage(model, message.Usage, elapsed, key.IsOwn),
            complete,
            (int)(firstText ?? elapsed).TotalMilliseconds
        );
    }

    /// <summary>"yield return" cannot sit inside try/catch, so errors are translated here.</summary>
    private static async Task<bool> NextAsync(
        IAsyncEnumerator<RawMessageStreamEvent> stream,
        string model,
        AiKey key
    )
    {
        try
        {
            return await stream.MoveNextAsync();
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw AiKeyException.Rejected(AiProvider.Anthropic, key.IsOwn, ex);
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException)
        {
            throw new LlmUnavailableException($"Claude ({model}) did not answer.", ex);
        }
    }

    private T? Read<T>(Message response)
        where T : class, new()
    {
        // "refusal" and "max_tokens" are normal 200 answers, but without (complete) JSON.
        if (response.StopReason != "end_turn")
        {
            logger.LogWarning("Claude stopped early: {StopReason}", response.StopReason?.Raw());
            return null;
        }

        // By type, not position: thinking blocks can come first.
        var text = string.Concat(
            response.Content.Select(block => block.Value).OfType<TextBlock>().Select(b => b.Text)
        );

        try
        {
            return StructuredOutput.Parse<T>(text);
        }
        catch (JsonException)
        {
            logger.LogWarning("Claude returned JSON that does not match {Type}", typeof(T).Name);
            return null;
        }
    }

    private LlmUsage ToUsage(string model, Usage usage, TimeSpan latency, bool ownKey)
    {
        var cacheWrite = usage.CacheCreationInputTokens ?? 0;
        var cacheRead = usage.CacheReadInputTokens ?? 0;
        var price = pricing.Value.Models[model]; // check at startup

        return new LlmUsage(
            model,
            (int)usage.InputTokens,
            (int)usage.OutputTokens,
            (int)cacheRead,
            (int)(cacheWrite),
            price.Cost(usage.InputTokens, usage.OutputTokens, cacheWrite, cacheRead),
            (int)latency.TotalMilliseconds,
            ownKey
        );
    }
}
