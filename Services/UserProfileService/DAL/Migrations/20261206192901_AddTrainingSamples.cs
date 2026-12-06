using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddTrainingSamples : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TrainingSample",
                columns: table => new
                {
                    comment_id = table.Column<int>(type: "integer", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    decision = table.Column<int>(type: "integer", nullable: false),
                    reason_code = table.Column<string>(type: "text", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    label_source = table.Column<int>(type: "integer", nullable: false),
                    model_label = table.Column<string>(type: "text", nullable: true),
                    hate_probability = table.Column<double>(type: "double precision", nullable: true),
                    offensive_probability = table.Column<double>(type: "double precision", nullable: true),
                    neither_probability = table.Column<double>(type: "double precision", nullable: true),
                    toxicity_score = table.Column<double>(type: "double precision", nullable: true),
                    model_version = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TrainingSample", x => x.comment_id);
                });

            // Admin is stored as 0 in both decision_source and label_source
            migrationBuilder.Sql("""
                INSERT INTO "TrainingSample"
                    (comment_id, text, decision, reason_code, note, label_source, created_at, updated_at)
                SELECT id, comment, status, decision_reason_code, decision_note, 0,
                    COALESCE(decision_at, CURRENT_TIMESTAMP), COALESCE(decision_at, CURRENT_TIMESTAMP)
                FROM "UserComment"
                WHERE decision_source = 0
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TrainingSample");
        }
    }
}
