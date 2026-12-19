using System.Net.Http.Headers;
using System.Net.Http.Json;

using Amazon.S3.Model;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using TenantRag.Api.Auth;
using TenantRag.Api.IntegrationTests.Fakes;
using TenantRag.Application.Documents;
using TenantRag.Application.Ingestion;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Api.IntegrationTests;

/// <summary>The real Api, running in memory, connected to a throwaway Postgres.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Correct-Horse-42";

    private readonly PostgresFixture _database = new();

    public async ValueTask InitializeAsync() => await _database.InitializeAsync();

    /// <summary>The fake file store used in
    public InMemoryDocumentStorage Storage { get; } = new();

    /// <summary>The fake job queue: tests check what an upload enqueued.</summary>
    public RecordingIngestionQueue IngestionQueue { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:App", _database.AppUserConnectionString);
        builder.UseSetting("Jwt:SigningKey", "integration-test-signing-key-0123456789abcdef");

        builder.UseSetting("S3:Bucket", "test-bucket");

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDocumentStorage>();
            services.AddSingleton<IDocumentStorage>(Storage);
            services.RemoveAll<IIngestionQueue>();
            services.AddSingleton<IIngestionQueue>(IngestionQueue);
        });
    }

    /// <summary>Creates a tenant with one user (password = <see cref="Password"/>) and returns both.</summary>
    public async Task<(Tenant Tenant, User User)> SeedUserAsync(UserRole role = UserRole.TenantUser)
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create("Tenant " + Guid.CreateVersion7().ToString("N")[..8], $"t-{Guid.CreateVersion7():N}", 10m, now);
        var user = User.Create(tenant.Id, $"user-{Guid.CreateVersion7():N}@test.demo", new PasswordHasher().Hash(Password), "Test User", role, now);

        await using var migrator = _database.CreateMigrationContext();
        migrator.AddRange(tenant, user);
        await migrator.SaveChangesAsync();
        return (tenant, user);
    }

    /// <summary>A document of this user's tenant, put straight into the database (status changes via <paramref name="prepare"/>).</summary>
    public async Task<Document> SeedDocumentAsync(User owner, Action<Document>? prepare = null)
    {
        var document = Document.Create(owner.TenantId, owner.Id, "seeded.pdf", Guid.CreateVersion7().ToString("N"), 100, DateTimeOffset.UtcNow);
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
        var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password));
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}