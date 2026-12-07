using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddCommentScoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "current_moderation_attempt_id",
                table: "UserComment",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "hate_probability",
                table: "UserComment",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "judged_at",
                table: "UserComment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "model_label",
                table: "UserComment",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "model_version",
                table: "UserComment",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "neither_probability",
                table: "UserComment",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "offensive_probability",
                table: "UserComment",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "policy_version",
                table: "UserComment",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "toxicity_score",
                table: "UserComment",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "version",
                table: "UserComment",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "ModerationOutbox",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    moderation_attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    comment_id = table.Column<int>(type: "integer", nullable: false),
                    comment_version = table.Column<int>(type: "integer", nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false),
                    correlation_id = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationOutbox", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "ModerationResult",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    message_id = table.Column<Guid>(type: "uuid", nullable: false),
                    moderation_attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    comment_id = table.Column<int>(type: "integer", nullable: false),
                    comment_version = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<int>(type: "integer", nullable: false),
                    toxicity_score = table.Column<double>(type: "double precision", nullable: true),
                    hate_probability = table.Column<double>(type: "double precision", nullable: true),
                    offensive_probability = table.Column<double>(type: "double precision", nullable: true),
                    neither_probability = table.Column<double>(type: "double precision", nullable: true),
                    label = table.Column<string>(type: "text", nullable: true),
                    model_version = table.Column<string>(type: "text", nullable: false),
                    scored_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    processing_ms = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true),
                    received_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    applied = table.Column<bool>(type: "boolean", nullable: false),
                    ignore_reason = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModerationResult", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ModerationOutbox_message_id",
                table: "ModerationOutbox",
                column: "message_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ModerationOutbox_moderation_attempt_id",
                table: "ModerationOutbox",
                column: "moderation_attempt_id");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationOutbox_sent_at",
                table: "ModerationOutbox",
                column: "sent_at");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationResult_comment_id",
                table: "ModerationResult",
                column: "comment_id");

            migrationBuilder.CreateIndex(
                name: "IX_ModerationResult_message_id",
                table: "ModerationResult",
                column: "message_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ModerationOutbox");

            migrationBuilder.DropTable(
                name: "ModerationResult");

            migrationBuilder.DropColumn(
                name: "current_moderation_attempt_id",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "hate_probability",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "judged_at",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "model_label",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "model_version",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "neither_probability",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "offensive_probability",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "policy_version",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "toxicity_score",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "version",
                table: "UserComment");
        }
    }
}
