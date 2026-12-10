using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaxPlanner.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class SettlementWorksheet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SettlementWorksheets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TaxYear = table.Column<int>(type: "INTEGER", nullable: false),
                    DataKind = table.Column<int>(type: "INTEGER", nullable: false),
                    Document = table.Column<string>(type: "TEXT", nullable: false),
                    Revision = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SettlementWorksheets", x => x.Id);
                    table.CheckConstraint("CK_SettlementWorksheets_DataKind", "\"DataKind\" IN (0, 1, 2)");
                    table.ForeignKey(
                        name: "FK_SettlementWorksheets_TaxYearProfiles_UserId_TaxYear",
                        columns: x => new { x.UserId, x.TaxYear },
                        principalTable: "TaxYearProfiles",
                        principalColumns: new[] { "UserId", "TaxYear" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SettlementWorksheets_UserId_TaxYear_DataKind",
                table: "SettlementWorksheets",
                columns: new[] { "UserId", "TaxYear", "DataKind" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SettlementWorksheets");
        }
    }
}
