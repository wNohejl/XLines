using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace XLines.Data.Migrations
{
    /// <summary>The daily KPI rollup goes: it was written every evaluation tick and read by nothing. Every reading comes from IngestionRuns.</summary>
    public partial class DropKpiDailies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "KpiDailies");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "KpiDailies",
                columns: table => new
                {
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceId = table.Column<int>(type: "integer", nullable: false),
                    ApiCreditsUsed = table.Column<int>(type: "integer", nullable: false),
                    FreshnessMinutes = table.Column<double>(type: "double precision", nullable: false),
                    RequestsMade = table.Column<int>(type: "integer", nullable: false),
                    RowsIngested = table.Column<int>(type: "integer", nullable: false),
                    RunCount = table.Column<int>(type: "integer", nullable: false),
                    SuccessRate = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KpiDailies", x => new { x.Day, x.SourceId });
                    table.ForeignKey(
                        name: "FK_KpiDailies_Sources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "Sources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_KpiDailies_SourceId",
                table: "KpiDailies",
                column: "SourceId");
        }
    }
}
