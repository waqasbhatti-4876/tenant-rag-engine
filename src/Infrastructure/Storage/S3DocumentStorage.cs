using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

using Microsoft.Extensions.Options;

using TenantRag.Application.Documents;

namespace TenantRag.Infrastructure.Storage;

public sealed class S3DocumentStorage(IAmazonS3 s3, IOptions<S3Options> options) : IDocumentStorage
{
    private readonly string __bucket = options.Value.Bucket;

    public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
    {
        await s3.PutObjectAsync(
            new PutObjectRequest
            {
                BucketName = __bucket,
                Key = key,
                InputStream = content,
                ContentType = "application/pdf",
                AutoCloseStream = false,
            },
            cancellationToken
        );
    }

    public async Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        // Copy into memory and close the S3 response at once, instead of keeping an
        // HTTP connection open for the minutes the parser needs.
        using var response = await s3.GetObjectAsync(__bucket, key, cancellationToken);
        var buffer = new MemoryStream();
        await response.ResponseStream.CopyToAsync(buffer, cancellationToken);
        buffer.Position = 0;
        return buffer;
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        await s3.DeleteObjectAsync(__bucket, key, cancellationToken);
    }

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        try
        {
            await s3.ListObjectsV2Async(
                new ListObjectsV2Request { BucketName = __bucket, MaxKeys = 1 },
                cancellationToken
            );
            return true;
        }
        catch (AmazonServiceException)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }
}
