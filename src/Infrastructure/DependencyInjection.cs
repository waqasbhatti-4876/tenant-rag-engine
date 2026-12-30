using Amazon.Runtime;
using Amazon.S3;
using Anthropic;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TenantRag.Application.Answers;
using TenantRag.Application.Auth;
using TenantRag.Application.Budgets;
using TenantRag.Application.Chat;
using TenantRag.Application.Documents;
using TenantRag.Application.Evals;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Application.Retrieval;
using TenantRag.Application.Tenancy;
using TenantRag.Application.Usage;
using TenantRag.Infrastructure.Answers;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.Budgets;
using TenantRag.Infrastructure.Chat;
using TenantRag.Infrastructure.Documents;
using TenantRag.Infrastructure.Evals;
using TenantRag.Infrastructure.FinOps;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.Keys;
using TenantRag.Infrastructure.Llm;
using TenantRag.Infrastructure.Persistence;
using TenantRag.Infrastructure.Persistence.Interceptors;
using TenantRag.Infrastructure.Retrieval;
using TenantRag.Infrastructure.Storage;

namespace TenantRag.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Only the database, limited to the tenant of the request or job. Enough for the MCP server.</summary>
    /// <param name="connectionString">Connection as app_user or mcp_app (never migrator or postgres).</param>
    public static IServiceCollection AddDatabase(
        this IServiceCollection services,
        string connectionString
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.AddSingleton(TimeProvider.System);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantConnectionInterceptor>();

        services.AddDbContext<AppDbContext>(
            (sp, options) =>
            {
                AppDbContextOptions.Configure(options, connectionString);
                options.AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>());
            }
        );

        return services;
    }

    /// <param name="appConnectionString">Connection as app_user (never migrator or postgres).</param>
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        string appConnectionString
    )
    {
        services.AddDatabase(appConnectionString);

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDocumentService, DocumentService>();
        services.AddScoped<IDocumentStatusNotifier, PostgresDocumentStatusNotifier>();
        services.AddScoped<IHybridSearch, HybridSearch>();
        services.AddScoped<ISourceLoader, SourceLoader>();
        services.AddScoped<IChatStore, ChatStore>();
        services.AddScoped<IChatSessions, ChatSessions>();
        services.AddScoped<ITenantBudget, TenantBudget>();
        services.AddScoped<IUsageReports, UsageReports>();
        services.AddScoped<IGoldenQuestions, GoldenQuestions>();
        services.AddScoped<IEvalRuns, EvalRuns>();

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

    /// <summary>
    /// Hangfire's job store, in the "hangfire" schema of the app database (02-data-model.md).
    /// Needed by the Api (to enqueue) and the Worker (to run the jobs).
    /// </summary>
    public static IServiceCollection AddIngestionQueue(
        this IServiceCollection services,
        string appConnectionString
    )
    {
        services.AddHangfire(config =>
            config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings()
                .UsePostgreSqlStorage(
                    options => options.UseNpgsqlConnection(appConnectionString),
                    new PostgreSqlStorageOptions { SchemaName = "hangfire" }
                )
        );

        services.AddScoped<IIngestionQueue, HangfireIngestionQueue>();
        return services;
    }

    /// <summary>
    /// Api only: listens for status changes from any process and passes them to the
    /// <see cref="IDocumentStatusBroadcaster"/> the Api registers (SignalR).
    /// </summary>
    public static IServiceCollection AddDocumentStatusListener(
        this IServiceCollection services,
        string appConnectionString
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appConnectionString);

        services.AddSingleton(sp =>
            ActivatorUtilities.CreateInstance<PostgresDocumentStatusListener>(
                sp,
                appConnectionString
            )
        );
        services.AddHostedService(sp => sp.GetRequiredService<PostgresDocumentStatusListener>());

        return services;
    }

    /// <summary>What the ingestion job needs: the parser client, the chunker and the job itself. Worker only.</summary>
    public static IServiceCollection AddIngestionPipeline(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<ParserOptions>()
            .Bind(configuration.GetSection(ParserOptions.SectionName))
            .Validate(o => o.BaseUrl is { IsAbsoluteUri: true }, "Parser:BaseUrl is required.")
            .ValidateOnStart();

        services.AddHttpClient<IDocumentParser, ParserClient>(
            (sp, http) =>
            {
                var options = sp.GetRequiredService<IOptions<ParserOptions>>().Value;
                http.BaseAddress = options.BaseUrl;
                http.Timeout = TimeSpan.FromSeconds(options.TimeOutSeconds);
            }
        );

        services
            .AddOpenAiEmbeddings(configuration)
            // Retries 429 (rate limit) and 5xx with growing delays, and honours Retry-After (03 §4.3).
            .AddStandardResilienceHandler(options =>
            {
                // ...the existing 5 retries / 60 s / 120 s / 5 min settings stay as they are...
                options.Retry.MaxRetryAttempts = 5;
                options.Retry.Delay = TimeSpan.FromSeconds(2);
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(120);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(5);
            });

        services.AddSingleton<ITokenCounter, OpenAiTokenCounter>();
        services.AddSingleton<DocumentChunker>();
        services.AddScoped<IngestDocumentJob>();
        services.AddScoped<DeleteDocumentFileJob>();
        return services;
    }

    /// <summary>
    /// Api only: embeds the user's question. A user is waiting, so one quick retry instead of the Worker's five.
    /// </summary>
    public static IServiceCollection AddQueryEmbeddings(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOpenAiEmbeddings(configuration)
            .AddStandardResilienceHandler(options =>
            {
                options.Retry.MaxRetryAttempts = 1;
                options.Retry.Delay = TimeSpan.FromMilliseconds(200);
                options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
                options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
                options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(8);
            });
        return services;
    }

    /// <summary>
    /// The tenant's API keys (Api and Worker both need them), OpenAI's settings, and the HttpClient for
    /// the embedding API. The caller adds the retries.
    /// </summary>
    private static IHttpClientBuilder AddOpenAiEmbeddings(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services
            .AddOptions<TenantKeysOptions>()
            .Bind(configuration.GetSection(TenantKeysOptions.SectionName))
            .Validate(o => o.IsValid(), "TenantKeys:MasterKey must be 32 bytes in Base64.")
            .ValidateOnStart();

        services.AddSingleton<KeyCipher>();
        services.AddScoped<IAiKeys, AiKeys>();

        services.Configure<OpenAiOptions>(configuration.GetSection(OpenAiOptions.SectionName));

        return services.AddHttpClient<IEmbeddingService, OpenAiEmbeddingService>(
            (sp, http) =>
                http.BaseAddress = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value.BaseUrl
        );
    }

    /// <summary>
    /// Api only: the reranker for the question path (ADR-003). Reranker:Mode chooses the
    /// implementation; the cross-encoder falls back to hybrid search's order if the parser is down.
    /// </summary>
    public static IServiceCollection AddReranker(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var options = configuration.GetSection(RerankerOptions.SectionName).Get<RerankerOptions>()
            ?? new RerankerOptions();

        if (options.Mode == RerankerMode.None)
        {
            services.AddSingleton<IReranker, NoOpReranker>();
            return services;
        }

        var parseUrl = configuration
            .GetSection(ParserOptions.SectionName)
            .Get<ParserOptions>()
            ?.BaseUrl
            ?? throw new InvalidOperationException(
                "Parser:BaseUrl is required for the reranker (or set Reranker:Mode to None)."
            );

        // No retries: a user is waiting, and the fallback is better than waiting longer.
        services.AddHttpClient<LocalCrossEncoderReranker>(http =>
        {
            http.BaseAddress = parseUrl;
            http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        services.AddScoped<IReranker>(sp => new FallbackReranker(
            sp.GetRequiredService<LocalCrossEncoderReranker>(),
            sp.GetRequiredService<ILogger<FallbackReranker>>()
        ));

        return services;
    }

    /// <summary>
    /// Api only: Claude (Haiku plans, Sonnet answers) and the question planner. Fails at startup when a
    /// configured model has no price (its cost would be unknown, 07 §6). A missing key is no reason to
    /// fail: a tenant may bring its own.
    /// </summary>
    public static IServiceCollection AddQuestionPlanning(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services.Configure<PricingOptions>(configuration.GetSection(PricingOptions.SectionName));
        services
            .AddOptions<AnthropicOptions>()
            .Bind(configuration.GetSection(AnthropicOptions.SectionName))
            .Validate<IOptions<PricingOptions>>(
                (o, prices) => prices.Value.Models.ContainsKey(o.FastModel),
                "Anthropic:FastModel needs a price in Pricing:Models."
            )
            .Validate<IOptions<PricingOptions>>(
                (o, prices) => prices.Value.Models.ContainsKey(o.AnswerModel),
                "Anthropic:AnswerModel needs a price in Pricing:Models."
            )
            .ValidateOnStart();

        services.AddSingleton(sp => new AnthropicClient
        {
            ApiKey = sp.GetRequiredService<IOptions<AnthropicOptions>>().Value.ApiKey,
            MaxRetries = 1, // a user is waiting; planner's own deadline is 5 s
        });
        services.AddScoped<ILlmClient, ClaudeClient>(); // scoped: the key depends on the tenant
        services.AddScoped<QuestionPlanner>();

        // Saving and testing the tenant's own keys (BYOK).
        services.AddHttpClient<IAiKeyChecker, AiKeyChecker>(
            (sp, http) =>
                http.BaseAddress = sp.GetRequiredService<IOptions<OpenAiOptions>>().Value.BaseUrl
        );
        services.AddScoped<ITenantApiKeys, TenantApiKeys>();

        // The demo kill switch (07 §7); off unless Demo:DailySpendCapUsd is set.
        services
            .AddOptions<SpendCapOptions>()
            .Bind(configuration.GetSection(SpendCapOptions.SectionName))
            .Validate(
                o => o.DailySpendCapUsd is null or >= 0,
                "Demo:DailySpendCapUsd cannot be negative."
            )
            .ValidateOnStart();
        services.AddScoped<ISpendCap, DailySpendCap>();
        services.AddScoped<AskQuestionHandler>();
        return services;
    }

    /// <summary>
    /// Api only: eval runs (07 §5) ask the golden questions through the question pipeline, so they run
    /// where it is, on a Hangfire server of the Api's own that takes only the evals queue (one run at a
    /// time). Evals:RunJobs false queues runs without running them (the Api tests).
    /// </summary>
    public static IServiceCollection AddEvalRuns(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services.AddScoped<IEvalQueue, HangfireEvalQueue>();
        services.AddScoped<IEvalRerankers, EvalRerankers>();
        services.AddScoped<AnswerJudge>();
        services.AddScoped<EvalRunner>();
        services.AddScoped<EvalRunJob>();

        if (configuration.GetValue("Evals:RunJobs", defaultValue: true))
        {
            services.AddHangfireServer(options =>
            {
                options.Queues = [EvalRunJob.Queue];
                options.WorkerCount = 1;
            });
        }

        return services;
    }
}
