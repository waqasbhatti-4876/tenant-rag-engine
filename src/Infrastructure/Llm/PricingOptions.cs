namespace TenantRag.Infrastructure.Llm;

/// <summary>Price table from appsettings.json, copied from the provider's pricing page (07 §6).</summary>
public sealed class PricingOptions
{
    public const string SectionName = "Pricing";

    /// <summary>Model id → prices.</summary>
    public Dictionary<string, ModelPrice> Models { get; set; } = [];
}

///<summary>USD per 1 million tokens.</summary>
public sealed class ModelPrice
{
    public decimal Input { get; set; }
    public decimal Output { get; set; }
    public decimal CacheWrite { get; set; }
    public decimal CacheRead { get; set; }

    public decimal Cost(long input, long output, long cacheWrite, long cacheRead) =>
        (input * Input + output * Output + cacheWrite * CacheWrite + cacheRead * CacheRead)
        / 1_000_000m;
}
