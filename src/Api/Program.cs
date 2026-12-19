using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;

using TenantRag.Api.Auth;
using TenantRag.Api.Documents;
using TenantRag.Api.Health;
using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// ---- Services ----
var appConnectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException(
        "Connection string 'App' is missing. Set it with: dotnet user-secrets set \"ConnectionStrings:App\" \"...\" --project src/Api"
    );

builder.Services.AddInfrastructure(appConnectionString);
builder.Services.AddDocumentStorage(builder.Configuration);
builder.Services.AddIngestionQueue(appConnectionString);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("postgres", tags: ["ready"])
    .AddCheck<StorageHealthCheck>("storage", tags: ["ready"]);

// Enums as text in JSON ("Ready", not 4), matching 05-api-contracts.md.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// Auth: JWT bearer tokens, validated on every request.
builder
    .Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

var jwt = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("Configuration section 'Jwt' is missing.");

builder.Services.AddSingleton<TokenIssuer>();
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
    });

// Secure by default: every endpoint needs a signed-in user unless it says AllowAnonymous.
builder
    .Services.AddAuthorizationBuilder()
    .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
    .AddPolicy(Policies.TenantAdmin, policy => policy.RequireRole(Policies.TenantAdminRoles));

var app = builder.Build();

// ---- Pipeline ----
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
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") }
).AllowAnonymous();

var api = app.MapGroup("/api/v1");
api.MapAuthEndpoints();
api.MapDocumentEndpoints();

app.Run();

/// <summary>Makes the app visible to WebApplicationFactory in the Api tests.</summary>
public partial class Program;
