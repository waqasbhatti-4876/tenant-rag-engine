using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Persistence;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// ---- Services ----
var appConnectionString = builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException(
        "Connection string 'App' is missing. Set it with: dotnet user-secret set \"ConnectionStrings:App\" \"...\" --project src/Api"
    );

builder.Services.AddInfrastructure(appConnectionString);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres", tags: ["ready"]);

var app = builder.Build();

// ---- Pipeline ----
app.UseExceptionHandler();
app.UseStatusCodePages();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Liveness: the process answers. Readiness: its dependencies answer too
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false});
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready")});

app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
