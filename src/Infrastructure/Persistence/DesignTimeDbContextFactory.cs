using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TenantRag.Application.Tenancy;

namespace TenantRag.Infrastructure.Persistence;

/// <summary>Used only by the `dotnet ef` tools, never at runtime.</summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        // `migrations add` never connects, so a placeholder is fine there.
        // `database update` needs the real migrator connection from this environment variable.
        var connectionString = Environment.GetEnvironmentVariable("TENANTRAG_MIGRATOR_CONNECTION")
            ?? "Host=localhost;Database=tenantrag;Username=migrator";
        
        var options = new DbContextOptionsBuilder<AppDbContext>();
        AppDbContextOptions.Configure(options, connectionString);
        return new AppDbContext(options.Options, new TenantContext());
    }
}