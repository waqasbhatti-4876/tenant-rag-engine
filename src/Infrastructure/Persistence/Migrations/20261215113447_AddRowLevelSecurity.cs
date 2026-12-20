using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRowLevelSecurity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. One helper that reads the current tenant from the session.
            //    Not set, or set to '' -> NULL -> every policy below matches nothing (fail closed).
            migrationBuilder.Sql(
                """
                CREATE FUNCTION app_current_tenant_id() RETURNS uuid
                LANGUAGE sql STABLE
                AS $$ SELECT NULLIF(current_setting('app.tenant_id', true), '')::uuid $$;
                """
            );

            // 2. Turn on RLS and add one policy per table.
            //    USING = which rows you can see/update/delete; WITH CHECK = which rows you can write.
            migrationBuilder.Sql(
                """
                ALTER TABLE tenants ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON tenants
                    USING (id = app_current_tenant_id())
                    WITH CHECK (id = app_current_tenant_id());
                """
            );

            foreach (var table in TenantOwnedTables)
            {
                migrationBuilder.Sql(
                    $"""
                    ALTER TABLE {table} ENABLE ROW LEVEL SECURITY;
                    CREATE POLICY tenant_isolation ON {table}
                        USING (tenant_id = app_current_tenant_id())
                        WITH CHECK (tenant_id = app_current_tenant_id());
                    """
                );
            }

            // 3. Login: the tenant is unknown until we find the user, so this function
            //    runs with its owner's rights (migrator, the table owner) and returns one row.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION auth_find_user(p_email text)
                RETURNS TABLE (
                    id uuid,
                    tenant_id uuid,
                    password_hash text,
                    role text,
                    failed_login_count integer,
                    lockout_until timestamptz)
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = public, pg_temp
                AS $$
                    SELECT u.id, u.tenant_id, u.password_hash, u.role, u.failed_login_count, u.lockout_until
                    FROM users u
                    WHERE u.email = lower(trim(p_email))
                $$;

                REVOKE ALL ON FUNCTION auth_find_user(text) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION auth_find_user(text) TO app_user;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION auth_find_user(text);");

            foreach (var table in TenantOwnedTables)
            {
                migrationBuilder.Sql(
                    $"""
                    DROP POLICY tenant_isolation ON {table};
                    ALTER TABLE {table} DISABLE ROW LEVEL SECURITY;
                    """
                );
            }

            migrationBuilder.Sql(
                """
                DROP POLICY tenant_isolation ON tenants;
                ALTER TABLE tenants DISABLE ROW LEVEL SECURITY;
                DROP FUNCTION app_current_tenant_id();
                """
            );
        }

        private static readonly string[] TenantOwnedTables = ["users", "documents", "chunks"];
    }
}
