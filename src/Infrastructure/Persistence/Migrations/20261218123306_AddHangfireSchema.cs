using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHangfireSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Hangfire keeps its jobs in its own schema (02-data-model.md §1) and creates its
            // tables there itself on first start, as app_user. So app_user may create objects in
            // this one schema only, never in "public". No RLS here: jobs are not tenant data.
            migrationBuilder.Sql(
                """
                CREATE SCHEMA hangfire;
                GRANT USAGE, CREATE ON SCHEMA hangfire TO app_user;
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP SCHEMA hangfire CASCADE;");
        }
    }
}
