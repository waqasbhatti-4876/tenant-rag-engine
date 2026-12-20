using Hangfire;

using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Observability;

var builder = Host.CreateApplicationBuilder(args);

// ---- Services ----
var appConnectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException(
        "Connection string 'App' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:App\" \"...\" --project src/Worker"
    );

builder.AddObservability("tenantrag-worker");
builder.Services.AddInfrastructure(appConnectionString);
builder.Services.AddDocumentStorage(builder.Configuration);
builder.Services.AddIngestionQueue(appConnectionString);
builder.Services.AddIngestionPipeline(builder.Configuration);

// The Hangfire server: polls the hangfire schema and runs the jobs.
// One at a time, because the parser also parses one PDF at a time.
builder.Services.AddHangfireServer(options => options.WorkerCount = 1);
var host = builder.Build();
host.Run();
