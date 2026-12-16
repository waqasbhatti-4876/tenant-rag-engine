using Amazon.Runtime;
using Amazon.S3;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TenantRag.Application.Auth;
using TenantRag.Application.Documents;
using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.Documents;
using TenantRag.Infrastructure.Persistence;
using TenantRag.Infrastructure.Persistence.Interceptors;
using TenantRag.Infrastructure.Storage;

namespace TenantRag.Infrastructure;

public static class DependencyInjection
{
    /// <param name="appConnectionString">Connection as app_user (never migrator or postgres).</param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        string appConnectionString
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appConnectionString);

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantConnectionInterceptor>();

        services.AddDbContext<AppDbContext>(
            (sp, options) =>
            {
                AppDbContextOptions.Configure(options, appConnectionString);
                options.AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>());
            }
        );

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDocumentService, DocumentService>();

        return services;
    }

    /// <summary>S3-compatible document storage (RustFS locally, AWS S3 in production).</summary>
    public static IServiceCollection AddDocumentStorage(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<S3Options>()
            .Bind(configuration.GetSection(S3Options.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Bucket), "S3:Bucket is required.")
            .Validate(
                o =>
                    string.IsNullOrWhiteSpace(o.AccessKey)
                    == string.IsNullOrWhiteSpace(o.SecretKey),
                "Set both S3:Access Key and S3:SecretKey, or neither (to use the AWS instance role)."
            )
            .ValidateOnStart();

        services.AddSingleton<IAmazonS3>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<S3Options>>().Value;
            var config = new AmazonS3Config
            {
                // Path-style URLs (http://s3:9000/bucket/key). The default "virtual-host" style would call
                // http://bucket.s3:9000, a host name that does not exist inside the Docker network.
                ForcePathStyle = true,
            };

            if (string.IsNullOrWhiteSpace(options.ServiceUrl))
            {
                config.RegionEndpoint = Amazon.RegionEndpoint.GetBySystemName(options.Region);
            }
            else
            {
                config.ServiceURL = options.ServiceUrl;
                config.AuthenticationRegion = options.Region;
            }

            // Local: access key from user-secrets. AWS: no keys at all, the EC2 instance role is used.
            return string.IsNullOrWhiteSpace(options.AccessKey)
                ? new AmazonS3Client(config)
                : new AmazonS3Client(
                    new BasicAWSCredentials(options.AccessKey, options.SecretKey),
                    config
                );
        });

        services.AddSingleton<IDocumentStorage, S3DocumentStorage>();
        return services;
    }
}
