using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using TenantRag.Api.Admin;
using TenantRag.Api.Auth;
using TenantRag.Api.Chat;
using TenantRag.Api.Documents;
using TenantRag.Api.Evals;
using TenantRag.Api.Health;
using TenantRag.Api.RateLimiting;
using TenantRag.Api.Realtime;
using TenantRag.Api.Security;
using TenantRag.Application.Documents;
using TenantRag.Application.Keys;
using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Observability;
using TenantRag.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ---- Services ----
var appConnectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException(
        "Connection string 'App' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:App\" \"...\" --project src/Api"
    );

builder.AddObservability(
    "tenantrag-api",
    tracing =>
        tracing.AddAspNetCoreInstrumentation(options =>
            // Health probes every few seconds would bury the real requests.
            options.Filter = context => !context.Request.Path.StartsWithSegments("/health")
        ),
    metrics => metrics.AddAspNetCoreInstrumentation()
);
builder.Services.AddInfrastructure(appConnectionString);
builder.Services.AddDocumentStorage(builder.Configuration);
builder.Services.AddIngestionQueue(appConnectionString);
builder.Services.AddQueryEmbeddings(builder.Configuration);
builder.Services.AddReranker(builder.Configuration);
builder.Services.AddQuestionPlanning(builder.Configuration);
builder.Services.AddEvalRuns(builder.Configuration);

// Live document status: Postgres NOTIFY (from Api or Worker) → listener → SignalR → browsers of that tenant.
builder
    .Services.AddSignalR()
    .AddJsonProtocol(options =>
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter())
    );
builder.Services.AddSingleton<IDocumentStatusBroadcaster, SignalRDocumentStatusBroadcaster>();
builder.Services.AddDocumentStatusListener(appConnectionString);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder
    .Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("postgres", tags: ["ready"])
    .AddCheck<StorageHealthCheck>("storage", tags: ["ready"]);

// Enums as text in JSON ("Ready", not 4), matching 05-api-contracts.md. Numbers only as numbers:
// the web default also reads "5" as 5, and OpenAPI would then type every number as number | string.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});

// Auth: JWT bearer tokens, validated on every request.
builder
    .Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Configuration section 'Jwt' is missing.");

builder.Services.AddSingleton<TokenIssuer>();

// Logins and questions per minute (07 §7, 08 T6).
builder
    .Services.AddOptions<RateLimitOptions>()
    .Bind(builder.Configuration.GetSection(RateLimitOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();
builder.Services.AddSingleton<RateLimits>();

// Behind Caddy (09 §3) every request comes from Caddy's address, so the login limits would count all users
// as one. The client's address is taken from X-Forwarded-For, but only when Caddy's network sent it:
// anyone else could write any address in that header and get around the limits.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    var networks = builder.Configuration.GetSection("ReverseProxy:KnownNetworks").Get<string[]>()
        ?? [];
    foreach (var network in networks)
    {
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    }
});

// The demo buttons on the login page (05 §3). Off unless Demo:Enabled is true.
builder
    .Services.AddOptions<DemoOptions>()
    .Bind(builder.Configuration.GetSection(DemoOptions.SectionName));
builder
    .Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false; // keep our claim names ("sub", "role", "tenant_id") as they are
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Issuer,
            ValidAudience = jwt.Audience,
            IssuerSigningKey = TokenIssuer.CreateSigningKey(jwt),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = TenantClaimTypes.Name,
            RoleClaimType = TenantClaimTypes.Role,
            ClockSkew = TimeSpan.FromSeconds(30),
        };

        // Browsers cannot set headers on a WebSocket, so the hub takes the token from the query string
        // (05 §6). Only for the hub; the "Microsoft.AspNetCore": "Warning" log level keeps URLs out of the logs.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"].ToString();
                if (token.Length > 0 && context.Request.Path.StartsWithSegments(ChatHub.Path))
                {
                    context.Token = token;
                }

                return Task.CompletedTask;
            },
        };
    });

// Secure by default: every endpoint needs a signed-in user unless it says AllowAnonymous.
builder
    .Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.TenantAdmin, policy => policy.RequireRole(Policies.TenantAdminRoles))
    .AddPolicy(Policies.Reviewer, policy => policy.RequireRole(Policies.ReviewerRoles));

var app = builder.Build();

// The app runs without shared API keys (tenants may bring their own), but the reason nothing answers
// must be easy to find.
using (var scope = app.Services.CreateScope())
{
    foreach (var provider in scope.ServiceProvider.GetRequiredService<IAiKeys>().MissingSharedKeys)
    {
        app.Logger.LogWarning(
            "No shared {Provider} API key: only tenants with their own can use it, and the demo buttons are hidden. Set it in user-secrets, or in .env for Docker",
            provider
        );
    }
}

// ---- Pipeline ----
app.UseSecurityHeaders(); // first, so every response has them, errors too
app.UseForwardedHeaders(); // the client's address, before the rate limits read it
app.UseExceptionHandler();
app.UseStatusCodePages();

app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.UseAuthorization();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

// Liveness: the process answers. Readiness: its dependencies answer too
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false })
    .AllowAnonymous();
app.MapHealthChecks(
        "/health/ready",
        new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }
    )
    .AllowAnonymous();

var api = app.MapGroup("/api/v1");
api.MapAuthEndpoints();
api.MapDocumentEndpoints();
api.MapChatEndpoints();
api.MapAdminEndpoints();
api.MapEvalEndpoints();
api.MapApiKeyEndpoints();
app.MapHub<ChatHub>(ChatHub.Path);

app.Run();

/// <summary>Makes the app visible to WebApplicationFactory in the Api tests.</summary>
public partial class Program;
