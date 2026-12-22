using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Helpers;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TenantRag.Application.Llm;

namespace TenantRag.Infrastructure.Llm;

/// <summary>Claude, through the official Anthropic SDK (retries 429 and 5xx itself).</summary>
public sealed class ClaudeClient(
    AnthropicClient client,
    IOptions<AnthropicOptions> options,
    IOptions<PricingOptions> pricing,
    TimeProvider timeProvider,
    ILogger<ClaudeClient> logger
) : ILlmClient
{
    // The model may think a little first, and thinking counts too. A plan itself is ~100 tokens.
    private const int MaxTokens = 1_024;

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

        var started = timeProvider.GetTimestamp();
        Message response;
        try
        {
            response = await client.Messages.Create(request, cancellationToken);
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException)
        {
            throw new LlmUnavailableException($"Claude ({model}) did not answer.", ex);
        }

        var usage = ToUsage(model, response.Usage, timeProvider.GetElapsedTime(started));
        return new LlmResult<T>(Read<T>(response), usage);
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

    private LlmUsage ToUsage(string model, Usage usage, TimeSpan latency)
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
            (int)latency.TotalMilliseconds
        );
    }
}
