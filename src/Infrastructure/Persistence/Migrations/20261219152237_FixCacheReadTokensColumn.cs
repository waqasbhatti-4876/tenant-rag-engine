using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FixCacheReadTokensColumn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "cache_readk_tokens",
                table: "llm_calls",
                newName: "cache_read_tokens"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "cache_read_tokens",
                table: "llm_calls",
                newName: "cache_readk_tokens"
            );
        }
    }
}
