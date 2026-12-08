using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddModerationPolicy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "held_at",
                table: "UserComment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "moderation_policy",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<int>(type: "integer", nullable: false),
                    review_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    reject_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    hate_review_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    auto_reject_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_moderation_policy", x => x.id);
                    table.CheckConstraint("CK_moderation_policy_hate_review_below_review", "hate_review_threshold < review_threshold");
                    table.CheckConstraint("CK_moderation_policy_hate_review_range", "hate_review_threshold >= 0 AND hate_review_threshold <= 1");
                    table.CheckConstraint("CK_moderation_policy_reject_range", "reject_threshold >= 0 AND reject_threshold <= 1");
                    table.CheckConstraint("CK_moderation_policy_review_below_reject", "review_threshold < reject_threshold");
                    table.CheckConstraint("CK_moderation_policy_review_range", "review_threshold >= 0 AND review_threshold <= 1");
                    table.CheckConstraint("CK_moderation_policy_single_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "moderation_policy_history",
                columns: table => new
                {
                    version = table.Column<int>(type: "integer", nullable: false),
                    mode = table.Column<int>(type: "integer", nullable: false),
                    review_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    reject_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    hate_review_threshold = table.Column<decimal>(type: "numeric", nullable: false),
                    auto_reject_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    changed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    changed_by = table.Column<string>(type: "text", nullable: true),
                    reason = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_moderation_policy_history", x => x.version);
                });

            migrationBuilder.InsertData(
                table: "moderation_policy",
                columns: new[] { "id", "auto_reject_enabled", "hate_review_threshold", "mode", "reject_threshold", "review_threshold", "updated_at", "updated_by", "version" },
                values: new object[] { 1, false, 0.30m, 0, 0.90m, 0.80m, new DateTime(2026, 12, 7, 0, 0, 0, 0, DateTimeKind.Utc), null, 1 });

            migrationBuilder.InsertData(
                table: "moderation_policy_history",
                columns: new[] { "version", "auto_reject_enabled", "changed_at", "changed_by", "hate_review_threshold", "mode", "reason", "reject_threshold", "review_threshold" },
                values: new object[] { 1, false, new DateTime(2026, 12, 7, 0, 0, 0, 0, DateTimeKind.Utc), null, 0.30m, 0, "initial policy", 0.90m, 0.80m });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "moderation_policy");

            migrationBuilder.DropTable(
                name: "moderation_policy_history");

            migrationBuilder.DropColumn(
                name: "held_at",
                table: "UserComment");
        }
    }
}
