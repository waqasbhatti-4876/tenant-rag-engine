using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddLlmCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "llm_calls",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    message_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purpose = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    cache_readk_tokens = table.Column<int>(type: "integer", nullable: false),
                    cache_write_tokens = table.Column<int>(type: "integer", nullable: false),
                    cost_usd = table.Column<decimal>(
                        type: "numeric(18,10)",
                        precision: 18,
                        scale: 10,
                        nullable: false
                    ),
                    latency_ms = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_llm_calls", x => x.id);
                    table.ForeignKey(
                        name: "fk_llm_calls_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "ix_llm_calls_tenant_id_created_at",
                table: "llm_calls",
                columns: new[] { "tenant_id", "created_at" }
            );

            // Costs are tenant data: same isolation policy as the other tables (AddRowLevelSecurity).
            migrationBuilder.Sql(
                """
                ALTER TABLE llm_calls ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON llm_calls
                    USING (tenant_id = app_current_tenant_id())
                    WITH CHECK (tenant_id = app_current_tenant_id());
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "llm_calls");
        }
    }
}
