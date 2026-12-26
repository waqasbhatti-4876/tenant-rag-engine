using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddJudge : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "ix_eval_results_run_id", table: "eval_results");

            migrationBuilder.AddColumn<double>(
                name: "faithfulness",
                table: "eval_runs",
                type: "double precision",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "judge_prompt_version",
                table: "eval_runs",
                type: "text",
                nullable: true
            );

            migrationBuilder.AddColumn<double>(
                name: "relevance",
                table: "eval_runs",
                type: "double precision",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "faithfulness",
                table: "eval_results",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "human_faithfulness",
                table: "eval_results",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "human_relevance",
                table: "eval_results",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "judge_reason",
                table: "eval_results",
                type: "text",
                nullable: true
            );

            migrationBuilder.AddColumn<int>(
                name: "relevance",
                table: "eval_results",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<string[]>(
                name: "unsupported_claims",
                table: "eval_results",
                type: "text[]",
                nullable: false,
                defaultValue: new string[0]
            );

            migrationBuilder.CreateIndex(
                name: "ix_eval_results_run_id_key",
                table: "eval_results",
                columns: new[] { "run_id", "key" },
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "ix_eval_results_run_id_key", table: "eval_results");

            migrationBuilder.DropColumn(name: "faithfulness", table: "eval_runs");

            migrationBuilder.DropColumn(name: "judge_prompt_version", table: "eval_runs");

            migrationBuilder.DropColumn(name: "relevance", table: "eval_runs");

            migrationBuilder.DropColumn(name: "faithfulness", table: "eval_results");

            migrationBuilder.DropColumn(name: "human_faithfulness", table: "eval_results");

            migrationBuilder.DropColumn(name: "human_relevance", table: "eval_results");

            migrationBuilder.DropColumn(name: "judge_reason", table: "eval_results");

            migrationBuilder.DropColumn(name: "relevance", table: "eval_results");

            migrationBuilder.DropColumn(name: "unsupported_claims", table: "eval_results");

            migrationBuilder.CreateIndex(
                name: "ix_eval_results_run_id",
                table: "eval_results",
                column: "run_id"
            );
        }
    }
}
