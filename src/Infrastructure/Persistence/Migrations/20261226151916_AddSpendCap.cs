using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSpendCap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The demo kill switch (07 §7) needs today's spending of all tenants, which RLS hides from
            // app_user. Like auth_find_user, this runs as its owner (migrator, the table owner) and
            // returns one number: no rows, no tenant.
            migrationBuilder.Sql(
                """
                CREATE FUNCTION app_spend_since(p_since timestamptz)
                RETURNS numeric
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = public, pg_temp
                AS $$
                    SELECT coalesce(sum(c.cost_usd), 0)
                    FROM llm_calls c
                    WHERE c.created_at >= p_since
                $$;

                REVOKE ALL ON FUNCTION app_spend_since(timestamptz) FROM PUBLIC;
                GRANT EXECUTE ON FUNCTION app_spend_since(timestamptz) TO app_user;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION app_spend_since(timestamptz);");
        }
    }
}
