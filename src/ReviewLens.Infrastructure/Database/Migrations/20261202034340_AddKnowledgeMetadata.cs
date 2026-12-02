using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ReviewLens.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddKnowledgeMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "knowledge_documents",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "DesignGuideline");

            // 既有文件：有規則編號的是 Analyzer 規則頁，其餘先視為官方建議；重新執行 scripts/import-docs.sh 後會依白名單更新。
            // 預設值只用於補既有資料，新資料一律由應用程式寫入規則類型。
            migrationBuilder.Sql("UPDATE knowledge_documents SET kind = 'AnalyzerRule' WHERE rule_id IS NOT NULL;");
            migrationBuilder.Sql("ALTER TABLE knowledge_documents ALTER COLUMN kind DROP DEFAULT;");

            migrationBuilder.AddColumn<string>(
                name: "strength",
                table: "knowledge_chunks",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "kind",
                table: "knowledge_documents");

            migrationBuilder.DropColumn(
                name: "strength",
                table: "knowledge_chunks");
        }
    }
}
