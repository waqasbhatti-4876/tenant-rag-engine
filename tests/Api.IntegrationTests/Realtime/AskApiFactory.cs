using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TenantRag.Api.IntegrationTests;
using TenantRag.Api.IntegrationTests.Fakes;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Llm;
using TenantRag.Application.Retrieval;

namespace TenantRag.Api.IntegrationTests.Realtime;

/// <summary>The Api with the real search and database, but no paid or slow calls: Claude, OpenAI and the reranker are fakes.</summary>
public sealed class AskApiFactory : ApiFactory
{
    public ScriptedLlm Llm { get; } = new();

    protected override void ConfigureFakes(IServiceCollection services)
    {
        services.RemoveAll<ILlmClient>();
        services.AddSingleton<ILlmClient>(Llm);
        services.RemoveAll<IEmbeddingService>();
        services.AddSingleton<IEmbeddingService, FixedEmbeddings>();
        services.RemoveAll<IReranker>();
        services.AddSingleton<IReranker, NoOpReranker>();
    }
}
