using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TenantRag.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGoldenQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "golden_questions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    question = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    expected_answer = table.Column<string>(type: "text", nullable: false),
                    expected_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expected_pages = table.Column<int[]>(type: "integer[]", nullable: false),
                    must_contain = table.Column<string[]>(type: "text[]", nullable: false),
                    must_not_contain = table.Column<string[]>(type: "text[]", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_golden_questions", x => x.id);
                    table.ForeignKey(
                        name: "fk_golden_questions_documents_expected_document_id",
                        column: x => x.expected_document_id,
                        principalTable: "documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                    table.ForeignKey(
                        name: "fk_golden_questions_tenants_tenant_id",
                        column: x => x.tenant_id,
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "ix_golden_questions_expected_document_id",
                table: "golden_questions",
                column: "expected_document_id"
            );

            migrationBuilder.CreateIndex(
                name: "ix_golden_questions_tenant_id_key",
                table: "golden_questions",
                columns: new[] { "tenant_id", "key" },
                unique: true
            );

            // Golden questions are tenant data: the same isolation policy as every other table.
            migrationBuilder.Sql(
                """
                ALTER TABLE golden_questions ENABLE ROW LEVEL SECURITY;
                CREATE POLICY tenant_isolation ON golden_questions
                    USING (tenant_id = app_current_tenant_id())
                    WITH CHECK (tenant_id = app_current_tenant_id());
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "golden_questions");
        }
    }
}
