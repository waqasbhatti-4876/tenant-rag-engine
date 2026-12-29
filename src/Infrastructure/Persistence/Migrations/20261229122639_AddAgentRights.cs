using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentRights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // app_user gets every right on every new table (01-roles.sh). Here it gets too much: the model
            // runs in the Worker, as app_user.
            migrationBuilder.Sql(
                """
                REVOKE INSERT, UPDATE, DELETE ON deal_decisions FROM app_user;
                REVOKE UPDATE, DELETE ON audit_entries FROM app_user;

                -- What a reviewer saw never changes: only the columns of the decision itself can.
                REVOKE UPDATE, DELETE ON approvals FROM app_user;
                GRANT UPDATE (status, decided_by, decided_at, reason, edits) ON approvals TO app_user;
                """
            );

            // mcp_app (02-mcp-role.sh) starts with nothing and gets what the tools need.
            migrationBuilder.Sql(
                """
                GRANT SELECT ON
                    tenants, tenant_api_keys, documents, chunks, deals, deal_documents, property_sales,
                    agent_runs, agent_steps, approvals, deal_decisions
                    TO mcp_app;
                GRANT SELECT (id, tenant_id, role) ON users TO mcp_app; -- not the password hash

                GRANT INSERT ON deal_decisions, audit_entries, llm_calls TO mcp_app;

                GRANT UPDATE (status) ON deals TO mcp_app;
                GRANT UPDATE (tool_calls) ON agent_runs, agent_steps TO mcp_app;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                REVOKE ALL ON ALL TABLES IN SCHEMA public FROM mcp_app;
                REVOKE SELECT (id, tenant_id, role) ON users FROM mcp_app;
                REVOKE UPDATE (status) ON deals FROM mcp_app;
                REVOKE UPDATE (tool_calls) ON agent_runs, agent_steps FROM mcp_app;

                REVOKE UPDATE (status, decided_by, decided_at, reason, edits) ON approvals FROM app_user;
                GRANT UPDATE, DELETE ON approvals, audit_entries TO app_user;
                GRANT INSERT, UPDATE, DELETE ON deal_decisions TO app_user;
                """
            );
        }
    }
}
