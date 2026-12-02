using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartQuote.Modules.SupplyRequests.Infrastructure.Persistence.EFC.Migrations
{
    /// <inheritdoc />
    public partial class AddRequirementProposalsAndHandoffs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "applied_at_request_version",
                schema: "supply_requests",
                table: "request_assignment_history",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "context_note",
                schema: "supply_requests",
                table: "request_assignment_history",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "next_step",
                schema: "supply_requests",
                table: "request_assignment_history",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "requirement_proposals",
                schema: "supply_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    clarification_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requirement_id = table.Column<Guid>(type: "uuid", nullable: false),
                    base_technical_revision = table.Column<long>(type: "bigint", nullable: false),
                    previous = table.Column<string>(type: "jsonb", nullable: false),
                    proposed = table.Column<string>(type: "jsonb", nullable: false),
                    proposed_by = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    proposed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    decided_by = table.Column<Guid>(type: "uuid", nullable: true),
                    decision_reason = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_technical_revision = table.Column<long>(type: "bigint", nullable: true),
                    version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_requirement_proposals", x => x.id);
                    table.ForeignKey(
                        name: "fk_requirement_proposals_technical_clarifications_clarificatio~",
                        column: x => x.clarification_id,
                        principalSchema: "supply_requests",
                        principalTable: "technical_clarifications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_requirement_proposals_clarification_id_proposed_at",
                schema: "supply_requests",
                table: "requirement_proposals",
                columns: new[] { "clarification_id", "proposed_at" });

            migrationBuilder.CreateIndex(
                name: "ix_requirement_proposals_request_id_item_id_requirement_id",
                schema: "supply_requests",
                table: "requirement_proposals",
                columns: new[] { "request_id", "item_id", "requirement_id" },
                unique: true,
                filter: "status = 'Pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "requirement_proposals",
                schema: "supply_requests");

            migrationBuilder.DropColumn(
                name: "applied_at_request_version",
                schema: "supply_requests",
                table: "request_assignment_history");

            migrationBuilder.DropColumn(
                name: "context_note",
                schema: "supply_requests",
                table: "request_assignment_history");

            migrationBuilder.DropColumn(
                name: "next_step",
                schema: "supply_requests",
                table: "request_assignment_history");
        }
    }
}
