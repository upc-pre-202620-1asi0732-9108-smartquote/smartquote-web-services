using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SmartQuote.Modules.QuotationIntake.Infrastructure.Persistence.EFC.Migrations
{
    /// <inheritdoc />
    public partial class AddQuotationConflictEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "evidence_index",
                schema: "quotation_intake",
                table: "quoted_specifications",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "evidence",
                schema: "quotation_intake",
                table: "field_corrections",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "candidates",
                schema: "quotation_intake",
                table: "extracted_fields",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "selected_candidate_id",
                schema: "quotation_intake",
                table: "extracted_fields",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "evidence_index",
                schema: "quotation_intake",
                table: "quoted_specifications");

            migrationBuilder.DropColumn(
                name: "evidence",
                schema: "quotation_intake",
                table: "field_corrections");

            migrationBuilder.DropColumn(
                name: "candidates",
                schema: "quotation_intake",
                table: "extracted_fields");

            migrationBuilder.DropColumn(
                name: "selected_candidate_id",
                schema: "quotation_intake",
                table: "extracted_fields");
        }
    }
}
