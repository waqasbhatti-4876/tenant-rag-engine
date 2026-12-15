using Microsoft.Extensions.DependencyInjection;

using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure.Persistence;
using TenantRag.Infrastructure.Persistence.Interceptors;

namespace TenantRag.Infrastructure;

public static class DependencyInjection
{
    /// <param name="appConnectionString">Connection as app_user (never migrator or postgres).</param>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string appConnectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appConnectionString);

        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantConnectionInterceptor>();

        services.AddDbContext<AppDbContext>((sp, options) =>
        {
           AppDbContextOptions.Configure(options, appConnectionString);
           options.AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>());
        });

        return services;
    }
}