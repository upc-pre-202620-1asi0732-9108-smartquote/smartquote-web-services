using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartQuote.Modules.SupplyRequests.Infrastructure.Persistence.EFC.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivatePurchaseRequestDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "purchase_request_drafts",
                schema: "supply_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recurring_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    submitted_request_id = table.Column<Guid>(type: "uuid", nullable: true),
                    content_v1 = table.Column<string>(type: "jsonb", nullable: false),
                    version = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_request_drafts", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_drafts_owner_id_updated_at",
                schema: "supply_requests",
                table: "purchase_request_drafts",
                columns: new[] { "owner_id", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_drafts_recurring_request_id",
                schema: "supply_requests",
                table: "purchase_request_drafts",
                column: "recurring_request_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_purchase_request_drafts_submitted_request_id",
                schema: "supply_requests",
                table: "purchase_request_drafts",
                column: "submitted_request_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purchase_request_drafts",
                schema: "supply_requests");
        }
    }
}
