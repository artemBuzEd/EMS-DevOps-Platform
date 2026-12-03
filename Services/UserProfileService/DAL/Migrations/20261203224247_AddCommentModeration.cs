using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddCommentModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "decision_actor_id",
                table: "UserComment",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "decision_at",
                table: "UserComment",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "decision_note",
                table: "UserComment",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "decision_reason_code",
                table: "UserComment",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "decision_source",
                table: "UserComment",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "status",
                table: "UserComment",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_UserComment_status",
                table: "UserComment",
                column: "status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_UserComment_status",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "decision_actor_id",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "decision_at",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "decision_note",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "decision_reason_code",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "decision_source",
                table: "UserComment");

            migrationBuilder.DropColumn(
                name: "status",
                table: "UserComment");
        }
    }
}
