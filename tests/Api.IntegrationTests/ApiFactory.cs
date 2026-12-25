using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Trace;
using TenantRag.Api.Auth;
using TenantRag.Api.IntegrationTests.Fakes;
using TenantRag.Api.Realtime;
using TenantRag.Application.Documents;
using TenantRag.Application.Evals;
using TenantRag.Application.Ingestion;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.Documents;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Api.IntegrationTests;

/// <summary>The real Api, running in memory, connected to a throwaway Postgres.</summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Correct-Horse-42";

    private readonly PostgresFixture _database = new();

    public virtual async ValueTask InitializeAsync() => await _database.InitializeAsync();

    /// <summary>The fake file store used in
    public InMemoryDocumentStorage Storage { get; } = new();

    /// <summary>The fake job queue: tests check what an upload enqueued.</summary>
    public RecordingIngestionQueue IngestionQueue { get; } = new();

    /// <summary>The fake eval queue: tests check which runs were handed to the eval job.</summary>
    public RecordingEvalQueue EvalQueue { get; } = new();

    /// <summary>Every finished span, as the Aspire dashboard would receive it.</summary>
    public List<Activity> Spans { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:App", _database.AppUserConnectionString);
        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-0123456789abcdef");

        builder.UseSetting("S3:Bucket", "test-bucket");
        builder.UseSetting("Parser:BaseUrl", "http://parser.test"); // never called: no test reaches the reranker over HTTP
        builder.UseSetting("Anthropic:ApiKey", "test-key"); // never called: no test asks Claude
        builder.UseSetting("OpenAI:ApiKey", "test-key"); // never called: no test embeds a question
        builder.UseSetting("Evals:RunJobs", "false"); // no Hangfire server: runs are queued, never run

        // appsettings.Development.json turns the demo on; tests that need it use DemoApiFactory.
        builder.UseSetting("Demo:Enabled", "false");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDocumentStorage>();
            services.AddSingleton<IDocumentStorage>(Storage);
            services.RemoveAll<IIngestionQueue>();
            services.AddSingleton<IIngestionQueue>(IngestionQueue);
            services.RemoveAll<IEvalQueue>();
            services.AddSingleton<IEvalQueue>(EvalQueue);
            services.ConfigureOpenTelemetryTracerProvider(tracing =>
                tracing.AddInMemoryExporter(Spans)
            );
            ConfigureFakes(services);
        });
    }

    /// <summary>A factory for one group of tests replaces more services here.</summary>
    protected virtual void ConfigureFakes(IServiceCollection services) { }

    /// <summary>Puts rows straight into the database, past RLS (as the migrator).</summary>
    public async Task SeedAsync(params object[] entities)
    {
        await using var migrator = _database.CreateMigrationContext();
        migrator.AddRange(entities);
        await migrator.SaveChangesAsync();
    }

    /// <summary>
    /// Reads straight from the database as the migrator: RLS does not apply, but EF's tenant filter
    /// does, so start each query with IgnoreQueryFilters().
    /// </summary>
    public async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var migrator = _database.CreateMigrationContext();
        return await query(migrator);
    }

    /// <summary>Creates a tenant with one user (password = <see cref="Password"/>) and returns both.</summary>
    public async Task<(Tenant Tenant, User User)> SeedUserAsync(UserRole role = UserRole.TenantUser)
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create(
            "Tenant " + Guid.CreateVersion7().ToString("N")[..8],
            $"t-{Guid.CreateVersion7():N}",
            10m,
            now
        );
        var user = User.Create(
            tenant.Id,
            $"user-{Guid.CreateVersion7():N}@test.demo",
            new PasswordHasher().Hash(Password),
            "Test User",
            role,
            now
        );

        await using var migrator = _database.CreateMigrationContext();
        migrator.AddRange(tenant, user);
        await migrator.SaveChangesAsync();
        return (tenant, user);
    }

    /// <summary>A document of this user's tenant, put straight into the database (status changes via <paramref name="prepare"/>).</summary>
    public async Task<Document> SeedDocumentAsync(User owner, Action<Document>? prepare = null)
    {
        var document = Document.Create(
            owner.TenantId,
            owner.Id,
            "seeded.pdf",
            Guid.CreateVersion7().ToString("N"),
            100,
            DateTimeOffset.UtcNow
        );
        prepare?.Invoke(document);

        await using var migrator = _database.CreateMigrationContext();
        migrator.Add(document);
        await migrator.SaveChangesAsync();
        return document;
    }

    /// <summary>An HttpClient already signed in as this user.</summary>
    public async Task<HttpClient> CreateClientForAsync(string email)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await LoginAsync(email)
        );
        return client;
    }

    /// <summary>Signs in through the real login endpoint and returns the access token.</summary>
    public async Task<string> LoginAsync(string email)
    {
        using var client = CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, Password)
        );
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        return login!.AccessToken;
    }

    /// <summary>
    /// A SignalR connection to the in-memory hub. Long polling, because the test server has no real
    /// sockets; the hub code is the same for every transport. Not started yet.
    /// </summary>
    public HubConnection CreateHubConnection(string? accessToken) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(Server.BaseAddress, ChatHub.Path.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult(accessToken);
            })
            .AddJsonProtocol(options =>
                options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter())
            )
            .Build();

    /// <summary>Waits until the Api listens for status changes; earlier NOTIFYs would be missed.</summary>
    public Task WaitForStatusListenerAsync() =>
        Services
            .GetRequiredService<PostgresDocumentStatusListener>()
            .Listening.WaitAsync(TimeSpan.FromSeconds(15));

    /// <summary>Announces a change the way the Worker does (Postgres NOTIFY).</summary>
    public async Task AnnounceAsync(DocumentStatusChanged change)
    {
        await using var scope = Services.CreateAsyncScope();
        await scope
            .ServiceProvider.GetRequiredService<IDocumentStatusNotifier>()
            .NotifyAsync(change, CancellationToken.None);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}
