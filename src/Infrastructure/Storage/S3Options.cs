namespace TenantRag.Infrastructure.Storage;

public sealed class S3Options
{
    public const string SectionName = "S3";

    /// <summary>RustFS locally (http://localhost:9000). Leave empty in AWS to use the real S3 endpoint.</summary>
    public string? ServiceUrl { get; init; }

    public string Bucket { get; init; } = "";
    public string Region { get; init; } = "use-east-1";

    /// <summary>Local only (user-secrets). In AWS the EC2 instance role provides credentials, so leave both empty.</summary>
    public string? AccessKey { get; init; }

    public string? SecretKey { get; init; }
}
