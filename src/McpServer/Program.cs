using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using TenantRag.Application.Agents;
using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Agents;
using TenantRag.Infrastructure.Observability;
using TenantRag.Infrastructure.Persistence;
using TenantRag.McpServer;
using TenantRag.McpServer.Tools;

var builder = WebApplication.CreateBuilder(args);

// ---- Services ----
// Not "App", the name in the Api and the Worker: this server has its own database role, mcp_app.
var connectionString = builder.Configuration.GetConnectionString("McpApp")
    ?? throw new InvalidOperationException(
        "Connection string 'McpApp' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:McpApp\" \"...\" --project src/McpServer"
    );

builder.AddObservability(
    "tenantrag-mcp",
    tracing =>
        tracing.AddAspNetCoreInstrumentation(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments("/health")
        ),
    metrics => metrics.AddAspNetCoreInstrumentation()
);
builder.Services.AddDatabase(connectionString);
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres", tags: ["ready"]);
builder
    .Services.AddOptions<ToolLimits>()
    .Bind(builder.Configuration.GetSection(ToolLimits.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// ---- Who calls: the run token (05 §5) ----
builder
    .Services.AddOptions<RunTokenOptions>()
    .Bind(builder.Configuration.GetSection(RunTokenOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder
    .Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<RunTokenOptions>>(
        (options, runTokens) =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = RunTokens.ValidationParameters(runTokens.Value);
            options.Events = new JwtBearerEvents
            {
                OnTokenValidated = context =>
                {
                    if (RunIdentity.From(context.Principal!) is { } identity)
                    {
                        // From here on, the database only shows this tenant.
                        context
                            .HttpContext.RequestServices.GetRequiredService<TenantContext>()
                            .SetTenant(identity.TenantId);
                    }
                    else
                    {
                        context.Fail("The token does not say who it is for.");
                    }

                    return Task.CompletedTask;
                },
            };
        }
    );
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

// One policy per tool, with the name of the tool: the token has to list it.
var authorization = builder.Services.AddAuthorizationBuilder();
foreach (var tool in ToolNames.All)
{
    authorization.AddPolicy(tool, policy => policy.RequireClaim(RunClaimTypes.Tools, tool));
}

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(services =>
    RunIdentity.From(services.GetRequiredService<IHttpContextAccessor>().HttpContext!.User)
    ?? throw new InvalidOperationException("There is no run token.")
);
builder.Services.AddScoped<ToolCallCounter>();

// ---- The tools ----
var json = new JsonSerializerOptions(McpJsonUtilities.DefaultOptions);
json.Converters.Insert(0, new JsonStringEnumConverter()); // "Office", not 0

builder
    .Services.AddMcpServer()
    // Every request brings its own token, so nothing is kept between requests.
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
    // Not in the list, and refused when called, unless the policy of the tool allows it.
    .AddAuthorizationFilters()
    .WithMessageFilters(filters => filters.AddIncomingFilter(ToolFilters.AuditDenied))
    .WithRequestFilters(filters => filters.AddCallToolFilter(ToolFilters.CheckAndCount))
    .WithTools<DealTools>(json)
    .WithTools<DecisionTools>(json);

var app = builder.Build();

// ---- Pipeline ----
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }
);
app.MapMcp("/mcp").RequireAuthorization();

app.Run();

/// <summary>Makes the app visible to WebApplicationFactory in the tests.</summary>
public partial class Program;
