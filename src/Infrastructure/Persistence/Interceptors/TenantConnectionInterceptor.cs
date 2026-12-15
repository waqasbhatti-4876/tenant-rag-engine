using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TenantRag.Application.Tenancy;

namespace TenantRag.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Every time EF opens a connection, tell Postgres which tenant this is (for the RLS policies).
/// No tenant -> empty string -> the policies match nothing (fail closed).
/// </summary>
public sealed class TenantConnectionInterceptor(ITenantContext tenantContext)
    : DbConnectionInterceptor
{
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = CreateSetTenantCommand(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken
    )
    {
        await using var command = CreateSetTenantCommand(connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private DbCommand CreateSetTenantCommand(DbConnection connection)
    {
        var command = connection.CreateCommand();
        command.CommandText = "SELECT set_config('app.tenant_id', @tenant_id, false)";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "tenant_id";
        parameter.Value = tenantContext.TenantId?.ToString() ?? string.Empty;
        command.Parameters.Add(parameter);

        return command;
    }
}
