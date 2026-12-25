using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEvalRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "eval_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    reranker = table.Column<string>(type: "text", nullable: false),
                    prompt_version = table.Column<string>(type: "text", nullable: false),
                    questions = table.Column<int>(type: "integer", nullable: false),
                    passed = table.Column<int>(type: "integer", nullable: false),
                    search_recall_at5 = table.Column<double>(
                        type: "double precision",
                        nullable: true
                    ),
                    search_mrr = table.Column<double>(type: "double precision", nullable: true),
                    recall_at5 = table.Column<double>(type: "double precision", nullable: true),
                    mrr = table.Column<double>(type: "double precision", nullable: true),
                    total_cost_usd = table.Column<decimal>(
                        type: "numeric(18,10)",
                        precision: 18,
                        scale: 10,
                        nullable: false
                    ),
                    error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: false
                    ),
                    started_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: true
                    ),
                    finished_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eval_runs", x => x.id);
                    table.ForeignKey(
                        name: "fk_eval_runs_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "eval_results",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    golden_question_id = table.Column<Guid>(type: "uuid", nullable: true),
                    key = table.Column<string>(type: "text", nullable: false),
                    question = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    route = table.Column<string>(type: "text", nullable: true),
                    answer = table.Column<string>(type: "text", nullable: true),
                    candidate_chunk_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    best_chunk_ids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    search_hit_rank = table.Column<int>(type: "integer", nullable: true),
                    hit_rank = table.Column<int>(type: "integer", nullable: true),
                    failed_checks = table.Column<string[]>(type: "text[]", nullable: false),
                    passed = table.Column<bool>(type: "boolean", nullable: false),
                    cost_usd = table.Column<decimal>(
                        type: "numeric(18,10)",
                        precision: 18,
                        scale: 10,
                        nullable: false
                    ),
                    latency_ms = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_eval_results", x => x.id);
                    table.ForeignKey(
                        name: "fk_eval_results_eval_runs_run_id",
                        column: x => x.run_id,
                        principalTable: "eval_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "fk_eval_results_golden_questions_golden_question_id",
                        column: x => x.golden_question_id,
                        principalTable: "golden_questions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull
                    );
                    table.ForeignKey(
                        name: "fk_eval_results_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "ix_eval_results_golden_question_id",
                table: "eval_results",
                column: "golden_question_id"
            );

            migrationBuilder.CreateIndex(
                name: "ix_eval_results_run_id",
                table: "eval_results",
                column: "run_id"
            );

            migrationBuilder.CreateIndex(
                name: "ix_eval_results_tenant_id",
                table: "eval_results",
                column: "tenant_id"
            );

            migrationBuilder.CreateIndex(
                name: "ix_eval_runs_tenant_id_created_at",
                table: "eval_runs",
                columns: new[] { "tenant_id", "created_at" }
            );

            // Runs and results are tenant data: the same isolation policy as every other table.
            migrationBuilder.Sql(
                """
                ALTER TABLE eval_runs ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON eval_runs
                    USING (tenant_id = app_current_tenant_id())
                    WITH CHECK (tenant_id = app_current_tenant_id());
                ALTER TABLE eval_results ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON eval_results
                    USING (tenant_id = app_current_tenant_id())
                    WITH CHECK (tenant_id = app_current_tenant_id());
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "eval_results");

            migrationBuilder.DropTable(name: "eval_runs");
        }
    }
}
