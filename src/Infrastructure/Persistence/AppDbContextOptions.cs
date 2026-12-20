using Microsoft.EntityFrameworkCore;

namespace TenantRag.Infrastructure.Persistence;

public static class AppDbContextOptions
{
    /// <summary>The one place that decides how EF talks to Postgres (used by the app and by the EF tools).</summary>
    public static DbContextOptionsBuilder Configure(
        DbContextOptionsBuilder options,
        string connectionString
    ) =>
        options
            .UseNpgsql(connectionString, npgsql => npgsql.UseVector())
            .UseSnakeCaseNamingConvention();
}
