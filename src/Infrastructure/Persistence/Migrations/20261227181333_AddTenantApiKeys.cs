using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantApiKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "own_key",
                table: "llm_calls",
                type: "boolean",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.CreateTable(
                name: "tenant_api_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    provider = table.Column<string>(type: "text", nullable: false),
                    encrypted_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    last_four = table.Column<string>(
                        type: "character varying(4)",
                        maxLength: 4,
                        nullable: false
                    ),
                    updated_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenant_api_keys", x => x.id);
                    table.ForeignKey(
                        name: "fk_tenant_api_keys_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "ix_tenant_api_keys_tenant_id_provider",
                table: "tenant_api_keys",
                columns: new[] { "tenant_id", "provider" },
                unique: true
            );

            // The keys are tenant data: same isolation policy as the other tables (AddRowLevelSecurity).
            migrationBuilder.Sql(
                """
                ALTER TABLE tenant_api_keys ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON tenant_api_keys
                    USING (tenant_id = app_current_tenant_id())
                    WITH CHECK (tenant_id = app_current_tenant_id());
                """
            );

            // The daily cap protects whoever runs the app: what tenants pay with their own keys is left out.
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION app_spend_since(p_since timestamptz)
                RETURNS numeric
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = public, pg_temp
                AS $$
                    SELECT coalesce(sum(c.cost_usd), 0)
                    FROM llm_calls c
                    WHERE c.created_at >= p_since AND NOT c.own_key
                $$;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // First the function: it must not use the column any more when that is dropped.
            migrationBuilder.Sql(
                """
                CREATE OR REPLACE FUNCTION app_spend_since(p_since timestamptz)
                RETURNS numeric
                LANGUAGE sql STABLE SECURITY DEFINER
                SET search_path = public, pg_temp
                AS $$
                    SELECT coalesce(sum(c.cost_usd), 0)
                    FROM llm_calls c
                    WHERE c.created_at >= p_since
                $$;
                """
            );
            migrationBuilder.DropTable(name: "tenant_api_keys");

            migrationBuilder.DropColumn(name: "own_key", table: "llm_calls");
        }
    }
}
