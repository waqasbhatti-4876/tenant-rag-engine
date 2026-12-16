using Amazon.S3;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Documents;

namespace TenantRag.Infrastructure.IntegrationTests.Storage;

/// <summary>The real S3 storage code against a real RustFS container (same image as compose.yaml).</summary>
public sealed class S3DocumentStorageTests : IAsyncLifetime
{
    private const string AccessKey = "test-access-key";
    private const string SecretKey = "test-secret-key-123";
    private const string Bucket = "test-documents";

    private readonly IContainer _rustfs = new ContainerBuilder("rustfs/rustfs:1.0.7")
        .WithEnvironment("RUSTFS_ACCESS_KEY", AccessKey)
        .WithEnvironment("RUSTFS_SECRET_KEY", SecretKey)
        .WithEnvironment("RUSTFS_ADDRESS", ":9000")
        .WithPortBinding(9000, assignRandomHostPort: true)
        .WithWaitStrategy(
            Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(request =>
                    request.ForPort(9000).ForPath("/health/ready")
                )
        )
        .Build();

    private ServiceProvider _services = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _rustfs.StartAsync(Ct);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["S3:ServiceUrl"] =
                        $"http://{_rustfs.Hostname}:{_rustfs.GetMappedPublicPort(9000)}",
                    ["S3:Bucket"] = Bucket,
                    ["S3:AccessKey"] = AccessKey,
                    ["S3:SecretKey"] = SecretKey,
                }
            )
            .Build();

        _services = new ServiceCollection()
            .AddDocumentStorage(configuration)
            .BuildServiceProvider();

        await _services.GetRequiredService<IAmazonS3>().PutBucketAsync(Bucket, Ct);
    }

    [Fact]
    public async Task Saves_and_deletes_a_file()
    {
        var storage = _services.GetRequiredService<IDocumentStorage>();
        var s3 = _services.GetRequiredService<IAmazonS3>();
        var key = $"tenants/{Guid.CreateVersion7()}/documents/{Guid.CreateVersion7()}.pdf";
        byte[] content = [.. "%PDF-1.7 test"u8];

        await storage.SaveAsync(key, new MemoryStream(content), Ct);

        using (var stored = await s3.GetObjectAsync(Bucket, key, Ct))
        using (var buffer = new MemoryStream())
        {
            await stored.ResponseStream.CopyToAsync(buffer, Ct);
            Assert.Equal(content, buffer.ToArray());
            Assert.Equal("application/pdf", stored.Headers.ContentType);
        }

        await storage.DeleteAsync(key, Ct);

        var listing = await s3.ListObjectsV2Async(new() { BucketName = Bucket, Prefix = key }, Ct);
        Assert.Empty(listing.S3Objects ?? []);
    }

    [Fact]
    public async Task Reports_available_when_the_bucket_exists()
    {
        var storage = _services.GetRequiredService<IDocumentStorage>();

        Assert.True(await storage.IsAvailableAsync(Ct));
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
            await _services.DisposeAsync();
        await _rustfs.DisposeAsync();
    }
}
